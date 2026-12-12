using System.Data;
using System.Data.Common;
using FluentAssertions;
using LearnStack.Infrastructure.Persistence;
using LearnStack.SharedKernel.Persistence;
using LearnStack.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Npgsql;
using Xunit;

namespace LearnStack.Tests.Architecture;

public sealed partial class OutboxDispatchConventionTests
{
    private const string LifecycleUnit = "LearnStack.SharedKernel.Persistence.IUnitOfWork";
    private const string LifecycleScope = "LearnStack.SharedKernel.Persistence.IUnitOfWorkScope";
    private const string LifecycleAdapter = "LearnStack.Infrastructure.Persistence.NpgsqlUnitOfWork";
    private const string LifecycleFrame = LifecycleAdapter + "/Frame";
    private const string LifecycleAuthorizationOwner = "LearnStack.Infrastructure.Persistence.AuthorizationReadOwner";
    private const string LifecycleAuthorizationView = LifecycleAuthorizationOwner + "/ConfinedUnit";
    private const string LifecycleEvidenceOwner = "LearnStack.Infrastructure.Persistence.AuthorizationEvidenceSession";
    private const string LifecycleEvidenceView = LifecycleEvidenceOwner + "/ConfinedUnit";
    private const string LifecycleInvitationWitness = "LearnStack.SharedKernel.Identity.InvitationEntryScopeWitness";
    private const string LifecycleConsentWitness = "LearnStack.SharedKernel.Identity.ConsentSubjectScopeWitness";
    private const string LifecycleConsentLookup = "LearnStack.Modules.Tenancy.Infrastructure.Persistence.ConsentSubjectScopeLookup";
    private const string LifecycleDataRequestWitness = "LearnStack.SharedKernel.Identity.OwnDataRequestScopeWitness";
    private const string LifecycleDataRequestLookup = "LearnStack.Modules.Identity.Infrastructure.Persistence.OwnDataRequestScopeLookup";
    private const string LifecycleInvitationLookup = "LearnStack.Modules.Identity.Infrastructure.Invitations.InvitationEntryLookup";
    private const string LifecycleReadWitness = "LearnStack.SharedKernel.Permissions.OperationReadWitness";
    private const string LifecycleGlobalPrepared = DeliveryCoordinator + "/PreparedGlobalIdentityOwner";
    private const string LifecycleIdentityAssembly = "LearnStack.Modules.Identity.Infrastructure";
    private const string LifecycleIdentityBindings = "LearnStack.Modules.Identity.Infrastructure.Bindings.";
    private const string LifecycleInstallerAssembly = "LearnStack.Tools.IdentityAuthorityInstaller";
    private static readonly string[] LifecycleInstallerParameters =
        ["System.String", LifecycleIdentityBindings + "IdentityAuthorityRegistration", "System.Byte[]", BoundaryCancellation];
    private const string LifecycleAcceptance = "LearnStack.Infrastructure.Messaging.PostgresDeliveryAcceptance";
    private const string LifecyclePlatform = "LearnStack.Infrastructure.MultiTenancy.PlatformAdminScope";
    private const string LifecycleIdempotencyStore = "LearnStack.Infrastructure.Idempotency.PostgresIdempotencyStore";
    private const string LifecycleInvitationSmtpOwner = "LearnStack.Infrastructure.Email.InvitationSmtpProviderDataSource/Owner";
    private static readonly string[] LifecycleInvitationSmtpSqlParameters =
        ["System.Guid", "System.Guid", "System.Guid", "System.String", "System.Boolean", BoundaryCancellation];
    private const string LifecycleTask = "System.Threading.Tasks.Task";
    private static readonly string[] LifecycleIdempotencyOwnerParameters =
    [
        "LearnStack.SharedKernel.Identifiers.TenantId",
        "System.Func`4<Npgsql.NpgsqlConnection,Npgsql.NpgsqlTransaction,System.Threading.CancellationToken,System.Threading.Tasks.Task`1<T>>",
        BoundaryCancellation,
    ];
    private static readonly string[] LifecycleIdempotencyCallers = ["ReadCompletedAsync", "TryClaimAsync", "CompleteAsync", "AbandonAsync", "ReadKeyMetadataAsync"];
    private const string LifecycleScopeTask = "System.Threading.Tasks.Task`1<" + LifecycleScope + ">";
    private static readonly string[] LifecycleTerminalMethods = ["Commit", "Rollback", "CommitAsync", "RollbackAsync"];
    private static readonly string[] LifecycleFacadeTerminalMethods = ["CommitTransaction", "RollbackTransaction", "CommitTransactionAsync", "RollbackTransactionAsync"];

    /// <summary>
    /// ADR-0046's completion gate and ADR-0057's common owner: typed unit/frame and
    /// database transaction completion and tenant announcement stay with the enumerated owners. This protects
    /// the whole production helper surface without banning ambient-unit reads. It
    /// does not infer arbitrary reflection or SQL transaction-control dataflow.
    /// </summary>
    [Fact]
    public void Integration_delivery_lifecycle_stays_with_its_enumerated_owners()
    {
        using var census = ProductionCensus.Read();
        IntegrationLifecycleOffenders(census).Should().BeEmpty(
            "Fix: let the common owner fence and complete business delivery; retain only the named acceptance, persistence and standalone transaction owners");
    }

    public sealed class DeliveryLifecycleMutationTests
    {
        [Fact]
        public void Integration_delivery_lifecycle_census_rejects_typed_helper_async_delegate_and_missing_paths()
        {
            using var census = ProductionCensus.Read();
            AssertLifecycleCapabilityMemo(census);
            var types = census.Types;
            var unit = types[(KernelAssembly, LifecycleUnit)];
            var scope = types[(KernelAssembly, LifecycleScope)];
            var adapter = types[(InfrastructureAssembly, LifecycleAdapter)];
            var frame = types[(InfrastructureAssembly, LifecycleFrame)];
            var application = census.Modules.Single(module => module.Assembly.Name.Name == DeliveryApplication);
            var capabilities = new[] { unit, adapter }.SelectMany(type => type.Methods.Where(method =>
                    method.Name is "BeginTransactionAsync" or "CommitAsync" or "RollbackAsync" or "SetTenantContextAsync"))
                .Concat(adapter.Methods.Where(method => method.Name == "SetTenantContextCoreAsync"))
                .Concat(new[] { scope, frame }.SelectMany(type => type.Methods.Where(method => method.Name is "CompleteAsync" or "FailAsync")))
                .Concat(frame.Methods.Where(method => method.Name == "FailOwnedAsync"))
                .Cast<MethodReference>().Concat(new[] { typeof(DbTransaction), typeof(IDbTransaction), typeof(NpgsqlTransaction),
                        typeof(IDbContextTransaction), typeof(RelationalTransaction), typeof(DatabaseFacade) }
                    .SelectMany(type => type.GetMethods().Where(method => LifecycleTerminalMethods.Contains(method.Name, StringComparer.Ordinal)
                        || LifecycleFacadeTerminalMethods.Contains(method.Name, StringComparer.Ordinal))
                        .Where(method =>
                            method.GetParameters().Length == 0 || method.GetParameters() is [{ ParameterType: var parameter }] && parameter == typeof(CancellationToken)))
                    .Select(method => application.ImportReference(method))).ToArray();
            foreach (var capability in capabilities)
            {
                foreach (var opcode in new[] { OpCodes.Call, OpCodes.Callvirt, OpCodes.Ldftn, OpCodes.Ldvirtftn })
                    AssertMutation(census, "extra typed lifecycle authority through " + opcode.Name, () =>
                        AddCallProbe(application, "IntegrationLifecycleEscape", capability, opcode), IntegrationLifecycleOffenders);
                AssertMutation(census, "an asynchronous lifecycle helper", () =>
                    AddAsyncCallProbe(application, "AsyncIntegrationLifecycleEscape", capability), IntegrationLifecycleOffenders);
            }
            foreach (var module in census.Modules)
                AssertMutation(census, "a lifecycle bypass in " + module.Name, () =>
                    AddCallProbe(module, "IntegrationLifecycleLayerEscape", unit.Methods.Single(method => method.Name == "CommitAsync"), OpCodes.Callvirt), IntegrationLifecycleOffenders);

            foreach (var subject in new[] { adapter, frame })
            {
                var module = subject.Module;
                var declaring = subject.DeclaringType;
                AssertMutation(census, "a missing real lifecycle implementation", () =>
                {
                    if (declaring is null) module.Types.Remove(subject);
                    else declaring.NestedTypes.Remove(subject);
                    return () =>
                    {
                        if (declaring is null) module.Types.Add(subject);
                        else declaring.NestedTypes.Add(subject);
                    };
                }, IntegrationLifecycleOffenders);
            }
            AssertMutation(census, "an extra unit implementation", () =>
            {
                var probe = AddProbe(application, "AdditionalIntegrationUnit");
                probe.Interfaces.Add(new InterfaceImplementation(application.ImportReference(unit)));
                return () => application.Types.Remove(probe);
            }, IntegrationLifecycleOffenders);
            var complete = OwnedBodies(census).Where(item => item.Owner.DeclaringType.FullName == DeliveryCoordinator
                    && item.Owner.Name == "ExecuteFrameAsync").SelectMany(item => item.Body.Body.Instructions)
                .Single(instruction => instruction.Operand is MethodReference target && target.Name == "CompleteAsync"
                    && SameType(target.DeclaringType, scope));
            AssertMutation(census, "a missing real owner completion site", () =>
                ReplaceInstruction(complete, OpCodes.Ldstr, "missing owner completion"), IntegrationLifecycleOffenders);
            var physicalCommit = OwnedBodies(census).Where(item => item.Owner.DeclaringType.FullName == LifecycleAdapter
                    && item.Owner.Name == "CommitFrameAsync").SelectMany(item => item.Body.Body.Instructions)
                .Single(instruction => instruction.Operand is MethodReference target
                    && IntegrationLifecycleCapability(target, types) == "database.CommitAsync");
            AssertMutation(census, "a missing real physical completion site", () =>
                ReplaceInstruction(physicalCommit, OpCodes.Ldstr, "missing physical completion"), IntegrationLifecycleOffenders);
            var ownedFailure = frame.Methods.Single(method => method.Name == "FailOwnedAsync");
            AssertMutation(census, "an exposed private frame cleanup capability", () =>
                ChangeAttributes(() => ownedFailure.Attributes, value => ownedFailure.Attributes = value,
                    (ownedFailure.Attributes & ~MethodAttributes.MemberAccessMask) | MethodAttributes.Public), IntegrationLifecycleOffenders);
            var cleanupCalls = OwnedBodies(census).Where(item => item.Owner.DeclaringType == frame)
                .SelectMany(item => item.Body.Body.Instructions).Where(instruction => instruction.Operand is MethodReference target
                    && IntegrationLifecycleCapability(target, types) == "owned-frame.fail").ToArray();
            cleanupCalls.Should().HaveCount(2, "only explicit frame failure and disposal share the private rollback cleanup");
            foreach (var call in cleanupCalls)
                AssertMutation(census, "a missing real private frame cleanup path", () =>
                    ReplaceInstruction(call, OpCodes.Nop, null!), IntegrationLifecycleOffenders);
            foreach (var (assembly, type, name, parameters, terminalCapability) in new[]
                     {
                         (AuditAssembly, AuditStore, "WriteOwnTransactionCoreAsync",
                             new[] { "LearnStack.SharedKernel.Audit.AuditEntryDraft", "LearnStack.SharedKernel.Jobs.JobApplicationAuxiliaryResources", BoundaryCancellation }, "database.CommitAsync"),
                         (AuditAssembly, AuditStore, "WriteGlobalIdentityTransactionAsync",
                             new[] { "LearnStack.SharedKernel.Audit.GlobalIdentityCreationReference", "LearnStack.SharedKernel.Audit.AuditEntryDraft", BoundaryCancellation }, "database.CommitAsync"),
                         (AuditAssembly, AuditStore, "HasGlobalIdentityEvidenceAsync",
                             new[] { "LearnStack.SharedKernel.Audit.GlobalIdentityCreationReference", "LearnStack.SharedKernel.Audit.AuditEntryDraft", BoundaryCancellation }, "database.CommitAsync"),
                         (LifecycleIdentityAssembly, LifecycleIdentityBindings + "IdentityAuthorityDeploymentInstaller", "InstallAsync",
                             new[] { "Npgsql.NpgsqlConnection", LifecycleIdentityBindings + "IdentityAuthorityRegistration", BoundaryCancellation }, "database.CommitAsync"),
                         (LifecycleInstallerAssembly, LifecycleInstallerAssembly + ".Program", "InstallAsync",
                             LifecycleInstallerParameters, "database.CommitAsync"),
                         (LifecycleIdentityAssembly, LifecycleIdentityBindings + "IdentityAuthorityQualification", "QualifyCoreAsync",
                             new[] { BoundaryCancellation }, "database.CommitAsync"),
                         (InfrastructureAssembly, LifecycleIdempotencyStore, "OwnAsync",
                             LifecycleIdempotencyOwnerParameters, "database.CommitAsync"),
                         (InfrastructureAssembly, LifecycleAuthorizationOwner, "CompleteAsync",
                             Array.Empty<string>(), "database.CommitAsync"),
                         (InfrastructureAssembly, LifecycleEvidenceOwner, "CompleteAsync",
                             Array.Empty<string>(), "database.CommitAsync"),
                         (InfrastructureAssembly, LifecycleInvitationSmtpOwner, "ExecuteSqlAsync",
                             LifecycleInvitationSmtpSqlParameters, "database.CommitAsync"),
                         (InfrastructureAssembly, "LearnStack.Infrastructure.Jobs.PostgresBackgroundJobControlStore", "CommitAsync",
                             new[] { "LearnStack.Infrastructure.Jobs.BackgroundJobControlResources", BoundaryCancellation }, "database.CommitAsync"),
                         (InfrastructureAssembly, "LearnStack.Infrastructure.Jobs.PostgresBackgroundJobTerminalStore", "CommitAsync",
                             new[] { "LearnStack.Infrastructure.Jobs.BackgroundJobControlResources", BoundaryCancellation }, "database.CommitAsync"),
                         (InfrastructureAssembly, "LearnStack.Infrastructure.Jobs.PostgresBackgroundJobControlStore", "ProbeCommitAsync",
                             new[] { "LearnStack.Infrastructure.Jobs.BackgroundJobCommitProbe", BoundaryCancellation }, "database.RollbackAsync"),
                         (InfrastructureAssembly, "LearnStack.Infrastructure.Jobs.PostgresBackgroundJobControlStore", "ProbeExternalRecoveryAsync",
                             new[] { "LearnStack.Infrastructure.Jobs.OwnedBackgroundJobExternalRecovery", "LearnStack.Infrastructure.Jobs.BackgroundJobCommitProbe", BoundaryCancellation }, "database.RollbackAsync"),
                         (InfrastructureAssembly, "LearnStack.Infrastructure.Jobs.PostgresBackgroundJobControlStore", "ProbeExternalCheckpointAsync",
                             new[] { "LearnStack.Infrastructure.Jobs.BackgroundJobCheckpointHistoryOrigin", BoundaryCancellation }, "database.RollbackAsync"),
                         (InfrastructureAssembly, "LearnStack.Infrastructure.Jobs.PostgresBackgroundJobControlStore", "ProbeExternalTerminalNoStartAcquisitionAsync",
                             new[] { "LearnStack.Infrastructure.Jobs.OwnedBackgroundJobExternalRecovery", "LearnStack.Infrastructure.Jobs.BackgroundJobCommitProbe", BoundaryCancellation }, "database.RollbackAsync"),
                         (InfrastructureAssembly, "LearnStack.Infrastructure.Jobs.PostgresBackgroundJobControlStore", "ReadDurableObservationAsync",
                             new[] { "LearnStack.Infrastructure.Jobs.BackgroundJobObservationManifest", "System.Collections.Generic.IReadOnlyCollection`1<System.Guid>", BoundaryCancellation }, "database.RollbackAsync"),
                     })
            {
                var owner = types[(assembly, type)].Methods.Single(method => method.Name == name && ParametersMatch(method, parameters));
                var terminals = OwnedBodies(census).Where(item => item.Owner == owner)
                    .SelectMany(item => item.Body.Body.Instructions).Where(instruction => instruction.Operand is MethodReference target
                        && IntegrationLifecycleCapability(target, types) == terminalCapability).ToArray();
                terminals.Should().ContainSingle("the exact helper owner must execute its real physical terminal operation");
                AssertMutation(census, "a missing actual helper terminal operation in " + MethodId(owner), () =>
                    ReplaceInstruction(terminals[0], OpCodes.Ldstr, "missing helper terminal operation"), IntegrationLifecycleOffenders);
            }
            var idempotencyOwner = types[(InfrastructureAssembly, LifecycleIdempotencyStore)].Methods
                .Single(method => method.Name == "OwnAsync" && ParametersMatch(method, LifecycleIdempotencyOwnerParameters));
            AssertMutation(census, "an exposed idempotency transaction helper", () =>
                ChangeAttributes(() => idempotencyOwner.Attributes, value => idempotencyOwner.Attributes = value,
                    (idempotencyOwner.Attributes & ~MethodAttributes.MemberAccessMask) | MethodAttributes.Public), IntegrationLifecycleOffenders);
            AssertMutation(census, "a static idempotency transaction helper", () =>
                ChangeAttributes(() => idempotencyOwner.Attributes, value => idempotencyOwner.Attributes = value,
                    idempotencyOwner.Attributes | MethodAttributes.Static), IntegrationLifecycleOffenders);
            AssertMutation(census, "an extra idempotency helper type parameter", () =>
            {
                var parameter = new GenericParameter("Unexpected", idempotencyOwner);
                idempotencyOwner.GenericParameters.Add(parameter);
                return () => idempotencyOwner.GenericParameters.Remove(parameter);
            }, IntegrationLifecycleOffenders);
            var ownerAttribute = idempotencyOwner.CustomAttributes.Single(attribute =>
                attribute.AttributeType.FullName == "System.Runtime.CompilerServices.AsyncStateMachineAttribute");
            AssertMutation(census, "a missing generic async idempotency owner attribute", () =>
            {
                idempotencyOwner.CustomAttributes.Remove(ownerAttribute);
                return () => idempotencyOwner.CustomAttributes.Add(ownerAttribute);
            }, IntegrationLifecycleOffenders);
            var idempotencyCalls = OwnedBodies(census).SelectMany(item => item.Body.Body.Instructions)
                .Where(instruction => instruction.Operand is MethodReference target && IsIdempotencyOwnerTarget(target)).ToArray();
            idempotencyCalls.Should().HaveCount(5, "only the four store operations and exact key-metadata read may invoke their private transaction helper");
            foreach (var call in idempotencyCalls)
            {
                AssertMutation(census, "a missing actual idempotency helper invocation", () =>
                    ReplaceInstruction(call, OpCodes.Nop, null!), IntegrationLifecycleOffenders);
                AssertMutation(census, "an idempotency helper borrowed as a delegate by its admitted caller", () =>
                    ReplaceInstruction(call, OpCodes.Ldftn, call.Operand), IntegrationLifecycleOffenders);
            }
            var genericTarget = (MethodReference)idempotencyCalls[0].Operand;
            foreach (var opcode in new[] { OpCodes.Call, OpCodes.Callvirt, OpCodes.Ldftn, OpCodes.Ldvirtftn })
                AssertMutation(census, "an extra idempotency helper caller through " + opcode.Name, () =>
                    AddCallProbe(application, "BorrowedIdempotencyOwner", genericTarget, opcode), IntegrationLifecycleOffenders);
            AssertMutation(census, "an asynchronous extra idempotency helper caller", () =>
                AddAsyncCallProbe(application, "AsyncBorrowedIdempotencyOwner", genericTarget), IntegrationLifecycleOffenders);
            foreach (var call in idempotencyCalls)
            {
                var constructed = (GenericInstanceMethod)call.Operand;
                AssertMutation(census, "a changed idempotency helper result instantiation", () =>
                {
                    var original = constructed.GenericArguments[0];
                    constructed.GenericArguments[0] = application.TypeSystem.Object;
                    return () => constructed.GenericArguments[0] = original;
                }, IntegrationLifecycleOffenders);
            }
            var metadataReader = types[(InfrastructureAssembly, LifecycleIdempotencyStore)].Methods
                .Single(method => method.Name == "ReadKeyMetadataAsync");
            AssertMutation(census, "a changed tenant-bound key metadata result", () =>
            {
                var original = metadataReader.ReturnType;
                metadataReader.ReturnType = application.TypeSystem.Object;
                return () => metadataReader.ReturnType = original;
            }, IntegrationLifecycleOffenders);
            var announcements = OwnedBodies(census).SelectMany(item => item.Body.Body.Instructions)
                .Where(instruction => instruction.Operand is MethodReference target
                    && IntegrationLifecycleCapability(target, types) == "unit.announce").ToArray();
            announcements.Should().HaveCount(3, "Fix: retain the ordinary owner and both durable transport announcement sites");
            foreach (var announcement in announcements)
                AssertMutation(census, "a missing real tenant announcement site", () =>
                    ReplaceInstruction(announcement, OpCodes.Ldstr, "missing tenant announcement"), IntegrationLifecycleOffenders);
            var readAnnouncements = OwnedBodies(census).SelectMany(item => item.Body.Body.Instructions)
                .Where(instruction => instruction.Operand is MethodReference target
                    && IntegrationLifecycleCapability(target, types) is "unit.announce-wide" or "owned-unit.announce").ToArray();
            readAnnouncements.Should().HaveCount(6, "the common owner, two fixed public overloads and the three entry owners use their exact announcement paths");
            foreach (var announcement in readAnnouncements)
            {
                AssertMutation(census, "a missing actual operation read announcement path", () =>
                    ReplaceInstruction(announcement, OpCodes.Nop, null!), IntegrationLifecycleOffenders);
                AssertMutation(census, "a delegated actual operation read announcement path", () =>
                    ReplaceInstruction(announcement, OpCodes.Ldftn, announcement.Operand), IntegrationLifecycleOffenders);
            }
            var coreForwardingArguments = OwnedBodies(census).Where(item => item.Owner.DeclaringType == adapter)
                .SelectMany(item =>
                {
                    var instructions = item.Body.Body.Instructions.Where(instruction => instruction.OpCode != OpCodes.Nop).ToArray();
                    return instructions.Select((instruction, index) => (instruction, index))
                        .Where(pair => pair.instruction.Operand is MethodReference target
                            && target.DeclaringType.FullName == LifecycleAdapter && target.Name == "SetTenantContextCoreAsync"
                            && pair.index >= 3)
                        .SelectMany(pair => CoreWitnessArguments(instructions, pair.index) is { } slots
                            ? slots.Select(slot => instructions[slot]) : []);
                }).ToArray();
            coreForwardingArguments.Should().HaveCount(15, "each of five exact callers supplies its three closed entry witness arguments");
            foreach (var argument in coreForwardingArguments)
                AssertMutation(census, "an altered entry witness forwarded to the tenant core", () =>
                    ReplaceInstruction(argument, argument.OpCode == OpCodes.Ldnull ? OpCodes.Ldc_I4_0 : OpCodes.Ldnull, null!),
                    IntegrationLifecycleOffenders);
            var defaultWitness = unit.Methods.Single(method => method.Name == "SetTenantContextAsync" && method.Parameters.Count == 3);
            var defaultThrow = defaultWitness.Body.Instructions.Single(instruction => instruction.OpCode == OpCodes.Throw);
            AssertMutation(census, "a witness-capable fallback on units without a physical binder", () =>
                ReplaceInstruction(defaultThrow, OpCodes.Ret, null!), IntegrationLifecycleOffenders);
            foreach (var view in new[] { LifecycleAuthorizationView, LifecycleEvidenceView })
            {
                var confined = types[(InfrastructureAssembly, view)];
                AssertMutation(census, "a witness override on a confined child", () =>
                {
                    var overload = new MethodDefinition("SetTenantContextAsync", Mono.Cecil.MethodAttributes.Public, defaultWitness.ReturnType);
                    foreach (var parameter in defaultWitness.Parameters)
                        overload.Parameters.Add(new ParameterDefinition(parameter.ParameterType));
                    overload.Body.Instructions.Add(Instruction.Create(OpCodes.Ldnull));
                    overload.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
                    confined.Methods.Add(overload);
                    return () => confined.Methods.Remove(overload);
                }, IntegrationLifecycleOffenders);
            }
            var clean = AddProbe(application, "CleanIntegrationLifecycleObserver");
            foreach (var method in unit.Methods.Where(method => method.IsGetter || method.Name == "MarkRollbackOnly")
                         .Concat(scope.Methods.Where(method => method.IsGetter)))
                AddCall(clean, "Observe" + method.Name, method, OpCodes.Callvirt);
            try { IntegrationLifecycleOffenders(census).Should().BeEmpty("ambient reads and poisoning cannot grant commit ownership"); }
            finally { application.Types.Remove(clean); }

            using var probes = ModuleDefinition.ReadModule(typeof(OutboxDispatchConventionTests).Assembly.Location);
            census.Modules.Add(probes);
            try
            {
                var sites = CallSites(census).Where(site => !site.Owner.StartsWith(probes.Assembly.Name.Name + ":", StringComparison.Ordinal)
                    || site.Owner.Contains("/IntegrationLifecycleProbe", StringComparison.Ordinal));
                var offenders = IntegrationLifecycleCallsiteOffenders(census.Types, sites);
                foreach (var name in new[] { "Commit", "Rollback", "Begin", "Complete", "Fail", "Concrete", "RawCommit", "RawRollback",
                             "ConcreteRaw", "InheritedUnit", "InheritedRaw", "Async", "Capture", "Run",
                             "Announce", "ConcreteAnnounce", "InheritedAnnounce", "AsyncAnnounce", "CaptureAnnouncement",
                             "EfCommit", "EfRollback", "EfCommitAsync", "EfRollbackAsync", "EfConcreteCommitAsync", "EfCurrentCommitAsync",
                             "EfFacadeCommit", "EfFacadeRollback", "EfFacadeCommitAsync", "EfFacadeRollbackAsync", "EfAsync", "EfCapture" })
                    offenders.Should().Contain(offender => offender.Contains("::" + name + "(", StringComparison.Ordinal),
                        "Fix: the real lifecycle predicate must reject compiled " + name);
                offenders.Should().NotContain(offender => offender.Contains("/IntegrationLifecycleProbeClean::", StringComparison.Ordinal),
                    "ordinary unit observations and rollback-only marking remain available");
            }
            finally { census.Modules.Remove(probes); }
        }
    }

    private static SortedSet<string> IntegrationLifecycleOffenders(ProductionCensus census)
    {
        var offenders = new SortedSet<string>(StringComparer.Ordinal);
        CheckSet(offenders, "lifecycle production assemblies", census.Modules.Select(module => module.Assembly.Name.Name), ProductionAssemblies.Names());
        var types = census.Types;
        foreach (var subject in new[] { (KernelAssembly, LifecycleUnit), (KernelAssembly, LifecycleScope),
                     (InfrastructureAssembly, LifecycleAdapter), (InfrastructureAssembly, LifecycleFrame),
                     (InfrastructureAssembly, LifecycleAuthorizationView), (InfrastructureAssembly, LifecycleEvidenceView) })
            if (!types.ContainsKey(subject)) offenders.Add("Missing lifecycle subject: " + subject.Item2);
        if (offenders.Count != 0) return offenders;
        // The detector reads one stable metadata graph. Its mutation and undo
        // each invoke a new detector and therefore get a new classifier memo.
        var classification = new LifecycleCapabilityMemo(types);
        var unit = types[(KernelAssembly, LifecycleUnit)];
        var scope = types[(KernelAssembly, LifecycleScope)];
        var adapter = types[(InfrastructureAssembly, LifecycleAdapter)];
        var frame = types[(InfrastructureAssembly, LifecycleFrame)];
        var confined = types[(InfrastructureAssembly, LifecycleAuthorizationView)];
        var evidenceView = types[(InfrastructureAssembly, LifecycleEvidenceView)];
        CheckSet(offenders, "unit lifecycle implementations", types.Values.Where(type => !type.IsInterface && Derives(type, unit, types)).Select(TypeId),
            [TypeId(adapter), TypeId(confined), TypeId(evidenceView)]);
        foreach (var view in new[] { confined, evidenceView })
            if (!view.IsSealed || !view.IsNestedPrivate
                || view.Methods.Any(method => method.Name == "SetTenantContextAsync" && method.Parameters.Count != 2))
                offenders.Add("The confined child retains its closed narrow-only unit view and inherits witness refusal: " + view.FullName);
        CheckSet(offenders, "frame lifecycle implementations", types.Values.Where(type => !type.IsInterface && Derives(type, scope, types)).Select(TypeId), [TypeId(frame)]);
        if (!adapter.IsSealed || !frame.IsSealed || !frame.IsNestedPrivate) offenders.Add("The unit adapter and its private frame must remain sealed");
        var ownedFailures = frame.Methods.Where(method => method.Name == "FailOwnedAsync").ToArray();
        if (ownedFailures.Length != 1 || !ownedFailures[0].IsPrivate || ownedFailures[0].IsStatic
            || ownedFailures[0].HasGenericParameters || ownedFailures[0].Parameters.Count != 0
            || ownedFailures[0].ReturnType.FullName != LifecycleTask)
            offenders.Add("Private frame cleanup remains one closed parameterless rollback implementation");
        foreach (var type in new[] { unit, adapter })
        {
            CheckLifecycleDeclarations(type, "BeginTransactionAsync", LifecycleScopeTask,
                [[BoundaryCancellation], ["LearnStack.SharedKernel.Persistence.TransactionMode", BoundaryCancellation]]);
            CheckLifecycleDeclarations(type, "CommitAsync", LifecycleTask, [[BoundaryCancellation]]);
            CheckLifecycleDeclarations(type, "RollbackAsync", LifecycleTask, [[BoundaryCancellation]]);
            CheckLifecycleDeclarations(type, "SetTenantContextAsync", LifecycleTask,
                [["LearnStack.SharedKernel.Tenancy.ITenantContext", BoundaryCancellation],
                 ["LearnStack.SharedKernel.Tenancy.ITenantContext", LifecycleReadWitness, BoundaryCancellation]]);
        }
        var core = adapter.Methods.Where(method => method.Name == "SetTenantContextCoreAsync").ToArray();
        if (core.Length != 1 || !core[0].IsPrivate || core[0].IsStatic || core[0].HasGenericParameters
            || core[0].ReturnType.FullName != LifecycleTask || !ParametersMatch(core[0],
                ["LearnStack.SharedKernel.Tenancy.ITenantContext", LifecycleReadWitness, "System.Boolean", BoundaryCancellation, LifecycleInvitationWitness, LifecycleConsentWitness,
                    LifecycleDataRequestWitness]))
            offenders.Add("The ordinary tenant setter retains one private witness-aware core");
        // The two ordinary setters may not manufacture either entry witness. Each
        // entry owner forwards only its own captured witness to the private core.
        foreach (var item in OwnedBodies(census).Where(item => item.Owner.DeclaringType == adapter))
        {
            var instructions = item.Body.Body.Instructions.Where(instruction => instruction.OpCode != OpCodes.Nop).ToArray();
            for (var index = 0; index < instructions.Length; index++)
            {
                if (instructions[index].Operand is not MethodReference target || target.DeclaringType.FullName != LifecycleAdapter
                    || target.Name != "SetTenantContextCoreAsync") continue;
                var invitationOwner = item.Owner.Name == "BeginInvitationEntryTransactionAsync";
                var consentOwner = item.Owner.Name == "BeginConsentSubjectTransactionAsync";
                var dataRequestOwner = item.Owner.Name == "BeginOwnDataRequestTransactionAsync";
                // Loading an async captured field also loads the state-machine receiver, so each
                // captured witness argument is two instructions and each absent one is one.
                if (CoreWitnessArguments(instructions, index) is not { } slots)
                { offenders.Add("Tenant context core witness arguments are missing"); continue; }
                bool CapturedWitness(int position, string type) => position > 0
                    && instructions[position - 1].OpCode == OpCodes.Ldarg_0
                    && instructions[position].OpCode == OpCodes.Ldfld
                    && instructions[position].Operand is FieldReference field && field.Name == "witness"
                    && field.FieldType.FullName == type && field.DeclaringType.FullName == item.Body.DeclaringType.FullName
                    && item.Owner.Parameters.Count(parameter => parameter.Name == "witness" && parameter.ParameterType.FullName == type) == 1;
                if (!(invitationOwner ? CapturedWitness(slots[0], LifecycleInvitationWitness) : instructions[slots[0]].OpCode == OpCodes.Ldnull)
                    || !(consentOwner ? CapturedWitness(slots[1], LifecycleConsentWitness) : instructions[slots[1]].OpCode == OpCodes.Ldnull)
                    || !(dataRequestOwner ? CapturedWitness(slots[2], LifecycleDataRequestWitness) : instructions[slots[2]].OpCode == OpCodes.Ldnull))
                    offenders.Add("Tenant context core must receive only the exact entry owner's witness: " + MethodId(item.Owner));
            }
        }
        var defaultWide = unit.Methods.Where(method => method.Name == "SetTenantContextAsync"
            && ParametersMatch(method, ["LearnStack.SharedKernel.Tenancy.ITenantContext", LifecycleReadWitness, BoundaryCancellation])).ToArray();
        if (defaultWide.Length != 1 || !defaultWide[0].HasBody
            || !defaultWide[0].Body.Instructions.Where(instruction => instruction.OpCode != OpCodes.Nop).Select(instruction => instruction.OpCode.Code)
                .SequenceEqual([Code.Ldstr, Code.Newobj, Code.Throw])
            || defaultWide[0].Body.Instructions.Count(instruction => instruction.Operand is MethodReference target
                && target.DeclaringType.FullName == "System.InvalidOperationException" && target.Name == ".ctor") != 1)
            offenders.Add("Units without the physical read binding capability default-deny the witness overload");
        foreach (var instruction in OwnedBodies(census).SelectMany(item => item.Body.Body.Instructions)
                     .Where(instruction => instruction.Operand is MethodReference target
                         && classification.Classify(target) is "unit.announce" or "unit.announce-wide" or "owned-unit.announce"))
            if (instruction.OpCode != OpCodes.Call && instruction.OpCode != OpCodes.Callvirt)
                offenders.Add("A tenant announcement cannot escape its actual caller as a delegate");
        foreach (var type in new[] { scope, frame })
        {
            CheckLifecycleDeclarations(type, "CompleteAsync", LifecycleTask, [[BoundaryCancellation]]);
            CheckLifecycleDeclarations(type, "FailAsync", LifecycleTask, [[BoundaryCancellation]]);
        }
        CheckIdempotencyLifecycleOwner(census, offenders);
        offenders.UnionWith(IntegrationLifecycleCallsiteOffenders(types, CallSites(census), classification));
        return offenders;

        void CheckLifecycleDeclarations(TypeDefinition type, string name, string returnType, string[][] signatures)
        {
            var declarations = type.Methods.Where(method => method.Name == name).ToArray();
            if (declarations.Length != signatures.Length || declarations.Any(method => method.IsStatic || !method.IsPublic || method.ReturnType.FullName != returnType)
                || signatures.Any(signature => declarations.Count(method => ParametersMatch(method, signature)) != 1))
                offenders.Add("Unexpected lifecycle declaration: " + TypeId(type) + "." + name);
        }
    }

    private static bool IsIdempotencyOwnerTarget(MethodReference target) =>
        Key(target.DeclaringType) == (InfrastructureAssembly, LifecycleIdempotencyStore) && target.Name == "OwnAsync";

    private static void CheckIdempotencyLifecycleOwner(ProductionCensus census, SortedSet<string> offenders)
    {
        if (!census.Types.TryGetValue((InfrastructureAssembly, LifecycleIdempotencyStore), out var store))
        {
            offenders.Add("Missing durable idempotency transaction owner");
            return;
        }
        var owners = store.Methods.Where(method => method.Name == "OwnAsync").ToArray();
        if (!store.IsSealed || owners.Length != 1 || !owners[0].IsPrivate || owners[0].IsStatic
            || !owners[0].HasBody || owners[0].GenericParameters.Count != 1
            || owners[0].ReturnType.FullName != "System.Threading.Tasks.Task`1<T>"
            || !ParametersMatch(owners[0], LifecycleIdempotencyOwnerParameters)
            || owners[0].CustomAttributes.Count(attribute =>
                attribute.AttributeType.FullName == "System.Runtime.CompilerServices.AsyncStateMachineAttribute") != 1)
        {
            offenders.Add("Durable idempotency retains its exact private instance generic async transaction helper");
            return;
        }
        var owner = owners[0];
        var callers = new Dictionary<string, MethodDefinition>(StringComparer.Ordinal);
        foreach (var name in LifecycleIdempotencyCallers)
        {
            var methods = store.Methods.Where(method => method.Name == name).ToArray();
            if (methods.Length != 1 || !methods[0].IsPublic || methods[0].IsStatic || methods[0].HasGenericParameters
                || methods[0].ReturnType is not GenericInstanceType result || result.ElementType.FullName != "System.Threading.Tasks.Task`1"
                || result.GenericArguments.Count != 1)
                offenders.Add("Missing or changed durable idempotency helper caller: " + name);
            else callers.Add(MethodId(methods[0]), methods[0]);
        }
        var metadata = store.Methods.Where(method => method.Name == "ReadKeyMetadataAsync").ToArray();
        if (metadata.Length != 1 || metadata[0].ReturnType.FullName !=
                "System.Threading.Tasks.Task`1<LearnStack.SharedKernel.Idempotency.CustomFieldIdempotencyKeyMetadata>"
            || !ParametersMatch(metadata[0], ["LearnStack.SharedKernel.Identifiers.TenantId", "System.String", BoundaryCancellation]))
            offenders.Add("The key-metadata helper caller retains its exact tenant-bound signature");
        var calls = CallSites(census).Where(site => IsIdempotencyOwnerTarget(site.Target)).ToArray();
        CheckSet(offenders, "private idempotency transaction helper callers", calls.Select(site => site.Owner), callers.Keys);
        foreach (var site in calls)
        {
            // Constructed generic references normalize only to this exact declared
            // method. Same-name methods, other assemblies and delegates gain no authority.
            if (site.Target is not GenericInstanceMethod generic || generic.GenericArguments.Count != 1
                || MethodId(generic.ElementMethod) != MethodId(owner)
                || !callers.TryGetValue(site.Owner, out var caller)
                || generic.GenericArguments[0].FullName != ((GenericInstanceType)caller.ReturnType).GenericArguments[0].FullName)
                offenders.Add("Unexpected durable idempotency helper target: " + site.Owner);
        }
        foreach (var item in OwnedBodies(census).Where(item => item.Owner.DeclaringType == store && callers.ContainsKey(MethodId(item.Owner))))
            foreach (var instruction in item.Body.Body.Instructions.Where(instruction =>
                         instruction.Operand is MethodReference target && IsIdempotencyOwnerTarget(target)))
                if (instruction.OpCode != OpCodes.Call)
                    offenders.Add("The private idempotency transaction helper cannot escape its direct caller as a delegate");
    }

    private static SortedSet<string> IntegrationLifecycleCallsiteOffenders(
        Dictionary<(string Assembly, string Type), TypeDefinition> types,
        IEnumerable<(string Owner, MethodReference Target)> sites,
        LifecycleCapabilityMemo? classification = null)
    {
        // Direct callsite controls own their fresh memo; the complete detector
        // shares only its current evaluation's memo with this final traversal.
        classification ??= new LifecycleCapabilityMemo(types);
        var offenders = new SortedSet<string>(StringComparer.Ordinal);
        var expected = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["unit.begin"] = [Owner(InfrastructureAssembly, LifecycleAcceptance, "AcceptAsync")],
            ["unit.begin-mode"] = [Owner(DeliveryApplication, DeliveryCoordinator, "ExecuteCoreAsync"),
                Owner(DeliveryApplication, DeliveryPrepared, "CreateAsync"), Owner(InfrastructureAssembly, LifecycleAdapter, "BeginTransactionAsync", [BoundaryCancellation]),
                Owner(LifecycleIdentityAssembly, LifecycleInvitationLookup, "LookupAsync"),
                Owner("LearnStack.Modules.Tenancy.Infrastructure", LifecycleConsentLookup, "LookupAsync"),
                Owner(LifecycleIdentityAssembly, LifecycleDataRequestLookup, "LookupAsync")],
            ["unit.commit"] = [Owner(InfrastructureAssembly, LifecycleFrame, "CompleteAsync")],
            ["unit.rollback"] = [],
            ["unit.announce"] = [Owner(DeliveryApplication, DeliveryCoordinator, "ExecuteFrameAsync"),
                Owner(DeliveryApplication, DeliveryPrepared, "CreateAsync"), Owner(InfrastructureAssembly, LifecycleAcceptance, "AcceptAsync")],
            ["unit.announce-wide"] = [Owner(DeliveryApplication, DeliveryCoordinator, "ExecuteFrameAsync")],
            ["owned-unit.announce"] = [Owner(InfrastructureAssembly, LifecycleAdapter, "SetTenantContextAsync",
                ["LearnStack.SharedKernel.Tenancy.ITenantContext", BoundaryCancellation]),
                Owner(InfrastructureAssembly, LifecycleAdapter, "SetTenantContextAsync",
                ["LearnStack.SharedKernel.Tenancy.ITenantContext", LifecycleReadWitness, BoundaryCancellation]),
                Owner(InfrastructureAssembly, LifecycleAdapter, "BeginInvitationEntryTransactionAsync"),
                Owner(InfrastructureAssembly, LifecycleAdapter, "BeginConsentSubjectTransactionAsync"),
                Owner(InfrastructureAssembly, LifecycleAdapter, "BeginOwnDataRequestTransactionAsync")],
            ["scope.complete"] = [Owner(DeliveryApplication, DeliveryCoordinator, "ExecuteFrameAsync"), Owner(InfrastructureAssembly, LifecycleAcceptance, "AcceptAsync"),
                Owner(DeliveryApplication, LifecycleGlobalPrepared, "CompleteExistingAsync"),
                Owner(LifecycleIdentityAssembly, LifecycleIdentityBindings + "GlobalIdentityBindingService", "ResolveExistingAsync"),
                Owner(LifecycleIdentityAssembly, LifecycleIdentityBindings + "GlobalIdentityBindingService", "DebitAttemptAsync"),
                Owner(LifecycleIdentityAssembly, LifecycleIdentityBindings + "GlobalIdentityBindingService", "ReadScopesAsync"),
                Owner(LifecycleIdentityAssembly, LifecycleInvitationLookup, "LookupAsync"),
                Owner("LearnStack.Modules.Tenancy.Infrastructure", LifecycleConsentLookup, "LookupAsync"),
                Owner(LifecycleIdentityAssembly, LifecycleDataRequestLookup, "LookupAsync"),
                Owner("LearnStack.Modules.Tenancy.Infrastructure", "LearnStack.Modules.Tenancy.Infrastructure.Persistence.PreContextSelfDiscoveryScopeReader", "ReadAsync")],
            ["scope.fail"] = [Owner(DeliveryApplication, DeliveryCoordinator, "ExecuteFrameAsync"), Owner(DeliveryApplication, DeliveryCoordinator, "ExecuteFrameAsync"),
                Owner(DeliveryApplication, DeliveryPrepared, "CreateAsync"), Owner(InfrastructureAssembly, LifecycleAcceptance, "AcceptAsync"),
                Owner(DeliveryApplication, LifecycleGlobalPrepared, "CreateAsync"),
                Owner(DeliveryApplication, LifecycleGlobalPrepared, "FailBeforeConsumptionAsync")],
            ["owned-frame.fail"] = [Owner(InfrastructureAssembly, LifecycleFrame, "FailAsync"), Owner(InfrastructureAssembly, LifecycleFrame, "DisposeAsync")],
            ["database.CommitAsync"] =
            [
                Owner(InfrastructureAssembly, LifecycleAdapter, "CommitFrameAsync"),
                // ADR-0097: one private machine transaction owner, never business completion.
                Owner(InfrastructureAssembly, "LearnStack.Infrastructure.Identity.ProviderEvents.ProviderEventIntakeSource", "ExecuteAsync"),
                // ADR-0079/Standard 05: this private helper commits only its own short
                // app-role receipt transaction, never the ambient business owner.
                Owner(InfrastructureAssembly, LifecycleIdempotencyStore, "OwnAsync", LifecycleIdempotencyOwnerParameters),
                Owner(InfrastructureAssembly, LifecycleAuthorizationOwner, "CompleteAsync"),
                Owner(InfrastructureAssembly, LifecycleEvidenceOwner, "CompleteAsync"),
                // ADR-0093: the confined provider connector commits only its exact
                // custody/evidence SQL operation, never business or job completion.
                Owner(InfrastructureAssembly, LifecycleInvitationSmtpOwner, "ExecuteSqlAsync", LifecycleInvitationSmtpSqlParameters),
                Owner(InfrastructureAssembly, Store, "AcquireAsync"), Owner(InfrastructureAssembly, Store, "TryTerminalizeAsync"),
                Owner(InfrastructureAssembly, DeliveryStore, "AcquireAsync"), Owner(InfrastructureAssembly, DeliveryStore, "UpdateAsync"),
                // ADR-0103: the operator's fenced replay and reset each own one short transaction of their own on the
                // dispatcher role, never business completion.
                Owner(InfrastructureAssembly, DeliveryStore, "TryTerminalizeAsync"), Owner(InfrastructureAssembly, DeliveryStore, "ReplayCoreAsync"),
                Owner(InfrastructureAssembly, Store, "ResetCoreAsync"),
                // Routing publishes a claim only after this owned operation acknowledges COMMIT and joins cleanup.
                Owner(InfrastructureAssembly, "LearnStack.Infrastructure.Jobs.PostgresBackgroundJobRoutingStore", "TryClaimOwnedAsync"),
                // Bridge transport hints own short privileged transactions, never business completion.
                Owner(InfrastructureAssembly, "LearnStack.Infrastructure.Jobs.PostgresBackgroundJobBridgeStore", "TryClaimAsync"),
                Owner(InfrastructureAssembly, "LearnStack.Infrastructure.Jobs.PostgresBackgroundJobBridgeStore", "UpdateAsync"),
                Owner(AuditAssembly, AuditStore, "WriteOwnTransactionCoreAsync",
                    ["LearnStack.SharedKernel.Audit.AuditEntryDraft", "LearnStack.SharedKernel.Jobs.JobApplicationAuxiliaryResources", BoundaryCancellation]),
                Owner(AuditAssembly, AuditStore, "WriteGlobalIdentityTransactionAsync",
                    ["LearnStack.SharedKernel.Audit.GlobalIdentityCreationReference", "LearnStack.SharedKernel.Audit.AuditEntryDraft", BoundaryCancellation]),
                Owner(AuditAssembly, AuditStore, "HasGlobalIdentityEvidenceAsync",
                    ["LearnStack.SharedKernel.Audit.GlobalIdentityCreationReference", "LearnStack.SharedKernel.Audit.AuditEntryDraft", BoundaryCancellation]),
                Owner(LifecycleIdentityAssembly, LifecycleIdentityBindings + "IdentityAuthorityDeploymentInstaller", "InstallAsync",
                    ["Npgsql.NpgsqlConnection", LifecycleIdentityBindings + "IdentityAuthorityRegistration", BoundaryCancellation]),
                // ADR-0109: only this deployment child commits the authority and witness key together.
                Owner(LifecycleInstallerAssembly, LifecycleInstallerAssembly + ".Program", "InstallAsync", LifecycleInstallerParameters),
                Owner(LifecycleIdentityAssembly, LifecycleIdentityBindings + "IdentityAuthorityQualification", "QualifyCoreAsync", [BoundaryCancellation]),
                // ADR-0104: the offline rebind owns two transactions of its own on its confined role, never business
                // completion: the intent row commits alone, and the issuer change commits with its result row.
                Owner(LifecycleIdentityAssembly, LifecycleIdentityBindings + "IdentityIssuerRebind", "CommitAsync"),
                Owner(LifecycleIdentityAssembly, LifecycleIdentityBindings + "IdentityIssuerRebind", "TryWriteIntentAsync"),
                Owner(InfrastructureAssembly, "LearnStack.Infrastructure.Jobs.PostgresBackgroundJobControlStore", "CommitAsync",
                    ["LearnStack.Infrastructure.Jobs.BackgroundJobControlResources", BoundaryCancellation]),
                Owner(InfrastructureAssembly, "LearnStack.Infrastructure.Jobs.PostgresBackgroundJobTerminalStore", "CommitAsync",
                    ["LearnStack.Infrastructure.Jobs.BackgroundJobControlResources", BoundaryCancellation]),
                Owner(AuditAssembly, "LearnStack.Infrastructure.Audit.AuditConfigService", "LoadAsync"),
                Owner(InfrastructureAssembly, LifecyclePlatform, "RecordAsync"), Owner(InfrastructureAssembly, LifecyclePlatform + "/Handle", "CommitAsync"),
                // ADR-0044 Amendment 18: the checkpoint commits the intent row alone before the provider is called.
                Owner(InfrastructureAssembly, LifecyclePlatform + "/Handle", "WriteIntentAsync"),
                Owner(InfrastructureAssembly, "LearnStack.Infrastructure.MultiTenancy.CachedHostToTenantResolver", "ReadAsync"),
                Owner(InfrastructureAssembly, "LearnStack.Infrastructure.MultiTenancy.OrganizationScopeValidator", "BelongsToTenantAsync"),
                Owner("LearnStack.Modules.Tenancy.Infrastructure", "LearnStack.Modules.Tenancy.Infrastructure.FeatureFlags", "LoadTenantFlagsAsync"),
                // ADR-0099 Amendment 6 (H): the native self read's host-only READ ONLY federation alias setter.
                Owner(LifecycleIdentityAssembly, "LearnStack.Modules.Identity.Infrastructure.Persistence.FederationHostAliasReader", "ReadAsync"),
            ],
            ["database.RollbackAsync"] = [Owner(InfrastructureAssembly, LifecycleAdapter, "RollbackCoreAsync"),
                Owner(InfrastructureAssembly, LifecyclePlatform + "/Handle", "DisposeAsync"),
                // ADR-0104: a rebind whose target is already stored ends its own read-only transaction, writing nothing.
                Owner(LifecycleIdentityAssembly, LifecycleIdentityBindings + "IdentityIssuerRebind", "RunCoreAsync"),
                Owner(InfrastructureAssembly, "LearnStack.Infrastructure.Jobs.PostgresBackgroundJobControlStore", "ProbeCommitAsync",
                    ["LearnStack.Infrastructure.Jobs.BackgroundJobCommitProbe", BoundaryCancellation]),
                // Read-only metadata probes own a separate connection/transaction and join its actual rollback/cleanup.
                Owner(InfrastructureAssembly, "LearnStack.Infrastructure.Jobs.PostgresBackgroundJobControlStore", "ProbeExternalRecoveryAsync",
                    ["LearnStack.Infrastructure.Jobs.OwnedBackgroundJobExternalRecovery", "LearnStack.Infrastructure.Jobs.BackgroundJobCommitProbe", BoundaryCancellation]),
                Owner(InfrastructureAssembly, "LearnStack.Infrastructure.Jobs.PostgresBackgroundJobControlStore", "ProbeExternalCheckpointAsync",
                    ["LearnStack.Infrastructure.Jobs.BackgroundJobCheckpointHistoryOrigin", BoundaryCancellation]),
                Owner(InfrastructureAssembly, "LearnStack.Infrastructure.Jobs.PostgresBackgroundJobControlStore", "ProbeExternalTerminalNoStartAcquisitionAsync",
                    ["LearnStack.Infrastructure.Jobs.OwnedBackgroundJobExternalRecovery", "LearnStack.Infrastructure.Jobs.BackgroundJobCommitProbe", BoundaryCancellation]),
                Owner(InfrastructureAssembly, "LearnStack.Infrastructure.Jobs.PostgresBackgroundJobControlStore", "ReadDurableObservationAsync",
                    ["LearnStack.Infrastructure.Jobs.BackgroundJobObservationManifest", "System.Collections.Generic.IReadOnlyCollection`1<System.Guid>", BoundaryCancellation])],
            ["database.Commit"] = [],
            ["database.Rollback"] = [],
        };
        var actual = sites.Select(site => (site.Owner, site.Target, Capability: classification.Classify(site.Target)))
            .Where(site => site.Capability is not null).ToArray();
        foreach (var (capability, owners) in expected)
            CheckSet(offenders, "typed lifecycle " + capability, actual.Where(site => site.Capability == capability).Select(site => site.Owner), owners);
        foreach (var site in actual.Where(site => !expected.ContainsKey(site.Capability!)))
            offenders.Add("Unexpected lifecycle signature: " + site.Owner + " -> " + site.Target.FullName);
        return offenders;

        string Owner(string assembly, string typeName, string name, string[]? parameters = null)
        {
            if (!types.TryGetValue((assembly, typeName), out var type))
            {
                offenders.Add("Missing actual lifecycle owner: " + typeName);
                return "missing:" + typeName + "." + name;
            }
            var methods = type.Methods.Where(method => method.Name == name && (parameters is null || ParametersMatch(method, parameters))).ToArray();
            if (methods.Length == 1) return MethodId(methods[0]);
            offenders.Add("Missing or ambiguous lifecycle owner: " + typeName + "." + name);
            return "missing:" + typeName + "." + name;
        }
    }

    /// <summary>
    /// The instruction index of each of the core's three trailing entry-witness arguments — invitation, consent,
    /// own data request, in declaration order — read backwards from the call. An absent witness is one
    /// <c>ldnull</c>; a captured one is the state-machine receiver and its field load, so it spans two.
    /// </summary>
    private static int[]? CoreWitnessArguments(Instruction[] instructions, int call)
    {
        var slots = new int[3];
        var position = call - 1;
        for (var slot = slots.Length - 1; slot >= 0; slot--)
        {
            if (position < 0) return null;
            slots[slot] = position;
            position -= instructions[position].OpCode == OpCodes.Ldfld ? 2 : 1;
        }
        return slots;
    }

    private static string? IntegrationLifecycleCapability(MethodReference target,
        Dictionary<(string Assembly, string Type), TypeDefinition> types)
    {
        var name = target.Name[(target.Name.LastIndexOf('.') + 1)..];
        var cancellation = ParametersMatch(target, [BoundaryCancellation]);
        if (target.DeclaringType.FullName == LifecycleAdapter && name == "SetTenantContextCoreAsync")
            return ParametersMatch(target, ["LearnStack.SharedKernel.Tenancy.ITenantContext", LifecycleReadWitness, "System.Boolean", BoundaryCancellation, LifecycleInvitationWitness, LifecycleConsentWitness,
                    LifecycleDataRequestWitness])
                && target.ReturnType.FullName == LifecycleTask ? "owned-unit.announce" : "invalid-owned-unit-announce";
        if (types.TryGetValue((InfrastructureAssembly, LifecycleFrame), out var frame)
            && SameType(target.DeclaringType, frame) && name == "FailOwnedAsync")
            return target.Parameters.Count == 0 && target.ReturnType.FullName == LifecycleTask
                ? "owned-frame.fail" : "invalid-owned-frame";
        if (types.TryGetValue((KernelAssembly, LifecycleUnit), out var unit)
            && (SameType(target.DeclaringType, unit) || Derives(target.DeclaringType, unit, types)))
            return name switch
            {
                "BeginTransactionAsync" when cancellation && target.ReturnType.FullName == LifecycleScopeTask => "unit.begin",
                "BeginTransactionAsync" when ParametersMatch(target, ["LearnStack.SharedKernel.Persistence.TransactionMode", BoundaryCancellation])
                    && target.ReturnType.FullName == LifecycleScopeTask => "unit.begin-mode",
                "CommitAsync" when cancellation && target.ReturnType.FullName == LifecycleTask => "unit.commit",
                "RollbackAsync" when cancellation && target.ReturnType.FullName == LifecycleTask => "unit.rollback",
                "SetTenantContextAsync" when ParametersMatch(target, ["LearnStack.SharedKernel.Tenancy.ITenantContext", BoundaryCancellation])
                    && target.ReturnType.FullName == LifecycleTask => "unit.announce",
                "SetTenantContextAsync" when ParametersMatch(target, ["LearnStack.SharedKernel.Tenancy.ITenantContext", LifecycleReadWitness, BoundaryCancellation])
                    && target.ReturnType.FullName == LifecycleTask => "unit.announce-wide",
                "BeginTransactionAsync" or "CommitAsync" or "RollbackAsync" or "SetTenantContextAsync" => "invalid-unit",
                _ => null,
            };
        if (types.TryGetValue((KernelAssembly, LifecycleScope), out var scope)
            && (SameType(target.DeclaringType, scope) || Derives(target.DeclaringType, scope, types)))
            return name switch
            {
                "CompleteAsync" when cancellation && target.ReturnType.FullName == LifecycleTask => "scope.complete",
                "FailAsync" when cancellation && target.ReturnType.FullName == LifecycleTask => "scope.fail",
                "CompleteAsync" or "FailAsync" => "invalid-scope",
                _ => null,
            };
        if (LifecycleFacadeTerminalMethods.Contains(name, StringComparer.Ordinal)
            && IsIntegrationDatabaseType(target.DeclaringType, types,
                [("Microsoft.EntityFrameworkCore", "Microsoft.EntityFrameworkCore.Infrastructure.DatabaseFacade")]))
            name = name.Replace("Transaction", string.Empty, StringComparison.Ordinal);
        else if (!LifecycleTerminalMethods.Contains(name, StringComparer.Ordinal) || !IsIntegrationDatabaseTransaction(target.DeclaringType, types)) return null;
        if ((name is "CommitAsync" or "RollbackAsync") && cancellation && target.ReturnType.FullName == LifecycleTask
            || (name is "Commit" or "Rollback") && target.Parameters.Count == 0 && target.ReturnType.FullName == "System.Void")
            return "database." + name;
        return "invalid-database";
    }

    private static bool IsIntegrationDatabaseTransaction(TypeReference type,
        Dictionary<(string Assembly, string Type), TypeDefinition> types) =>
        IsIntegrationDatabaseType(type, types,
        [
            ("System.Data.Common", "System.Data.Common.DbTransaction"),
            ("System.Data.Common", "System.Data.IDbTransaction"),
            ("Npgsql", "Npgsql.NpgsqlTransaction"),
            ("Microsoft.EntityFrameworkCore", "Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction"),
            ("Microsoft.EntityFrameworkCore.Relational", "Microsoft.EntityFrameworkCore.Storage.RelationalTransaction"),
        ]);

    private static bool IsIntegrationDatabaseType(TypeReference type,
        Dictionary<(string Assembly, string Type), TypeDefinition> types, (string Assembly, string Type)[] contracts)
    {
        var pending = new Queue<TypeReference>();
        var visited = new HashSet<(string Assembly, string Type)>();
        pending.Enqueue(type);
        while (pending.TryDequeue(out var current))
        {
            if (!visited.Add(Key(current))) continue;
            if (contracts.Contains(Key(current))) return true;
            if (!types.TryGetValue(Key(current), out var definition)) continue;
            if (definition.BaseType is { } parent) pending.Enqueue(parent);
            foreach (var contract in definition.Interfaces) pending.Enqueue(contract.InterfaceType);
        }
        return false;
    }

    private interface IIntegrationLifecycleProbeUnit : IUnitOfWork
    {
        new Task CommitAsync(CancellationToken cancellationToken = default);
    }
    private abstract class IntegrationLifecycleProbeTransaction : DbTransaction
    {
        public override Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
    private interface IIntegrationLifecycleProbeHelper { Task Run(IUnitOfWork unit); }
    private sealed class IntegrationLifecycleProbeHelper : IIntegrationLifecycleProbeHelper
    {
        public Task Run(IUnitOfWork unit) => unit.CommitAsync();
    }
    private static class IntegrationLifecycleProbeCalls
    {
        public static Task Commit(IUnitOfWork unit) => unit.CommitAsync();
        public static Task Rollback(IUnitOfWork unit) => unit.RollbackAsync();
        public static Task<IUnitOfWorkScope> Begin(IUnitOfWork unit) => unit.BeginTransactionAsync();
        public static Task Complete(IUnitOfWorkScope frame) => frame.CompleteAsync();
        public static Task Fail(IUnitOfWorkScope frame) => frame.FailAsync();
        public static Task Concrete(NpgsqlUnitOfWork unit) => unit.CommitAsync();
        public static Task RawCommit(DbTransaction transaction) => transaction.CommitAsync();
        public static void RawRollback(IDbTransaction transaction) => transaction.Rollback();
        public static Task ConcreteRaw(NpgsqlTransaction transaction) => transaction.CommitAsync();
        public static Task InheritedUnit(IIntegrationLifecycleProbeUnit unit) => unit.CommitAsync();
        public static Task InheritedRaw(IntegrationLifecycleProbeTransaction transaction) => transaction.CommitAsync();
        public static Task ViaHelper(IIntegrationLifecycleProbeHelper helper, IUnitOfWork unit) => helper.Run(unit);
        public static async Task Async(IUnitOfWork unit) { await Task.Yield(); await unit.CommitAsync(); }
        public static Func<CancellationToken, Task> Capture(IUnitOfWork unit) => unit.CommitAsync;
        public static Task Announce(IUnitOfWork unit, ITenantContext context) => unit.SetTenantContextAsync(context);
        public static Task ConcreteAnnounce(NpgsqlUnitOfWork unit, ITenantContext context) => unit.SetTenantContextAsync(context);
        public static Task InheritedAnnounce(IIntegrationLifecycleProbeUnit unit, ITenantContext context) => unit.SetTenantContextAsync(context);
        public static async Task AsyncAnnounce(IUnitOfWork unit, ITenantContext context) { await Task.Yield(); await unit.SetTenantContextAsync(context); }
        public static Func<ITenantContext, CancellationToken, Task> CaptureAnnouncement(IUnitOfWork unit) => unit.SetTenantContextAsync;
        public static void EfCommit(IDbContextTransaction transaction) => transaction.Commit();
        public static void EfRollback(IDbContextTransaction transaction) => transaction.Rollback();
        public static Task EfCommitAsync(IDbContextTransaction transaction) => transaction.CommitAsync();
        public static Task EfRollbackAsync(IDbContextTransaction transaction) => transaction.RollbackAsync();
        public static Task EfConcreteCommitAsync(RelationalTransaction transaction) => transaction.CommitAsync();
        public static Task EfCurrentCommitAsync(DbContext context) => context.Database.CurrentTransaction!.CommitAsync();
        public static void EfFacadeCommit(DatabaseFacade database) => database.CommitTransaction();
        public static void EfFacadeRollback(DatabaseFacade database) => database.RollbackTransaction();
        public static Task EfFacadeCommitAsync(DatabaseFacade database) => database.CommitTransactionAsync();
        public static Task EfFacadeRollbackAsync(DatabaseFacade database) => database.RollbackTransactionAsync();
        public static async Task EfAsync(IDbContextTransaction transaction) { await Task.Yield(); await transaction.CommitAsync(); }
        public static Func<CancellationToken, Task> EfCapture(IDbContextTransaction transaction) => transaction.CommitAsync;
    }
    private static class IntegrationLifecycleProbeClean
    {
        public static DbTransaction? Read(IUnitOfWork unit) => unit.Transaction;
        public static bool ReadFrame(IUnitOfWorkScope frame) => frame.IsOwner;
        public static void Refuse(IUnitOfWork unit) => unit.MarkRollbackOnly();
        public static IDbContextTransaction? ReadEfTransaction(DbContext context) => context.Database.CurrentTransaction;
        public static Guid ReadEfIdentity(IDbContextTransaction transaction) => transaction.TransactionId;
    }
}
