using System.Reflection;
using FluentAssertions;
using LearnStack.SharedKernel.Persistence;
using LearnStack.SharedKernel.Messaging;
using LearnStack.Modules.Tenancy.Application.Contracts.IntegrationEvents;
using LearnStack.SharedKernel.Identifiers;
using LearnStack.Modules.Education.Application.Abstractions;
using LearnStack.Modules.Education.Domain;
using LearnStack.Modules.Identity.Application.DataRequests;
using LearnStack.Modules.Identity.Application.Invitations;
using LearnStack.Modules.Identity.Domain;
using LearnStack.Modules.Identity.Infrastructure.Invitations;
using LearnStack.Modules.Tenancy.Application.Contracts.DataRequests;
using LearnStack.Modules.Tenancy.Application.Settings;
using MediatR;
using Xunit;

namespace LearnStack.Tests.Architecture;

/// <summary>
/// The two named cross-aggregate writers and their exact aggregate sets.
/// </summary>
/// <remarks>
/// <see href="../../../docs/decisions/0042-tenant-provisioning-cross-aggregate-transaction.md">ADR-0042</see>
/// permits a single operation to write two aggregate roots on one transaction, by
/// enumeration rather than by principle: a tenant whose default organization failed to
/// commit is a tenant no request can serve, and a second transaction is a window in which
/// exactly that state exists. The value of the rule is that it counts the hole. A hole
/// nobody counts becomes a hole everybody uses.
/// </remarks>
public sealed class AggregateWriteTests
{
    private static readonly Type TenantProvisioningHandler = Assembly.Load("LearnStack.Modules.Tenancy.Application")
        .GetType("LearnStack.Modules.Tenancy.Application.Tenant.ProvisionTenantCommandHandler", throwOnError: true)!;

    /// <summary>
    /// <see href="../../../docs/decisions/0042-tenant-provisioning-cross-aggregate-transaction.md">ADR-0042</see>
    /// and <see href="../../../docs/decisions/0093-verified-invitation-acceptance-and-handoff.md">ADR-0093</see>
    /// enumerate provisioning and invitation acceptance as the two constructor-port exceptions.
    /// </summary>
    [Fact]
    public void Cross_Aggregate_Writes_Are_Confined_To_Named_Exceptions()
    {
        // ADR-0042 sanctions provisioning to write two aggregate roots in one
        // transaction, by enumeration rather than by principle — a tenant whose default
        // organization failed to commit is a tenant no request can serve, and a second
        // transaction is a window in which exactly that state exists. ADR-0093
        // adds only invitation acceptance; the compiled census requires both names.
        //
        // Counted by AGGREGATE TYPE, not by parameter and not by name. The catalogue
        // registered this as a scan for DbSet use in handlers, and under the shipped
        // dependency rules that scan can never fire: Application → Infrastructure is
        // forbidden, so no handler can name a DbSet at all. A rule at Implemented status
        // that cannot fire is worse than one at Registered, because the catalogue then
        // claims coverage it does not have.
        AssertTenancyAdministrationRoots();
        AssertNamedCrossAggregateWriters(ProductionAssemblies()
            .Select(Assembly.Load)
            .SelectMany(assembly => assembly.GetTypes()));
    }

    [Fact]
    public void Every_Write_Port_Is_Countable_Or_Enumerated()
    {
        // The rule above counts IAggregateWriteStore derivations. A port that does not
        // derive is therefore invisible to it — and one already exists:
        // IPlatformHostMappingStore, deliberately, because PlatformHostMapping is a
        // projection with a string key rather than an aggregate root.
        //
        // That exemption is fine; being SILENT about it is not. A second non-deriving port
        // would join the first with nothing to notice it, and the census that keeps
        // named cross-aggregate exceptions would stop describing the system. So the
        // non-deriving ports are enumerated, and adding one is a reviewed diff.
        //
        // Detected by shape, not by name: an interface whose method takes a type from a
        // module's Domain assembly is a port that writes domain objects, whatever it is
        // called. A typed identifier can also reach a key-only DeleteAsync write, so
        // only explicitly enumerated read methods may exclude keys. A rule keyed on
        // "ends in Store" or "takes a mutable root" is satisfied by renaming or deleting
        // by id. ADR-0023 still requires the approved readers' keys to stay typed.
        var domainAssemblies = ProductionAssemblies()
            .Select(Assembly.Load)
            .Where(assembly => assembly.GetName().Name?.EndsWith(".Domain", StringComparison.Ordinal)
                is true)
            .ToHashSet();

        var writePorts = ProductionAssemblies()
            .Select(Assembly.Load)
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.IsInterface)
            .Where(type => TakesDomainObject(type, domainAssemblies))
            .Where(type => !WriteStoreConstructions(type).Any())
            .Select(type => type.Name)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        writePorts.Should().BeEquivalentTo(
            ["IPlatformHostMappingStore"],
            "a port that takes a domain object and does not derive from "
            + "IAggregateWriteStore is invisible to the cross-aggregate census — "
            + "PlatformHostMapping is a projection with a string key and is the one "
            + "sanctioned case, and a second name here needs its own decision");
    }

    [Fact]
    public void Write_Port_Census_Distinguishes_Typed_Read_Keys_From_Wrapped_Domain_Writes()
    {
        var domains = new HashSet<Assembly> { typeof(Course).Assembly };
        TakesDomainObject(typeof(IParentCourseReader), domains).Should().BeFalse();
        TakesDomainObject(typeof(ITranslationCollisionReader), domains).Should().BeFalse();
        TakesDomainObject(typeof(LearnStack.Modules.Education.Application.Abstractions.ISeedStateReader), domains).Should().BeFalse();
        TakesDomainObject(typeof(IPublicEducationReadStore), domains).Should().BeFalse();
        var identityDomains = new HashSet<Assembly> { typeof(LearnStack.Modules.Identity.Domain.Role).Assembly };
        TakesDomainObject(typeof(LearnStack.Modules.Identity.Application.Abstractions.IRoleReadStore), identityDomains)
            .Should().BeFalse("the exact untracked Role lookup is a read, not a second aggregate writer");
        TakesDomainObject(typeof(LearnStack.Modules.Identity.Application.Abstractions.IMembershipAdministrationReader), identityDomains)
            .Should().BeFalse("the exact detached Membership lookup does not mutate its typed key");
        TakesDomainObject(typeof(LearnStack.Modules.Identity.Application.Abstractions.IIdentityAdministrationReadStore), identityDomains)
            .Should().BeFalse("the exact branch seek and Role lookup only read their typed keys");
        TakesDomainObject(typeof(LearnStack.Modules.Identity.Application.Abstractions.IIdentityReceiptReader), identityDomains)
            .Should().BeFalse("the exact historical receipt keys identify roots without mutating them");
        foreach (var method in new[]
        {
            typeof(LearnStack.Modules.Identity.Application.Abstractions.IIdentityAdministrationReadStore).GetMethod("ReadOrganizationMembersAsync")!,
            typeof(LearnStack.Modules.Identity.Application.Abstractions.IIdentityAdministrationReadStore).GetMethod("ReadRoleAsync")!,
            typeof(LearnStack.Modules.Identity.Application.Abstractions.IRoleReadStore).GetMethod("LockAsync")!,
            typeof(LearnStack.Modules.Identity.Application.Abstractions.IRoleReadStore).GetMethod("ReadManyAsync")!,
            typeof(LearnStack.Modules.Identity.Application.Abstractions.IMembershipAdministrationReader).GetMethod("ReadDetailAsync")!,
            typeof(LearnStack.Modules.Identity.Application.Abstractions.IIdentityReceiptReader).GetMethod("ReadMembershipAsync")!,
            typeof(LearnStack.Modules.Identity.Application.Abstractions.IIdentityReceiptReader).GetMethod("ReadRoleAsync")!,
        })
        {
            ReadMethods.Remove(method).Should().BeTrue();
            try { TakesDomainObject(method.DeclaringType!, identityDomains).Should().BeTrue("only the exact read/retained-lock method may exempt its key"); }
            finally { ReadMethods.Add(method); }
        }
        TakesDomainObject(typeof(LearnStack.Modules.Identity.Application.Abstractions.ISeedStateReader), identityDomains)
            .Should().BeFalse("the exact seed DTO lookups do not write their typed keys");
        var directory = typeof(LearnStack.Modules.Identity.Application.Abstractions.IMembershipDirectoryReader);
        TakesDomainObject(directory, identityDomains).Should().BeFalse("the exact directory seek reads its typed Membership key");
        var read = directory.GetMethod("ReadAsync")!;
        ReadMethods.Remove(read).Should().BeTrue();
        try { TakesDomainObject(directory, identityDomains).Should().BeTrue("removing this exact read-method entry must expose its typed key"); }
        finally { ReadMethods.Add(read); }
        TakesDomainObject(typeof(IInvitationAcceptanceReadStore), identityDomains).Should().BeFalse();
        foreach (var name in new[] { "ReadOfferAsync", "ReadResultAsync", "LockInvitationAsync", "ReadFinalAsync" })
        {
            var method = typeof(IInvitationAcceptanceReadStore).GetMethod(name)!;
            ReadMethods.Remove(method).Should().BeTrue();
            try { TakesDomainObject(typeof(IInvitationAcceptanceReadStore), identityDomains).Should().BeTrue(); }
            finally { ReadMethods.Add(method); }
        }
        TakesDomainObject(typeof(IWrappedKeyReader), domains).Should().BeTrue("an unenumerated key-only port must not escape; Fix: enumerate genuine read methods explicitly");
        foreach (var writer in new[] { typeof(IDirectWriter), typeof(IBulkWriter), typeof(IArrayWriter), typeof(IByRefWriter), typeof(IMixedWriter), typeof(IInheritedWriter), typeof(IIdOnlyWriteProbe), typeof(IValueReturningKeyWriter) })
        {
            TakesDomainObject(writer, domains).Should().BeTrue($"{writer.Name} must remain visible to the census; Fix: inspect domain objects inside every wrapper");
            WriteStoreConstructions(writer).Should().BeEmpty("these planted writes must fail the production guard rather than count as sanctioned stores");
        }
        var definitionPort = typeof(LearnStack.Modules.Customization.Application.Abstractions.ICustomFieldDefinitionStore);
        var memberPort = typeof(LearnStack.Modules.Identity.Application.Abstractions.IMembershipCustomFieldStore);
        WriteStoreConstructions(definitionPort).Should().ContainSingle().Which.GetGenericArguments()[0]
            .Should().Be<LearnStack.Modules.Customization.Domain.TenantCustomFieldDef>();
        WriteStoreConstructions(memberPort).Should().ContainSingle().Which.GetGenericArguments()[0]
            .Should().Be<Membership>();
        AggregatesWrittenBy(typeof(LearnStack.Modules.Customization.Application.CustomFields.CustomFieldDefinitionCommandHandlers)
            .GetConstructors().Single()).Should().BeEquivalentTo([typeof(LearnStack.Modules.Customization.Domain.TenantCustomFieldDef)]);
        AggregatesWrittenBy(typeof(LearnStack.Modules.Identity.Application.CustomFields.MembershipCustomFieldCommandExecutor)
            .GetConstructors().Single()).Should().BeEquivalentTo([typeof(Membership)]);
        foreach (var handler in new[]
        {
            typeof(LearnStack.Modules.Identity.Application.CustomFields.SetMembershipCustomFieldsCommandHandler),
            typeof(LearnStack.Modules.Identity.Application.CustomFields.SetOwnMembershipCustomFieldsCommandHandler),
        })
            handler.GetConstructors().Single().GetParameters().Select(parameter => parameter.ParameterType)
                .Should().Equal(new[] { typeof(LearnStack.Modules.Identity.Application.CustomFields.MembershipCustomFieldCommandExecutor) },
                    "both command handlers delegate only to the countable single-Membership executor");
        TakesDomainObject(typeof(ICourseWriteStore), domains).Should().BeTrue();
        WriteStoreConstructions(typeof(ICourseWriteStore)).Should().ContainSingle();
        var tenancyDomains = new HashSet<Assembly> { typeof(LearnStack.Modules.Tenancy.Domain.TenantSetting).Assembly };
        var policyRead = typeof(IInvitationPolicyReader).GetMethod(nameof(IInvitationPolicyReader.ReadReceiptAsync))!;
        TakesDomainObject(typeof(IInvitationPolicyReader), tenancyDomains).Should().BeFalse("the exact fixed-policy typed receipt key is read-only metadata");
        ReadMethods.Remove(policyRead).Should().BeTrue();
        try { TakesDomainObject(typeof(IInvitationPolicyReader), tenancyDomains).Should().BeTrue("removing only this read entry exposes its module-local typed key"); }
        finally { ReadMethods.Add(policyRead); }
        TakesDomainObject(typeof(IExtraInvitationPolicyWrite), tenancyDomains).Should().BeTrue("an added key-only write is not covered by the original fixed read member");

        InvitationCustodyShapeIsClosed(typeof(IInvitationEmailStager)).Should().BeTrue();
        TakesDomainObject(typeof(IInvitationEmailStager), identityDomains).Should().BeFalse("ADR-0093 custody takes metadata IDs and returns a delivery value; it does not write a second business root");
        typeof(InvitationEmailStager).GetConstructors().Should().ContainSingle();
        AggregatesWrittenBy(typeof(InvitationEmailStager).GetConstructors().Single()).Should().BeEmpty("the actual stager owns encrypted provider custody and scheduler production, not an aggregate write port");
        foreach (var extra in new[] { typeof(IExtraInvitationCustodyWrite), typeof(IExtraInvitationCustodyKeyWrite), typeof(IUnapprovedInvitationMetadataPort) })
            TakesDomainObject(extra, identityDomains).Should().BeTrue("an inherited extra root/key write or same-shaped unrelated port cannot borrow the exact metadata exception");
        WriteStoreConstructions(typeof(IInvitationEmailJobStore)).Should().ContainSingle()
            .Which.GetGenericArguments()[0].Should().Be<Invitation>();
        AssertDataRequestPorts(identityDomains);
    }

    /// <summary>
    /// The subject data-request ports (ADR-0106, ADR-0107): each write port derives the typed write store of the one
    /// root it writes, the reader and phase reader take typed keys only through their enumerated read methods, the
    /// scheduler takes plain values, and each executor reaches exactly one root.
    /// </summary>
    private static void AssertDataRequestPorts(HashSet<Assembly> identityDomains)
    {
        WriteStoreConstructions(typeof(IDataRequestStore)).Should().ContainSingle()
            .Which.GetGenericArguments()[0].Should().Be<DataSubjectRequest>();
        WriteStoreConstructions(typeof(IDataExportTicketStore)).Should().ContainSingle()
            .Which.GetGenericArguments()[0].Should().Be<DataExportTicket>();
        TakesDomainObject(typeof(IDataRequestFulfillmentScheduler), identityDomains)
            .Should().BeFalse("the scheduler takes the request's identifier and SharedKernel vocabulary, never a root");
        foreach (var port in new[] { typeof(IDataRequestReader), typeof(IDataRequestJobPhaseReader) })
        {
            TakesDomainObject(port, identityDomains).Should().BeFalse($"{port.Name} reads its typed keys only through enumerated read methods");
            foreach (var method in port.GetMethods().Where(method => ReadMethods.Contains(method)).ToList())
            {
                ReadMethods.Remove(method).Should().BeTrue();
                try { TakesDomainObject(port, identityDomains).Should().BeTrue($"removing only {method.Name} must expose its typed key"); }
                finally { ReadMethods.Add(method); }
            }
        }

        AggregatesWrittenBy(typeof(DataRequestService).GetConstructors().Single())
            .Should().BeEquivalentTo([typeof(DataSubjectRequest)], "the request executor writes the request root only");
        AggregatesWrittenBy(typeof(DataExportDownloadService).GetConstructors().Single())
            .Should().BeEquivalentTo([typeof(DataExportTicket)], "the download executor writes the ticket root only");
        AggregatesWrittenBy(typeof(DataRequestFailureReconciler).GetConstructors().Single())
            .Should().BeEquivalentTo([typeof(DataSubjectRequest)]);
        // ADR-0107 § 5: the erasure job is a one-root message handler; the Membership, Invitation and export-request writes
        // are the Identity participant's, through the erasure service, which is no message handler. Its roots are counted
        // here so the hole stays visible: it writes exactly these three and no other.
        AggregatesWrittenBy(typeof(DataErasureJobHandlers).GetConstructors().Single())
            .Should().BeEquivalentTo([typeof(DataSubjectRequest)], "the erasure job writes the request root only");
        // ADR-0107 § 7: a closure's per-group fan-out is an operator act in the operator-act namespace, not a data-request
        // handler: it writes the request root only, the fan-out it creates and the erasure it cancels and replaces.
        var fanOut = typeof(DataRequestService).Assembly.GetType(
            "LearnStack.Modules.Identity.Application.OperatorActs.FanOutClosureCommandHandler", throwOnError: true)!;
        IsMessageHandler(fanOut).Should().BeTrue();
        AggregatesWrittenBy(fanOut.GetConstructors().Single())
            .Should().BeEquivalentTo([typeof(DataSubjectRequest)], "a closure's fan-out writes the request root only");
        IsMessageHandler(typeof(DataErasureService)).Should().BeFalse("the erasure service is reached only through the participant");
        AggregatesWrittenBy(typeof(DataErasureService).GetConstructors().Single())
            .Should().BeEquivalentTo([typeof(DataSubjectRequest), typeof(Membership), typeof(Invitation)],
                "the erasure cancels an export request, erases Memberships and revokes invitations, and nothing else");
        var handlers = typeof(DataRequestService).Assembly.GetTypes()
            .Where(type => type.Namespace == typeof(DataRequestService).Namespace && IsMessageHandler(type)
                && type != typeof(DataExportJobHandlers) && type != typeof(DataErasureJobHandlers))
            .ToList();
        static List<Type> ParameterTypes(Type handler) =>
            handler.GetConstructors().Single().GetParameters().Select(parameter => parameter.ParameterType).ToList();
        var live = handlers.Where(handler => ParameterTypes(handler).Contains(typeof(LiveDataRequestAdmission))).ToList();
        var retained = handlers.Where(handler => ParameterTypes(handler).Contains(typeof(RetainedDataRequestAdmission))).ToList();
        live.Should().HaveCount(18, "the eighteen live-session data-request operations each have one thin handler");
        retained.Should().HaveCount(12, "the twelve retained-entry data-request operations each have one thin handler");
        handlers.Should().BeEquivalentTo(live.Concat(retained),
            "every data-request handler is admitted by exactly one of the two admissions");
        foreach (var handler in live)
        {
            var parameters = ParameterTypes(handler);
            parameters.Should().HaveCount(2).And.Contain(typeof(LiveDataRequestAdmission), handler.Name);
            parameters.Should().ContainSingle(type => type == typeof(DataRequestService) || type == typeof(DataExportDownloadService),
                $"{handler.Name} delegates only to one countable single-root executor");
        }

        foreach (var handler in retained)
        {
            var parameters = ParameterTypes(handler);
            parameters.Should().ContainSingle(type => type == typeof(RetainedDataRequestAdmission), handler.Name);
            if (handler == typeof(ReadRetainedDataRequestScopeLabelQueryHandler))
            {
                parameters.Should().Equal(typeof(RetainedDataRequestAdmission), typeof(IRetainedOrganizationLabelReader));
                continue;
            }
            parameters.Count(type => type == typeof(DataRequestService) || type == typeof(DataExportDownloadService))
                .Should().BeLessThanOrEqualTo(1, $"{handler.Name} delegates to at most one countable single-root executor");
            parameters.Should().OnlyContain(type => type == typeof(RetainedDataRequestAdmission)
                || type == typeof(DataRequestService) || type == typeof(DataExportDownloadService),
                $"{handler.Name} takes no write port of its own");
        }
    }

    /// <summary>Exercise the same handler predicate and constructor scan as production.</summary>
    [Fact]
    public void Cross_Aggregate_Census_Catches_Fused_Separate_Notification_And_Internal_Constructors()
    {
        var forbidden = new[] { typeof(FusedHandler), typeof(TwoPortHandler), typeof(NotificationHandler), typeof(VoidHandler) };
        CrossAggregateWriters(forbidden.Concat([typeof(SameRootHandler), typeof(NonHandler)]))
            .Should().BeEquivalentTo(forbidden,
                "all message shapes and non-public constructors must count every reachable root; Fix: preserve the shared production census");
    }

    /// <summary>
    /// <see href="../../../docs/decisions/0057-transactional-event-production-and-completion.md">ADR-0057</see>
    /// applies the constructor write-port census to integration handlers, including
    /// inherited contracts and non-public constructors.
    /// </summary>
    [Fact]
    public void Cross_Aggregate_Census_Catches_Integration_Handlers_And_Inherited_Contracts()
    {
        Type[] forbidden = [typeof(FusedIntegrationHandler), typeof(TwoPortIntegrationHandler), typeof(InheritedIntegrationHandler), typeof(ProvisionTenantCommandHandler)];
        CrossAggregateWriters(forbidden.Concat([typeof(SameRootIntegrationHandler), typeof(NonHandler)]))
            .Should().BeEquivalentTo(forbidden,
                "integration handlers count distinct roots through every constructor port; "
                + "Fix: retain fused, separate and inherited contracts in the production census");

        Action sameNameOffender = () => AssertNamedCrossAggregateWriters(
            [TenantProvisioningHandler, typeof(AcceptInvitationCommandHandler), typeof(ProvisionTenantCommandHandler)]);
        sameNameOffender.Should().Throw<Xunit.Sdk.XunitException>(
            "the provisioning exception belongs to one exact type, not every handler with its name; Fix: compare Type identities before applying the exception");
        AssertNamedCrossAggregateWriters([TenantProvisioningHandler, typeof(AcceptInvitationCommandHandler)]);
    }

    private static void AssertTenancyAdministrationRoots()
    {
        var application = TenantProvisioningHandler.Assembly;
        const string administration = "LearnStack.Modules.Tenancy.Application.Administration.";
        (string Handler, Type[] Roots)[] expected =
        [
            (administration + "CreateManagedOrganizationCommandHandler", [typeof(LearnStack.Modules.Tenancy.Domain.Organization)]),
            (administration + "RenameOrganizationCommandHandler", [typeof(LearnStack.Modules.Tenancy.Domain.Organization)]),
            (administration + "ArchiveOrganizationCommandHandler", [typeof(LearnStack.Modules.Tenancy.Domain.Organization)]),
            (administration + "SelectDefaultOrganizationCommandHandler", [typeof(LearnStack.Modules.Tenancy.Domain.Tenant)]),
            (administration + "AddManagedTenantLocaleCommandHandler", [typeof(LearnStack.Modules.Tenancy.Domain.Tenant)]),
            (administration + "SetManagedDefaultTenantLocaleCommandHandler", [typeof(LearnStack.Modules.Tenancy.Domain.Tenant)]),
            (administration + "SetTenantLocaleEnabledCommandHandler", [typeof(LearnStack.Modules.Tenancy.Domain.Tenant)]),
            (administration + "RemoveTenantLocaleCommandHandler", [typeof(LearnStack.Modules.Tenancy.Domain.Tenant)]),
            ("LearnStack.Modules.Tenancy.Application.Branding.SetManagedTenantBrandingCommandHandler", [typeof(LearnStack.Modules.Tenancy.Domain.TenantSetting)]),
            (administration + "ListOrganizationsQueryHandler", []),
            (administration + "GetOrganizationDetailQueryHandler", []),
            ("LearnStack.Modules.Tenancy.Application.Authorization.TenancyAdministrationAuthorization", []),
        ];
        foreach (var (name, roots) in expected)
        {
            var type = application.GetType(name, throwOnError: true)!;
            type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Should().NotBeEmpty();
            foreach (var constructor in type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                AggregatesWrittenBy(constructor).Should().BeEquivalentTo(roots,
                    "default selection writes Tenant only, archive writes Organization only, and reads/gates cannot hide another write port: " + name);
        }
    }

    private static void AssertNamedCrossAggregateWriters(IEnumerable<Type> types)
    {
        CrossAggregateWriters(types).Should().BeEquivalentTo(
            [TenantProvisioningHandler, typeof(AcceptInvitationCommandHandler)],
            "ADR-0042 and ADR-0093 enumerate exactly these two actual handlers; extra names cannot borrow either exception");
        AggregatesWrittenBy(typeof(AcceptInvitationCommandHandler).GetConstructors().Single())
            .Should().BeEquivalentTo([typeof(Invitation), typeof(Membership)],
                "acceptance must expose both actual write roots through countable constructor ports");
    }

    private static IEnumerable<Type> CrossAggregateWriters(IEnumerable<Type> types) => types
        .Where(type => type is { IsAbstract: false, IsInterface: false })
        .Where(IsMessageHandler)
        .Where(type => type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Any(constructor => AggregatesWrittenBy(constructor).Count > 1));

    private static bool TakesDomainObject(Type type, HashSet<Assembly> domains) =>
        type.GetInterfaces().Append(type).SelectMany(contract => contract.GetMethods())
            .Where(method => !IsInvitationCustodyMethod(method))
            .Any(method => method.GetParameters().Any(parameter =>
                Unwrap(parameter.ParameterType).Any(inner => !inner.HasElementType && domains.Contains(inner.Assembly)
                    && (!IsTypedId(inner) || !ReadMethods.Contains(method)))));

    private static bool IsInvitationCustodyMethod(MethodInfo method) => method.DeclaringType == typeof(IInvitationEmailStager)
        && InvitationCustodyShapeIsClosed(method.DeclaringType) && method.Name == nameof(IInvitationEmailStager.StageAsync);

    private static bool InvitationCustodyShapeIsClosed(Type port)
    {
        if (port != typeof(IInvitationEmailStager) || !port.IsInterface || port.GetInterfaces().Length != 0) return false;
        var methods = port.GetMethods();
        if (methods.Length != 1 || methods[0].Name != nameof(IInvitationEmailStager.StageAsync)
            || methods[0].ReturnType != typeof(Task<InvitationDelivery>)
            || !methods[0].GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(new[]
            {
                typeof(InvitationId), typeof(InvitationGenerationId), typeof(string), typeof(string), typeof(string),
                typeof(string), typeof(int), typeof(CancellationToken),
            })) return false;
        (string Name, Type Type)[] values =
        [
            ("GenerationId", typeof(InvitationGenerationId)), ("JobId", typeof(LearnStack.SharedKernel.Jobs.BackgroundJobId)),
            ("VerifierDigest", typeof(string)), ("EntryOrigin", typeof(string)), ("EntryLocale", typeof(string)), ("LifetimeDays", typeof(int)),
        ];
        var properties = typeof(InvitationDelivery).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        return properties.Length == values.Length && values.All(value => properties.Count(property => property.Name == value.Name && property.PropertyType == value.Type) == 1);
    }

    private static bool IsTypedId(Type type) => type.GetInterfaces().Any(contract =>
        contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IStronglyTypedId<>));

    // Method-level enumeration: adding DeleteAsync to an approved reader must still
    // enter the census. A value-returning key-only writer is not a read exemption.
    private static readonly HashSet<MethodInfo> ReadMethods =
    [
        typeof(IParentCourseReader).GetMethod(nameof(IParentCourseReader.ReadAsync))!,
        typeof(IPublicEducationReadStore).GetMethod(nameof(IPublicEducationReadStore.ReadOutlineAsync))!,
        typeof(IPublicEducationReadStore).GetMethod(nameof(IPublicEducationReadStore.ReadCourseAlternatesAsync))!,
        typeof(IPublicEducationReadStore).GetMethod(nameof(IPublicEducationReadStore.ReadLessonAlternatesAsync))!,
        typeof(LearnStack.Modules.Education.Application.Abstractions.ISeedStateReader).GetMethod("ReadCourseAsync")!,
        typeof(LearnStack.Modules.Education.Application.Abstractions.ISeedStateReader).GetMethod("ReadLessonAsync")!,
        typeof(LearnStack.Modules.Tenancy.Application.Abstractions.ISeedStateReader).GetMethod("ReadSettingAsync")!,
        typeof(LearnStack.Modules.Customization.Application.Abstractions.ISeedStateReader).GetMethod("ReadContentTypeAsync")!,
        typeof(LearnStack.Modules.Customization.Application.Abstractions.ISeedStateReader).GetMethod("ReadTaxonomyAsync")!,
        typeof(LearnStack.Modules.Identity.Application.Abstractions.IIdentityAdministrationReadStore).GetMethod("ReadOrganizationMembersAsync")!,
        typeof(LearnStack.Modules.Identity.Application.Abstractions.IIdentityAdministrationReadStore).GetMethod("ReadRoleAsync")!,
        typeof(LearnStack.Modules.Identity.Application.Abstractions.IRoleReadStore).GetMethod("ReadAsync")!,
        typeof(LearnStack.Modules.Identity.Application.Abstractions.IRoleReadStore).GetMethod("LockAsync")!,
        typeof(LearnStack.Modules.Identity.Application.Abstractions.IRoleReadStore).GetMethod("ReadManyAsync")!,
        typeof(LearnStack.Modules.Identity.Application.Abstractions.IMembershipAdministrationReader).GetMethod("ReadDetailAsync")!,
        typeof(LearnStack.Modules.Identity.Application.Abstractions.IIdentityReceiptReader).GetMethod("ReadMembershipAsync")!,
        typeof(LearnStack.Modules.Identity.Application.Abstractions.IIdentityReceiptReader).GetMethod("ReadRoleAsync")!,
        typeof(LearnStack.Modules.Identity.Application.Abstractions.IMembershipDirectoryReader).GetMethod("ReadAsync")!,
        typeof(LearnStack.Modules.Identity.Application.Abstractions.ISeedStateReader).GetMethod("ReadRoleAsync")!,
        typeof(LearnStack.Modules.Identity.Application.Abstractions.ISeedStateReader).GetMethod("ReadMembershipAsync")!,
        typeof(IInvitationPolicyReader).GetMethod(nameof(IInvitationPolicyReader.ReadReceiptAsync))!,
        typeof(IInvitationAcceptanceReadStore).GetMethod(nameof(IInvitationAcceptanceReadStore.ReadOfferAsync))!,
        typeof(IInvitationAcceptanceReadStore).GetMethod(nameof(IInvitationAcceptanceReadStore.ReadResultAsync))!,
        typeof(IInvitationAcceptanceReadStore).GetMethod(nameof(IInvitationAcceptanceReadStore.LockInvitationAsync))!,
        typeof(IInvitationAcceptanceReadStore).GetMethod(nameof(IInvitationAcceptanceReadStore.ReadFinalAsync))!,
        typeof(IDataRequestReader).GetMethod(nameof(IDataRequestReader.FindAsync))!,
        typeof(IDataRequestReader).GetMethod(nameof(IDataRequestReader.ReadArtifactsAsync))!,
        typeof(IDataRequestReader).GetMethod(nameof(IDataRequestReader.FindArtifactLockedAsync))!,
        typeof(IDataRequestReader).GetMethod(nameof(IDataRequestReader.FindMembershipSubjectAsync))!,
        typeof(IDataRequestJobPhaseReader).GetMethod(nameof(IDataRequestJobPhaseReader.ReadAsync))!,
        typeof(IDataRequestJobPhaseReader).GetMethod(nameof(IDataRequestJobPhaseReader.ReadManyAsync))!,
    ];

    private interface IIdOnlyWriteProbe { Task DeleteAsync(CourseId id); }
    private interface IValueReturningKeyWriter { Task<bool> DeleteAsync(CourseId id); }
    private interface IExtraInvitationCustodyWrite : IInvitationEmailStager { void Apply(Invitation root); }
    private interface IExtraInvitationCustodyKeyWrite : IInvitationEmailStager { void DeleteAsync(InvitationId id); }
    private interface IUnapprovedInvitationMetadataPort { Task<InvitationDelivery> StageAsync(InvitationId id, InvitationGenerationId generation, string recipient); }
    private interface IExtraInvitationPolicyWrite : IInvitationPolicyReader { Task DeleteAsync(LearnStack.Modules.Tenancy.Domain.TenantSettingId id); }
    private interface IFusedWritePort : IAggregateWriteStore<Course, CourseId>, IAggregateWriteStore<Lesson, LessonId>;
    private sealed record CommandProbe : IRequest;
    private sealed record ValueProbe : IRequest<bool>;
    private sealed record NotificationProbe : INotification;
    private sealed class FusedHandler : IRequestHandler<ValueProbe, bool>
    {
        internal FusedHandler(IFusedWritePort store) { }
        public Task<bool> Handle(ValueProbe request, CancellationToken cancellationToken) => Task.FromResult(false);
    }
    private sealed class TwoPortHandler : IRequestHandler<ValueProbe, bool>
    {
        public TwoPortHandler(ICourseWriteStore courses, ILessonWriteStore lessons) { }
        public Task<bool> Handle(ValueProbe request, CancellationToken cancellationToken) => Task.FromResult(false);
    }
    private sealed class NotificationHandler : INotificationHandler<NotificationProbe>
    {
        public NotificationHandler(ICourseWriteStore courses, ILessonWriteStore lessons) { }
        public Task Handle(NotificationProbe notification, CancellationToken cancellationToken) => Task.CompletedTask;
    }
    private sealed class VoidHandler : IRequestHandler<CommandProbe>
    {
        public VoidHandler(ICourseWriteStore courses, ILessonWriteStore lessons) { }
        public Task Handle(CommandProbe request, CancellationToken cancellationToken) => Task.CompletedTask;
    }
    private sealed class SameRootHandler : IRequestHandler<ValueProbe, bool>
    {
        public SameRootHandler(ICourseWriteStore first, ICourseWriteStore second) { }
        public Task<bool> Handle(ValueProbe request, CancellationToken cancellationToken) => Task.FromResult(false);
    }
    private sealed class NonHandler { public NonHandler(IFusedWritePort store) { } }

    private sealed class FusedIntegrationHandler : IIntegrationEventHandler<TenantCreatedIntegrationEventV1>
    {
        internal FusedIntegrationHandler(IFusedWritePort store) { }
        public Task HandleAsync(TenantCreatedIntegrationEventV1 @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
    private sealed class TwoPortIntegrationHandler : IIntegrationEventHandler<TenantCreatedIntegrationEventV1>
    {
        public TwoPortIntegrationHandler(ICourseWriteStore courses, ILessonWriteStore lessons) { }
        public Task HandleAsync(TenantCreatedIntegrationEventV1 @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
    private sealed class ProvisionTenantCommandHandler : IIntegrationEventHandler<TenantCreatedIntegrationEventV1>
    {
        public ProvisionTenantCommandHandler(ICourseWriteStore courses, ILessonWriteStore lessons) { }
        public Task HandleAsync(TenantCreatedIntegrationEventV1 @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
    private interface IInheritedIntegrationContract : IIntegrationEventHandler<TenantCreatedIntegrationEventV1>;
    private sealed class InheritedIntegrationHandler : IInheritedIntegrationContract
    {
        private InheritedIntegrationHandler(ICourseWriteStore courses, ILessonWriteStore lessons) { }
        public Task HandleAsync(TenantCreatedIntegrationEventV1 @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
    private sealed class SameRootIntegrationHandler : IIntegrationEventHandler<TenantCreatedIntegrationEventV1>
    {
        public SameRootIntegrationHandler(ICourseWriteStore first, ICourseWriteStore second) { }
        public Task HandleAsync(TenantCreatedIntegrationEventV1 @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private interface IWrappedKeyReader { void Read(IEnumerable<CourseId[]> ids); }
    private interface IDirectWriter { void Apply(Course root); }
    private interface IBulkWriter { void Apply(IEnumerable<Course[]> roots); }
    private interface IArrayWriter { void Apply(Course[] roots); }
    private interface IByRefWriter { void Apply(in Course root); }
    private interface IMixedWriter { void Apply(CourseId id, Course root); }
    private interface IInheritedWriter : IDirectWriter { }

    /// <summary>
    /// The distinct aggregate roots a constructor's write ports reach.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Distinct <b>closed constructions</b> of <see cref="IAggregateWriteStore{TRoot,TId}"/>
    /// rather than a count of parameters, and the difference is an escape the first
    /// version of this rule had. Measured: an interface deriving from the generic twice —
    /// <c>IFused : IAggregateWriteStore&lt;Tenant, TenantId&gt;,
    /// IAggregateWriteStore&lt;Organization, OrganizationId&gt;</c> — is ONE constructor
    /// parameter, so a handler taking it wrote both roots and the rule stayed green.
    /// Counting what the ports reach makes the fused shape indistinguishable from the two
    /// it fuses, which is the point: the rule exists to see the write, not the wiring.
    /// </para>
    /// <para>
    /// Two parameters over the SAME root are not a cross-aggregate write and do not
    /// count twice — a handler holding one port for reading and one for writing is
    /// still writing one aggregate.
    /// </para>
    /// </remarks>
    private static HashSet<Type> AggregatesWrittenBy(ConstructorInfo constructor) =>
        [.. constructor.GetParameters()
            .SelectMany(parameter => WriteStoreConstructions(parameter.ParameterType))
            .Select(store => store.GetGenericArguments()[0])];

    private static IEnumerable<Type> WriteStoreConstructions(Type parameterType) =>
        parameterType.GetInterfaces()
            .Append(parameterType)
            .Where(candidate => candidate.IsGenericType
                && candidate.GetGenericTypeDefinition() == typeof(IAggregateWriteStore<,>));

    /// <summary>
    /// Whether the type handles a MediatR message or an integration event.
    /// </summary>
    /// <remarks>
    /// <c>INotificationHandler</c> is in the set deliberately. An intra-module domain
    /// event is one of ADR-0010's four sanctioned mechanisms and its handler runs
    /// <b>inside the ambient transaction</b>, so a notification handler holding two write
    /// ports is the same cross-aggregate write as a command handler holding them — and
    /// the likelier of the two to be written by someone who did not read ADR-0042,
    /// because a domain-event handler does not look like a write boundary. Measured: with
    /// only <c>IRequestHandler&lt;,&gt;</c> in the set, one dropped into a production
    /// assembly passed all 76 architecture cases.
    /// <para>
    /// Integration handlers run in the transport-owned transaction under ADR-0057.
    /// This counts constructor write ports; it does not trace arbitrary nested
    /// <c>ISender.Send</c> dataflow. The real default coordinators hold only
    /// <c>ISender</c>, and Step 5's runtime proofs establish their one-effect behavior.
    /// </para>
    /// </remarks>
    private static bool IsMessageHandler(Type type) =>
        type.GetInterfaces().Any(contract =>
            contract.IsGenericType
            && HandlerContracts.Contains(contract.GetGenericTypeDefinition()));

    private static readonly HashSet<Type> HandlerContracts =
    [
        typeof(IRequestHandler<,>),
        typeof(IRequestHandler<>),
        typeof(INotificationHandler<>),
        typeof(IIntegrationEventHandler<>),
    ];

    /// <summary>Every production assembly, by name, from the project files on disk.</summary>
    /// <remarks>
    /// Enumerated from the filesystem rather than from a literal list, for the reason
    /// <c>RequestSurfaceTests</c> does the same: a list is a thing an author forgets to
    /// grow, and a module added without its entry is a module the rule never scanned.
    /// </remarks>
    private static IEnumerable<string> ProductionAssemblies() => Architecture.ProductionAssemblies.Names();

    /// <summary>A declared type and every type reachable through it.</summary>
    /// <remarks>
    /// Through wrappers, because a bulk write port takes one: <c>IEnumerable&lt;Course&gt;</c>
    /// lives in <c>System.Private.CoreLib</c>, so a check on the parameter's own assembly
    /// sees the wrapper and not the domain type inside it — and the port escapes the
    /// enumeration while satisfying every word of what this rule claims to detect.
    /// Transitive, and through arrays and by-ref, because those nest too:
    /// <c>Course[]</c> and <c>in Course</c> are the same port with different syntax.
    /// </remarks>
    private static IEnumerable<Type> Unwrap(Type declared)
    {
        yield return declared;

        if (declared.HasElementType && declared.GetElementType() is { } element)
        {
            foreach (var inner in Unwrap(element))
            {
                yield return inner;
            }
        }

        if (!declared.IsGenericType || declared.IsGenericTypeDefinition)
        {
            yield break;
        }

        foreach (var argument in declared.GetGenericArguments())
        {
            foreach (var inner in Unwrap(argument))
            {
                yield return inner;
            }
        }
    }
}
