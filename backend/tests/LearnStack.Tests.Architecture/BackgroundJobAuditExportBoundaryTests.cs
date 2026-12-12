using FluentAssertions;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace LearnStack.Tests.Architecture;

public sealed partial class OutboxDispatchConventionTests
{
    private const string AuditProjectionFunction = "fn_audit_read_subject_export";
    private const string AuditExportPort = "LearnStack.SharedKernel.DataProtection.IDataRequestExportWitness";

    /// <summary>ADR-0109 confines the signed projection to the self-export reader, including its finish call.</summary>
    [Fact]
    public void Audit_Export_Projection_Has_One_Request_Bound_Entry_Point()
    {
        using var census = ProductionCensus.Read();
        EvaluateDetector(census, AuditProjectionOffenders).Should().BeEmpty(
            "Fix: keep the only witness call and the only projection statement together in the self-export reader");

        var bodies = OwnedBodies(census).ToArray();
        var sites = bodies.SelectMany(pair => pair.Body.Body.Instructions).Where(IsProjectionSite).ToArray();
        sites.Should().HaveCount(2);
        var other = bodies.Single(pair => pair.Owner.DeclaringType.FullName ==
            "LearnStack.Modules.Audit.Infrastructure.DataRequests.AuditUserDataParticipant"
            && pair.Owner.Name == "ExportGroupAsync" && pair.Body.Name == "MoveNext").Body;
        foreach (var site in sites)
        {
            AssertMutation(census, "a missing projection or signature", () =>
                ReplaceInstruction(site, OpCodes.Nop, null!), AuditProjectionOffenders);
            AssertMutation(census, "a projection or signature borrowed by the administrator path", () =>
            {
                var borrowed = site.Operand is string sql ? Instruction.Create(OpCodes.Ldstr, sql)
                    : Instruction.Create(OpCodes.Callvirt, (MethodReference)site.Operand);
                other.Body.Instructions.Add(borrowed);
                return () => other.Body.Instructions.Remove(borrowed);
            }, AuditProjectionOffenders);
        }
    }

    private static bool IsProjectionSite(Instruction site) =>
        site.Operand is string text && text.Contains(AuditProjectionFunction, StringComparison.OrdinalIgnoreCase)
        || site.Operand is MethodReference { Name: "SignAsync", DeclaringType.FullName: AuditExportPort };

    private static SortedSet<string> AuditProjectionOffenders(ProductionCensus census)
    {
        const string Assembly = "LearnStack.Modules.Audit.Infrastructure";
        const string Reader = Assembly + ".DataRequests.AuditUserDataParticipant";
        const string Statement = "SELECT*FROMpublic." + AuditProjectionFunction +
            "(@job,@attempt,@request,@tenant,@organization,@nonce,@ordinal,@after_time,@after_id,@expires_us,@finish,@signature)";
        var errors = new SortedSet<string>(StringComparer.Ordinal);
        var sites = OwnedBodies(census).SelectMany(pair => pair.Body.Body.Instructions.Where(IsProjectionSite)
            .Select(site => (pair.Body, pair.Owner, Site: site))).ToArray();
        if (sites.Length != 2 || sites[0].Body != sites[1].Body || sites[0].Body.Name != "MoveNext"
            || sites[0].Owner.Module.Assembly.Name.Name != Assembly
            || !sites[0].Owner.DeclaringType.FullName.StartsWith(Reader + "/", StringComparison.Ordinal)
            || !sites[0].Owner.Name.StartsWith("<ExportSelfAsync>g__ReadSubjectAsync|", StringComparison.Ordinal)
            || sites[0].Site.OpCode != OpCodes.Callvirt || sites[0].Site.Operand is not MethodReference
            || sites[1].Site.OpCode != OpCodes.Ldstr || sites[1].Site.Operand is not string sql
            || SourceText.WithoutWhitespace(sql) != Statement)
            errors.Add("Expected one signed Audit projection in ExportSelfAsync.ReadSubjectAsync, found " +
                string.Join(", ", sites.Select(item => MethodId(item.Owner))));
        return errors;
    }
}
