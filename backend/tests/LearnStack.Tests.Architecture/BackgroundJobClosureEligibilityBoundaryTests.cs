using FluentAssertions;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace LearnStack.Tests.Architecture;

public sealed partial class OutboxDispatchConventionTests
{
    private const string IdentityJobs = "LearnStack.Modules.Identity.Application";
    private const string InvitationJobs = IdentityJobs + ".Invitations.";
    private const string ExportJobs = IdentityJobs + ".DataRequests.";
    private const string InvitationHandler = InvitationJobs + "InvitationEmailJobHandlers";
    private const string ExportHandler = ExportJobs + "DataExportJobHandlers";
    private const string InvitationPort = InvitationJobs + "IInvitationEmailJobStore";
    private const string ExportPort = ExportJobs + "IDataRequestStore";
    private const string InvitationJobStore = LifecycleIdentityAssembly + ".Invitations.InvitationEmailJobStore";
    private const string ExportJobStore = LifecycleIdentityAssembly + ".DataRequests.DataRequestStore";
    private const string PrepareFunction = "fn_identity_invitation_prepare_allowed";
    private const string PublishFunction = "fn_identity_export_publish_allowed";
    private const string PrepareRead = "IsPrepareAllowedAsync";
    private const string PublishRead = "ExportPublishAllowedAsync";

    /// <summary>
    /// <see href="../../../docs/decisions/0111-closure-job-eligibility-and-erasure-receipts.md">ADR-0111</see>.
    /// Count each compiled call, including both export observations. Finalize and purge share the handler types
    /// but may neither ask for eligibility nor route through the private methods that do.
    /// </summary>
    [Fact]
    public void Closure_Eligibility_Reads_Are_Confined_To_The_Two_Job_Owners()
    {
        using var census = ProductionCensus.Read();
        EvaluateDetector(census, EligibilityOffenders).Should().BeEmpty(
            "Fix: keep eligibility in the exact Prepare and export roots, their stores and the Identity migration");

        var bodies = OwnedBodies(census).ToArray();
        foreach (var (owner, name, substitute) in new[]
                 { (InvitationHandler, PrepareRead, "FinalizeAsync"), (ExportHandler, PublishRead, "ObserveExportAsync") })
        {
            var caller = bodies.Single(item => item.Owner.DeclaringType.FullName == owner
                && item.Owner.Name == substitute && item.Body.Name == "MoveNext").Body;
            var reads = bodies.Where(item => item.Owner.DeclaringType.FullName == owner)
                .SelectMany(item => item.Body.Body.Instructions)
                .Where(instruction => instruction.Operand is MethodReference target && target.Name == name).ToArray();
            foreach (var read in reads)
            {
                AssertMutation(census, "a missing " + name, () => ReplaceInstruction(read, OpCodes.Nop, null!), EligibilityOffenders);
                AssertMutation(census, "the same read moved to " + substitute, () =>
                {
                    var borrowed = Instruction.Create(OpCodes.Callvirt, (MethodReference)read.Operand);
                    caller.Body.Instructions.Add(borrowed);
                    var restore = ReplaceInstruction(read, OpCodes.Nop, null!);
                    return () => { restore(); caller.Body.Instructions.Remove(borrowed); };
                }, EligibilityOffenders);
            }
        }

        var prepare = bodies.Where(item => item.Owner.DeclaringType.FullName == InvitationJobStore)
            .SelectMany(item => item.Body.Body.Instructions)
            .Single(instruction => instruction.Operand is string text && text.Contains(PrepareFunction, StringComparison.Ordinal));
        AssertMutation(census, "the expiry check removed after the inviter read", () =>
            ReplaceInstruction(prepare, OpCodes.Ldstr, "SELECT public." + PrepareFunction + "(@invitation, @generation, @job)"), EligibilityOffenders);

        var sql = bodies.Where(item => item.Owner.DeclaringType.FullName == ExportJobStore)
            .SelectMany(item => item.Body.Body.Instructions)
            .Single(instruction => instruction.Operand is string text && text.Contains(PublishFunction, StringComparison.Ordinal));
        var observation = (string)sql.Operand;
        const string Attempt = "AND current_attempt_id = @attempt ";
        observation.Should().Contain(Attempt);
        AssertMutation(census, "the running attempt predicate removed", () =>
            ReplaceInstruction(sql, OpCodes.Ldstr, observation.Replace(Attempt, "", StringComparison.Ordinal)), EligibilityOffenders);
        AssertMutation(census, "a substituted projection in the approved store", () =>
            ReplaceInstruction(sql, OpCodes.Ldstr, "SELECT public." + PrepareFunction + "(@invitation, @generation, @job)"), EligibilityOffenders);
    }

    private static SortedSet<string> EligibilityOffenders(ProductionCensus census)
    {
        var errors = new SortedSet<string>(StringComparer.Ordinal);
        var types = census.Types;
        var calls = new List<(MethodDefinition Owner, Instruction Site, MethodReference Target)>();
        var statements = new List<(MethodDefinition Owner, string Sql)>();
        foreach (var (body, owner) in OwnedBodies(census))
        {
            foreach (var site in body.Body.Instructions)
            {
                if (site.Operand is MethodReference
                    {
                        Name: PrepareRead or PublishRead or "RequireExportAttempt"
                    or "RequireCurrentJob" or "PrepareAsync" or "ObserveExportAsync" or "ExportAsync" or "WriteAsync"
                    } target)
                    calls.Add((owner, site, target));
                if (site.Operand is string sql && (sql.Contains(PrepareFunction, StringComparison.OrdinalIgnoreCase)
                    || sql.Contains(PublishFunction, StringComparison.OrdinalIgnoreCase)))
                    statements.Add((owner, SourceText.WithoutWhitespace(sql)));
            }
        }

        string Job(string type, string method) => JobOwner(errors, types, IdentityJobs, type, method);
        string Handle(string type, string command) => JobOwner(errors, types, IdentityJobs, type, "Handle", [command, BoundaryCancellation]);
        string StoreMethod(string type, string method) => JobOwner(errors, types, LifecycleIdentityAssembly, type, method);

        Callers(InvitationHandler, "PrepareAsync", Handle(InvitationHandler, InvitationJobs + "PrepareTenantInvitationEmailCommand"),
            Handle(InvitationHandler, InvitationJobs + "PrepareOrganizationInvitationEmailCommand"));
        Callers(ExportHandler, "ObserveExportAsync", Handle(ExportHandler, ExportJobs + "RunTenantDataExportCommand"),
            Handle(ExportHandler, ExportJobs + "RunOrganizationDataExportCommand"));
        Callers(ExportHandler, "ExportAsync", Job(ExportHandler, "ObserveExportAsync"));
        Callers(ExportHandler, "WriteAsync", Job(ExportHandler, "ExportAsync"), Job(ExportHandler, "ExportAsync"));

        Projection(InvitationPort, InvitationJobStore, PrepareRead, PrepareFunction,
            "(@invitation,@generation,@job)", Job(InvitationHandler, "PrepareAsync"));
        Projection(ExportPort, ExportJobStore, PublishRead, PublishFunction,
            "(@request)", Job(ExportHandler, "ExportAsync"), Job(ExportHandler, "WriteAsync"));

        var export = StoreMethod(ExportJobStore, PublishRead);
        Callers(ExportJobStore, "RequireExportAttempt", export, export);
        foreach (var (store, read) in new[] { (InvitationJobStore, PrepareRead), (ExportJobStore, PublishRead) })
        {
            var jobs = calls.Where(call => call.Owner.DeclaringType.FullName == store && call.Owner.Name == read
                && call.Target.DeclaringType.FullName == store && call.Target.Name == "RequireCurrentJob").ToArray();
            if (jobs.Length != 1 || jobs[0].Site.OpCode.Code is not (Code.Call or Code.Callvirt)
                || store == InvitationJobStore && jobs[0].Site.Previous?.OpCode != OpCodes.Ldc_I4_1)
                errors.Add(read + " must require its current job, with Prepare-only admission for invitations");
        }
        return errors;

        void Callers(string type, string name, params string[] expected)
        {
            var sites = calls.Where(call => call.Target.Name == name && call.Target.DeclaringType.FullName == type);
            CheckSet(errors, type + "." + name, sites.Select(call => MethodId(call.Owner)), expected);
            var assembly = type is ExportJobStore or InvitationJobStore ? LifecycleIdentityAssembly : IdentityJobs;
            var target = JobOwner(errors, types, assembly, type, name);
            foreach (var call in sites)
                if (call.Site.OpCode.Code is not (Code.Call or Code.Callvirt) || MethodId(call.Target) != target)
                    errors.Add("Unexpected target or executable alias: " + call.Target.FullName);
        }

        void Projection(string port, string store, string name, string function, string arguments, params string[] expected)
        {
            Callers(port, name, expected);
            Callers(store, name);
            CheckSet(errors, port + " implementations", types.Values.Where(type => !type.IsInterface
                && type.Interfaces.Any(contract => contract.InterfaceType.FullName == port)).Select(TypeId),
                [LifecycleIdentityAssembly + ":" + store]);

            var install = StoreMethod(LifecycleIdentityAssembly + ".Persistence.ClosureJobEligibilityDdl", "Install");
            var reads = statements.Where(statement => statement.Sql.Contains(function, StringComparison.OrdinalIgnoreCase)
                && MethodId(statement.Owner) != install).ToArray();
            CheckSet(errors, function, reads.Select(statement => MethodId(statement.Owner)), [StoreMethod(store, name)]);
            var suffix = store == ExportJobStore ? """
                FROM public.background_jobs
                WHERE id = @job AND tenant_id = @tenant AND organization_id IS NOT DISTINCT FROM @organization
                  AND definition_key = @definition AND profile = 'transactional' AND parameters = @parameters
                  AND current_attempt_id = @attempt AND attempt_deadline = @deadline
                  AND phase = 'executing' AND ownership_kind = 'execution'
                  AND ownership_until > clock_timestamp() AND attempt_deadline > clock_timestamp()
                """ : "WHEN true THEN clock_timestamp() < @expires WHEN false THEN false END";
            var prefix = store == ExportJobStore ? "SELECTpublic." : "SELECTCASEpublic.";
            var expectedSql = prefix + function + arguments + SourceText.WithoutWhitespace(suffix);
            foreach (var (_, sql) in reads)
                if (sql != expectedSql)
                    errors.Add("Expected one scoped call to " + function + arguments + " and its complete job predicate");
        }
    }
}
