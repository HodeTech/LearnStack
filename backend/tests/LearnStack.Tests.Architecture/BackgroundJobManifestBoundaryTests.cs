using FluentAssertions;
using LearnStack.Infrastructure.Jobs;
using LearnStack.SharedKernel.Jobs;
using LearnStack.Modules.Identity.Infrastructure.DataRequests;
using LearnStack.Modules.Identity.Infrastructure.Invitations;
using LearnStack.Modules.Identity.Application.Contracts.Invitations;
using LearnStack.Modules.Identity.Application.Invitations;
using LearnStack.Modules.Identity.Application.Contracts.DataRequests;
using LearnStack.Modules.Identity.Application.DataRequests;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace LearnStack.Tests.Architecture;

public sealed partial class OutboxDispatchConventionTests
{
    private static readonly (string Controller, string[] Actions)[] JobManifestControllerActions =
    [
        ("LearnStack.Api.PublicReads.PublicSiteController", ["Get", "Head"]),
        ("LearnStack.Api.PublicReads.PublicEducationController", ["Catalog", "HeadCatalog", "Course", "HeadCourse", "Lesson", "HeadLesson"]),
        ("LearnStack.Api.Account.AccountController", ["GetSite"]),
        ("LearnStack.Api.Identity.MembershipsController", ["List", "Get", "ReadErasureTarget", "SetProfile", "ReplaceRoles", "ChangeStatus"]),
        ("LearnStack.Api.Identity.NativeSessionAdmissionController", ["Admit"]),
        ("LearnStack.Api.Identity.OrganizationMembershipsController", ["List"]),
        ("LearnStack.Api.Identity.OwnMembershipController", ["GetProfile", "SetProfile", "Contexts", "Capabilities"]),
        ("LearnStack.Api.Identity.PermissionsController", ["List"]),
        ("LearnStack.Api.Identity.RolesController", ["List", "Get", "ChangeGrants", "AdoptManifest"]),
        ("LearnStack.Api.Tenancy.DefaultOrganizationController", ["Select"]),
        ("LearnStack.Api.Tenancy.OrganizationsController", ["List", "Get", "Create", "Rename", "Archive"]),
        ("LearnStack.Api.Identity.InvitationsController", ["List", "Get", "Create", "Revoke", "Reissue"]),
        ("LearnStack.Api.Identity.InvitationEntryController", ["Inspect", "Accept", "Result"]),
        ("LearnStack.Api.Identity.InvitableRolesController", ["List"]),
        ("LearnStack.Api.Tenancy.InvitationPolicyController", ["Get", "Set"]),
        ("LearnStack.Api.Customization.CustomFieldDefinitionsController", ["List", "Get", "Revisions", "Register", "Revise", "Publish", "Retire", "Discard"]),
        ("LearnStack.Api.Identity.MembershipCustomFieldsController", ["Get", "GetOwn", "Set", "SetOwn"]),
        ("LearnStack.Api.Tenancy.ConsentSubjectController", ["Scopes", "History", "Withdraw"]),
        ("LearnStack.Api.Tenancy.OwnFieldConsentController", ["Current", "Grant"]),
        ("LearnStack.Api.Identity.OwnDataRequestsController", ["Create", "CreateErasure", "CreateClosure", "List", "Get", "Cancel", "Revoke"]),
        ("LearnStack.Api.Identity.OwnDataExportTicketsController", ["MintTicket"]),
        ("LearnStack.Api.Identity.OwnDataExportChunksController", ["ReadChunk", "ReadChunkBatch"]),
        ("LearnStack.Api.Identity.DataRequestsController", ["Create", "CreateErasure", "List", "Get", "Cancel", "Revoke"]),
        ("LearnStack.Api.Identity.DataRequestEntryController", ["Scopes", "ScopeLabel", "Requests", "CreateExport", "CreateErasure", "CreateClosure", "Cancel", "RevokeExport", "MintTicket", "ReadChunk", "ReadChunkBatch"]),
        ("LearnStack.Api.PublicReads.PublicSignInController", ["Get", "Head"]),
        ("LearnStack.Api.Identity.FederationController", ["Get", "Configure", "RotateSecret", "Rename", "StartTest", "RecordTestResult",
            "Activate", "Disable", "Enable", "Delete", "Resume"]),
    ];

    /// <summary>ADR-0047: disk-discovered modules cannot hide declarations outside the live handler scan.</summary>
    [Fact]
    public void BackgroundJob_Definitions_Stay_In_Their_Owning_Module()
    {
        using var census = ProductionCensus.Read();
        EvaluateDetector(census, JobManifestOffenders).Should().BeEmpty();
        EndpointCompositionControls.Plant(census.Modules.Single(module => module.Assembly.Name.Name == "LearnStack.Api"),
            (prefix, because) => AssertEndpointControl(EvaluateDetector(census, JobManifestOffenders), prefix, because));
        EndpointCompositionControls.PlantMetadata(census.Modules.Single(module => module.Assembly.Name.Name == "LearnStack.Api"),
            (owner, because) => EvaluateDetector(census, JobManifestOffenders).Should().Contain(error =>
                error.StartsWith("Invalid infrastructure metadata attachment:", StringComparison.Ordinal)
                && error.Contains(owner, StringComparison.Ordinal), because));
        Action unrelated = () => AssertEndpointControl(["Missing live job manifest subject: unrelated"],
            "Unexpected infrastructure path/handler/signature:", "an unrelated failure cannot satisfy the path control");
        unrelated.Should().Throw<Xunit.Sdk.XunitException>();
        EvaluateDetector(census, JobManifestOffenders).Should().BeEmpty("restoring production composition restores the manifest");
        CheckJobFrameworkMetadata();
        CheckInvitationJobManifest();

        var scaffold = census.Modules.Single(module => module.Assembly.Name.Name == "LearnStack.Modules.Media.Application");
        AssertMutation(census, "an omitted scaffold module", () =>
        {
            var index = census.Modules.IndexOf(scaffold);
            census.Modules.RemoveAt(index);
            return () => census.Modules.Insert(index, scaffold);
        }, JobManifestOffenders);

        var types = census.Types;
        foreach (var registration in new[] { typeof(BackgroundJobDefinitionRegistration), typeof(BackgroundJobRecurrenceRegistration) })
        {
            var constructor = types[(KernelAssembly, registration.FullName!)].Methods.Single(method => method.IsConstructor);
            foreach (var opcode in new[] { OpCodes.Newobj, OpCodes.Ldftn })
                AssertMutation(census, "a hidden scaffold declaration via " + opcode.Name, () =>
                    AddCallProbe(scaffold, "HiddenJobDeclaration", constructor, opcode), JobManifestOffenders);
            AssertMutation(census, "an asynchronous scaffold declaration", () =>
                AddAsyncCallProbe(scaffold, "HiddenAsyncJobDeclaration", constructor), JobManifestOffenders);
        }

        var definition = types[(InfrastructureAssembly, typeof(BackgroundJobDefinitionRegistry).FullName!)];
        var create = definition.Methods.Single(method => method.Name == "Create");
        AssertMutation(census, "a foreign registry construction delegate", () =>
            AddCallProbe(scaffold, "HiddenRegistryFactory", create, OpCodes.Ldftn), JobManifestOffenders);
        var actual = OwnedBodies(census).Where(item => item.Owner.DeclaringType.FullName == definition.FullName
                && item.Owner.Name == "CreateEmpty").SelectMany(item => item.Body.Body.Instructions)
            .Single(instruction => instruction.Operand is MethodReference target && SameType(target.DeclaringType, definition)
                && target.Name == "Create");
        AssertMutation(census, "a missing actual empty-definition factory", () =>
            ReplaceInstruction(actual, OpCodes.Nop, null!), JobManifestOffenders);

        // The real Hangfire capability, not a route-name substring or invented test method.
        var dashboard = typeof(Hangfire.DashboardOptions).Assembly.GetType("Hangfire.DashboardOptions", throwOnError: true)!
            .GetConstructor(Type.EmptyTypes)!;
        AssertMutation(census, "dashboard middleware capability in an otherwise unregistered module", () =>
            AddCallProbe(scaffold, "HiddenDashboard", scaffold.ImportReference(dashboard), OpCodes.Newobj), JobManifestOffenders);
        // Pinned corresponding source exposes this optional-options overload in
        // Hangfire.AspNetCore, deliberately absent from the production package set.
        // Plant its real signature as IL, without adding a dashboard dependency.
        var dashboardType = new TypeReference("Hangfire", "HangfireEndpointRouteBuilderExtensions", scaffold,
            new AssemblyNameReference("Hangfire.AspNetCore", new Version(1, 8, 25, 0)));
        var dashboardMap = new MethodReference("MapHangfireDashboard",
            scaffold.ImportReference(typeof(Microsoft.AspNetCore.Builder.IEndpointConventionBuilder)), dashboardType);
        foreach (var parameter in new[] { typeof(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder), typeof(Hangfire.DashboardOptions), typeof(Hangfire.JobStorage) })
            dashboardMap.Parameters.Add(new ParameterDefinition(scaffold.ImportReference(parameter)));
        AssertMutation(census, "a dashboard mapping with vendor-default options", () =>
            AddCallProbe(scaffold, "HiddenDashboardMapping", dashboardMap, OpCodes.Call), JobManifestOffenders);
        var mapPost = typeof(Microsoft.AspNetCore.Builder.EndpointRouteBuilderExtensions).GetMethod("MapPost",
            [typeof(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder), typeof(string), typeof(Delegate)])!;
        AssertMutation(census, "a conditional or unregistered-module route outside the served Development path", () =>
            AddAsyncCallProbe(scaffold, "HiddenProductionRoute", scaffold.ImportReference(mapPost)), JobManifestOffenders);
        AssertMutation(census, "an undiscovered controller in a scaffold module", () =>
        {
            var controller = AddProbe(scaffold, "UnexpectedRecoveryController");
            return () => scaffold.Types.Remove(controller);
        }, JobManifestOffenders);
        var middleware = typeof(Microsoft.AspNetCore.Builder.UseMiddlewareExtensions).GetMethods()
            .Single(method => method.Name == "UseMiddleware" && method.IsGenericMethodDefinition);
        var useDashboard = new GenericInstanceMethod(scaffold.ImportReference(middleware));
        useDashboard.GenericArguments.Add(new TypeReference("Hangfire.Dashboard", "AspNetCoreDashboardMiddleware", scaffold,
            dashboardType.Scope));
        AssertMutation(census, "dashboard activation hidden in a generic middleware argument", () =>
            AddCallProbe(scaffold, "HiddenGenericDashboard", useDashboard, OpCodes.Call), JobManifestOffenders);
        foreach (var (controllerName, actionNames) in JobManifestControllerActions)
        {
            var controller = types[("LearnStack.Api", controllerName)];
            AssertMutation(census, "an approved controller missing from MVC discovery: " + controllerName, () =>
            {
                var attributes = controller.Attributes;
                controller.IsPublic = false;
                return () => controller.Attributes = attributes;
            }, JobManifestOffenders);
            foreach (var actionName in actionNames)
            {
                var action = controller.Methods.Single(method => method.Name == actionName);
                AssertMutation(census, "a missing approved controller action: " + controllerName + "::" + actionName, () =>
                {
                    var index = controller.Methods.IndexOf(action);
                    controller.Methods.RemoveAt(index);
                    return () => controller.Methods.Insert(index, action);
                }, JobManifestOffenders);
            }
        }
        foreach (var siteController in JobManifestControllerActions
                     .Select(controller => types[("LearnStack.Api", controller.Controller)])
                     .Append(types[("LearnStack.Api", "LearnStack.Api.Common.ApiControllerBase")]))
            AssertMutation(census, "a new declared or inherited public action on an approved controller", () =>
        {
            var action = new MethodDefinition("UnexpectedRecovery", MethodAttributes.Public, siteController.Module.TypeSystem.Void);
            action.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
            siteController.Methods.Add(action);
            return () => siteController.Methods.Remove(action);
        }, JobManifestOffenders);
    }

    private static void AssertEndpointControl(IEnumerable<string> offenders, string control, string because)
    {
        var expected = control switch
        {
            "Unexpected infrastructure path/handler/signature:" => "Only the direct literal /healthz infrastructure mapping is admitted:",
            "Require exactly one infrastructure mapping:" or "Unapproved endpoint mapping:" => "exact endpoint registration capabilities:",
            _ => throw new InvalidOperationException("Unclassified endpoint control: " + control),
        };
        offenders.Should().Contain(error => error.StartsWith(expected, StringComparison.Ordinal), because);
    }

    private static void CheckInvitationJobManifest()
    {
        var registry = InvitationEmailRegistration.CreateRegistry();
        registry.DefinitionKeys.Should().BeEquivalentTo("identity.invitation_email_tenant.v1", "identity.invitation_email_organization.v1",
            "identity.data_export_tenant.v1", "identity.data_export_organization.v1",
            "identity.data_export_purge_tenant.v1", "identity.data_export_purge_organization.v1",
            "identity.data_erasure_tenant.v1", "identity.data_erasure_organization.v1");
        CheckDataExportJobManifest(registry);
        CheckDataErasureJobManifest(registry);
        foreach (var (key, scope, prepare, finalize) in new[]
        {
            ("identity.invitation_email_tenant.v1", BackgroundJobScope.TenantWide, typeof(PrepareTenantInvitationEmailCommand), typeof(FinalizeTenantInvitationEmailCommand)),
            ("identity.invitation_email_organization.v1", BackgroundJobScope.Organization, typeof(PrepareOrganizationInvitationEmailCommand), typeof(FinalizeOrganizationInvitationEmailCommand)),
        })
        {
            registry.TryGet(key, out var definition).Should().BeTrue();
            definition!.OwnerModule.Should().Be("identity");
            definition.ParameterType.Should().Be<InvitationEmailParameters>();
            definition.Scope.Should().Be(scope);
            definition.Readiness.Should().Be(BackgroundJobDefinitionReadiness.Active);
            definition.Profile.Should().Be(BackgroundJobExecutionProfile.External);
            definition.Queue.Should().Be("external");
            definition.CapacityGroup.Should().Be("identity.invitation_email");
            definition.RootRequestTypes.Should().Equal(prepare, finalize);
            definition.NestedRequestTypes.Should().BeEmpty();
            definition.ProfileRegistration.PlanType.Should().Be<InvitationEmailPlan>();
            definition.ProfileRegistration.OutcomeType.Should().Be<InvitationEmailOutcome>();
            definition.ProfileRegistration.ExternalPortType.Should().Be<IInvitationEmailOperation>();
        }
        var source = File.ReadAllText(Path.Combine(SourceScan.SourceRoot,
            "Modules/Identity/LearnStack.Modules.Identity.Infrastructure/Invitations/InvitationEmailRegistration.cs"));
        InvitationManifestSourceIsBound(source).Should().BeTrue();
        foreach (var (before, after) in new[]
        {
            ("identity.invitation_email_tenant.v1", "identity.additional.v1"),
            ("BackgroundJobScope.TenantWide", "BackgroundJobScope.Organization"),
            ("BackgroundJobDefinitionReadiness.Active", "BackgroundJobDefinitionReadiness.Pending"),
            ("capacityGroup: \"identity.invitation_email\"", "capacityGroup: \"another.group\""),
            ("typeof(InvitationEmailPlan)", "typeof(object)"),
        })
        {
            var dirty = source.Replace(before, after, StringComparison.Ordinal);
            dirty.Should().NotBe(source);
            InvitationManifestSourceIsBound(dirty).Should().BeFalse("the two admitted declarations cannot broaden their actual key/scope/profile/contracts");
        }
    }

    /// <summary>
    /// ADR-0107 § 2: the export workflow adds exactly four transactional, identifier-only, version-1 definitions, one
    /// per purpose and scope group, with no capacity group and no nested request; their declaration source is bound
    /// so a widened scope, profile, queue or root cannot pass silently.
    /// </summary>
    private static void CheckDataExportJobManifest(BackgroundJobDefinitionRegistry registry)
    {
        foreach (var (key, scope, parameters, root) in new[]
        {
            ("identity.data_export_tenant.v1", BackgroundJobScope.TenantWide, typeof(DataExportJobParameters), typeof(RunTenantDataExportCommand)),
            ("identity.data_export_organization.v1", BackgroundJobScope.Organization, typeof(DataExportJobParameters), typeof(RunOrganizationDataExportCommand)),
            ("identity.data_export_purge_tenant.v1", BackgroundJobScope.TenantWide, typeof(DataExportPurgeParameters), typeof(PurgeTenantDataExportCommand)),
            ("identity.data_export_purge_organization.v1", BackgroundJobScope.Organization, typeof(DataExportPurgeParameters), typeof(PurgeOrganizationDataExportCommand)),
        })
        {
            registry.TryGet(key, out var definition).Should().BeTrue();
            definition!.OwnerModule.Should().Be("identity");
            definition.ParameterType.Should().Be(parameters);
            definition.Scope.Should().Be(scope);
            definition.Readiness.Should().Be(BackgroundJobDefinitionReadiness.Active);
            definition.Profile.Should().Be(BackgroundJobExecutionProfile.Transactional);
            definition.Queue.Should().Be("transactional");
            definition.CapacityGroup.Should().BeNull();
            definition.RootRequestTypes.Should().Equal(root);
            definition.NestedRequestTypes.Should().BeEmpty();
        }

        var source = File.ReadAllText(Path.Combine(SourceScan.SourceRoot,
            "Modules/Identity/LearnStack.Modules.Identity.Infrastructure/DataRequests/DataExportJobRegistration.cs"));
        DataExportManifestSourceIsBound(source).Should().BeTrue();
        foreach (var (before, after) in new[]
        {
            ("BackgroundJobScope.Organization, typeof(DataExportPurgeParameters)", "BackgroundJobScope.TenantWide, typeof(DataExportPurgeParameters)"),
            ("BackgroundJobDefinitionReadiness.Active", "BackgroundJobDefinitionReadiness.Pending"),
            ("\"transactional\"", "\"external\""),
            ("BackgroundJobProfileRegistration.Transactional(root)", "BackgroundJobProfileRegistration.Transactional(typeof(object))"),
        })
        {
            var dirty = source.Replace(before, after, StringComparison.Ordinal);
            dirty.Should().NotBe(source);
            DataExportManifestSourceIsBound(dirty).Should().BeFalse("the four export declarations cannot broaden their scope, readiness, queue or root");
        }
    }

    /// <summary>
    /// ADR-0107 § 2, § 5: the erasure adds exactly two transactional, identifier-only, version-1 definitions, one per scope
    /// group, with no capacity group and no nested request; their declaration source is bound like the export's.
    /// </summary>
    private static void CheckDataErasureJobManifest(BackgroundJobDefinitionRegistry registry)
    {
        foreach (var (key, scope, root) in new[]
        {
            ("identity.data_erasure_tenant.v1", BackgroundJobScope.TenantWide, typeof(RunTenantDataErasureCommand)),
            ("identity.data_erasure_organization.v1", BackgroundJobScope.Organization, typeof(RunOrganizationDataErasureCommand)),
        })
        {
            registry.TryGet(key, out var definition).Should().BeTrue();
            definition!.OwnerModule.Should().Be("identity");
            definition.ParameterType.Should().Be<DataErasureJobParameters>();
            definition.Scope.Should().Be(scope);
            definition.Readiness.Should().Be(BackgroundJobDefinitionReadiness.Active);
            definition.Profile.Should().Be(BackgroundJobExecutionProfile.Transactional);
            definition.Queue.Should().Be("transactional");
            definition.CapacityGroup.Should().BeNull();
            definition.RootRequestTypes.Should().Equal(root);
            definition.NestedRequestTypes.Should().BeEmpty();
        }

        var source = File.ReadAllText(Path.Combine(SourceScan.SourceRoot,
            "Modules/Identity/LearnStack.Modules.Identity.Infrastructure/DataRequests/DataErasureJobRegistration.cs"));
        DataErasureManifestSourceIsBound(source).Should().BeTrue();
        foreach (var (before, after) in new[]
        {
            ("BackgroundJobScope.Organization, typeof(RunOrganizationDataErasureCommand)", "BackgroundJobScope.TenantWide, typeof(RunOrganizationDataErasureCommand)"),
            ("BackgroundJobDefinitionReadiness.Active", "BackgroundJobDefinitionReadiness.Pending"),
            ("\"transactional\"", "\"external\""),
            ("BackgroundJobProfileRegistration.Transactional(root)", "BackgroundJobProfileRegistration.Transactional(typeof(object))"),
            ("typeof(DataErasureJobParameters), scope", "typeof(DataExportJobParameters), scope"),
        })
        {
            var dirty = source.Replace(before, after, StringComparison.Ordinal);
            dirty.Should().NotBe(source);
            DataErasureManifestSourceIsBound(dirty).Should().BeFalse("the two erasure declarations cannot broaden their scope, readiness, queue, parameters or root");
        }
    }

    private static bool DataErasureManifestSourceIsBound(string source)
    {
        var syntax = CSharpSyntaxTree.ParseText(source).GetRoot();
        if (syntax.ContainsDiagnostics) return false;
        var definition = syntax.DescendantNodes().OfType<MethodDeclarationSyntax>().SingleOrDefault(method => method.Identifier.ValueText == "Definition");
        var calls = syntax.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(call => call.Expression.ToString() == "Definition").ToArray();
        var expectedCalls = new[]
        {
            "Definition(DataErasureJobKeys.TenantErasure.Value, BackgroundJobScope.TenantWide, typeof(RunTenantDataErasureCommand))",
            "Definition(DataErasureJobKeys.OrganizationErasure.Value, BackgroundJobScope.Organization, typeof(RunOrganizationDataErasureCommand))",
        };
        return definition?.ExpressionBody is { } body && SyntaxFactory.AreEquivalent(body.Expression, SyntaxFactory.ParseExpression(
                "new(key, typeof(DataErasureJobHandlers), typeof(DataErasureJobParameters), scope, BackgroundJobDefinitionReadiness.Active, "
                + "\"transactional\", BackgroundJobProfileRegistration.Transactional(root))"))
            && calls.Length == 2 && calls.Select((call, index) => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression(expectedCalls[index]))).All(equal => equal);
    }

    private static bool DataExportManifestSourceIsBound(string source)
    {
        var syntax = CSharpSyntaxTree.ParseText(source).GetRoot();
        if (syntax.ContainsDiagnostics) return false;
        var definition = syntax.DescendantNodes().OfType<MethodDeclarationSyntax>().SingleOrDefault(method => method.Identifier.ValueText == "Definition");
        var calls = syntax.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(call => call.Expression.ToString() == "Definition").ToArray();
        var expectedCalls = new[]
        {
            "Definition(DataExportJobKeys.TenantExport.Value, BackgroundJobScope.TenantWide, typeof(DataExportJobParameters), typeof(RunTenantDataExportCommand))",
            "Definition(DataExportJobKeys.OrganizationExport.Value, BackgroundJobScope.Organization, typeof(DataExportJobParameters), typeof(RunOrganizationDataExportCommand))",
            "Definition(DataExportJobKeys.TenantPurge.Value, BackgroundJobScope.TenantWide, typeof(DataExportPurgeParameters), typeof(PurgeTenantDataExportCommand))",
            "Definition(DataExportJobKeys.OrganizationPurge.Value, BackgroundJobScope.Organization, typeof(DataExportPurgeParameters), typeof(PurgeOrganizationDataExportCommand))",
        };
        return definition?.ExpressionBody is { } body && SyntaxFactory.AreEquivalent(body.Expression, SyntaxFactory.ParseExpression(
                "new(key, typeof(DataExportJobHandlers), parameters, scope, BackgroundJobDefinitionReadiness.Active, \"transactional\", "
                + "BackgroundJobProfileRegistration.Transactional(root))"))
            && calls.Length == 4 && calls.Select((call, index) => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression(expectedCalls[index]))).All(equal => equal);
    }

    private static bool InvitationManifestSourceIsBound(string source)
    {
        var syntax = CSharpSyntaxTree.ParseText(source).GetRoot();
        if (syntax.ContainsDiagnostics) return false;
        var methods = syntax.DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
        var definition = methods.SingleOrDefault(method => method.Identifier.ValueText == "Definition");
        var create = methods.SingleOrDefault(method => method.Identifier.ValueText == "CreateRegistry");
        var calls = create?.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(call => call.Expression.ToString() == "Definition").ToArray();
        var expectedCalls = new[]
        {
            "Definition(\"identity.invitation_email_tenant.v1\", BackgroundJobScope.TenantWide, typeof(PrepareTenantInvitationEmailCommand), typeof(FinalizeTenantInvitationEmailCommand))",
            "Definition(\"identity.invitation_email_organization.v1\", BackgroundJobScope.Organization, typeof(PrepareOrganizationInvitationEmailCommand), typeof(FinalizeOrganizationInvitationEmailCommand))",
        };
        return definition?.ExpressionBody is { } body && SyntaxFactory.AreEquivalent(body.Expression, SyntaxFactory.ParseExpression(
                "new(key, typeof(InvitationEmailJobHandlers), typeof(InvitationEmailParameters), scope, BackgroundJobDefinitionReadiness.Active, \"external\", "
                + "BackgroundJobProfileRegistration.External(prepare, finalize, typeof(InvitationEmailPlan), typeof(InvitationEmailOutcome), typeof(IInvitationEmailOperation)), capacityGroup: \"identity.invitation_email\")"))
            && calls is { Length: 2 } && calls.Select((call, index) => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression(expectedCalls[index]))).All(equal => equal);
    }

    private static SortedSet<string> JobManifestOffenders(ProductionCensus census)
    {
        var offenders = new SortedSet<string>(StringComparer.Ordinal);
        CheckSet(offenders, "complete job manifest project population",
            census.Modules.Select(module => module.Assembly.Name.Name), ProductionAssemblies.Names());
        var names = census.Modules.Select(module => module.Assembly.Name.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var module in Modules.Names)
            foreach (var leg in new[] { "Domain", "Application.Contracts", "Application", "Infrastructure" })
                if (!names.Contains("LearnStack.Modules." + module + "." + leg))
                    offenders.Add("Missing job manifest module leg: " + module + "." + leg);
        var types = census.Types;
        foreach (var subject in new[]
                 {
                     typeof(BackgroundJobDefinitionRegistry), typeof(BackgroundJobRecurrenceRegistry),
                     typeof(BackgroundJobContractsRegistration), typeof(BackgroundJobRuntimeRegistration),
                     typeof(BackgroundJobDefinitionRegistration), typeof(BackgroundJobRecurrenceRegistration),
                     typeof(BackgroundJobRuntime),
                 })
            if (!types.ContainsKey((subject.Assembly.GetName().Name!, subject.FullName!)))
                offenders.Add("Missing live job manifest subject: " + subject.FullName);
        if (offenders.Count != 0) return offenders;

        var bodies = OwnedBodies(census).ToArray();
        // The platform operator surface (ADR-0101 § 4) is its own closed surface with its own scheme, and it
        // maps minimal endpoints (a group, one verb, one policy, one fixed metadata) rather than controllers.
        // It is excluded by exact type, so any other body that registers an endpoint is still counted here;
        // the operator surface's own population is asserted in PlatformOperatorHttpTests.
        var sites = bodies.Where(item => item.Owner.DeclaringType.FullName != "LearnStack.Api.Platform.PlatformOperatorEndpoints")
            .SelectMany(item => item.Body.Body.Instructions
            .Where(instruction => instruction.Operand is MethodReference)
            .Select(instruction => (item.Owner, Instruction: instruction, Target: (MethodReference)instruction.Operand))).ToArray();
        var invitation = types[("LearnStack.Modules.Identity.Infrastructure", typeof(InvitationEmailRegistration).FullName!)];
        var invitationDefinition = invitation.Methods.Single(method => method.Name == "Definition");
        var dataExport = types[("LearnStack.Modules.Identity.Infrastructure", typeof(DataExportJobRegistration).FullName!)];
        var dataExportDefinition = dataExport.Methods.Single(method => method.Name == "Definition");
        var dataErasure = types[("LearnStack.Modules.Identity.Infrastructure", typeof(DataErasureJobRegistration).FullName!)];
        var dataErasureDefinition = dataErasure.Methods.Single(method => method.Name == "Definition");

        foreach (var registration in new[] { typeof(BackgroundJobDefinitionRegistration), typeof(BackgroundJobRecurrenceRegistration) })
        {
            var target = types[(KernelAssembly, registration.FullName!)];
            var constructions = sites.Where(site => SameType(site.Target.DeclaringType, target) && site.Target.Name == ".ctor").ToArray();
            if (registration == typeof(BackgroundJobDefinitionRegistration))
                CheckSet(offenders, "exact invitation, data-export and data-erasure business-definition constructors",
                    constructions.Select(site => MethodId(site.Owner)),
                    [MethodId(invitationDefinition), MethodId(dataExportDefinition), MethodId(dataErasureDefinition)]);
            foreach (var site in constructions.Where(site => registration != typeof(BackgroundJobDefinitionRegistration)
                         || site.Owner != invitationDefinition && site.Owner != dataExportDefinition && site.Owner != dataErasureDefinition
                         || site.Instruction.OpCode != OpCodes.Newobj))
                offenders.Add("Production business/recurrence declaration: " + MethodId(site.Owner));
        }

        var definitions = types[(InfrastructureAssembly, typeof(BackgroundJobDefinitionRegistry).FullName!)];
        var recurrences = types[(InfrastructureAssembly, typeof(BackgroundJobRecurrenceRegistry).FullName!)];
        var contracts = types[(InfrastructureAssembly, typeof(BackgroundJobContractsRegistration).FullName!)];
        var runtime = types[(InfrastructureAssembly, typeof(BackgroundJobRuntimeRegistration).FullName!)];
        var control = types[(InfrastructureAssembly, "LearnStack.Infrastructure.Jobs.BackgroundJobControl")];
        Factory(definitions, ".ctor", [Method(definitions, "Create")], OpCodes.Newobj);
        Factory(definitions, "Create", [Method(definitions, "CreateEmpty"), Method(invitation, "CreateRegistry")], OpCodes.Call);
        Factory(invitation, "Definition", [Method(invitation, "CreateRegistry"), Method(invitation, "CreateRegistry")], OpCodes.Call);
        Factory(definitions, "CreateEmpty", [Lambda(contracts, "<AddLearnStackBackgroundJobContracts>b__0_0"),
            Method(recurrences, "CreateEmpty")], OpCodes.Call);
        Factory(recurrences, ".ctor", [Method(recurrences, "Create")], OpCodes.Newobj);
        Factory(recurrences, "Create", [Method(recurrences, "CreateEmpty")], OpCodes.Call);
        Factory(recurrences, "CreateEmpty", [Lambda(runtime, "<AddLearnStackBackgroundJobRuntime>b__0_0"),
            Method(control, ".ctor")], OpCodes.Call);

        foreach (var registry in new[] { definitions, recurrences })
            if (!registry.IsSealed || registry.Fields.Any(field => !field.IsStatic && !field.IsInitOnly))
                offenders.Add("Job manifest registries must remain sealed with frozen instance state: " + registry.FullName);
        foreach (var site in sites.Where(site => DashboardMethodCapability(site.Target)))
            offenders.Add("Production Hangfire dashboard capability: " + MethodId(site.Owner));
        foreach (var type in types.Values)
            if (DashboardCapability(type.BaseType) || type.Interfaces.Any(item => DashboardCapability(item.InterfaceType))
                || type.Fields.Any(field => DashboardCapability(field.FieldType)))
                offenders.Add("Production Hangfire dashboard holder: " + TypeId(type));
        CheckSet(offenders, "complete production controller population", types.Values.Where(IsController).Select(TypeId),
            JobManifestControllerActions.Select(controller => "LearnStack.Api:" + controller.Controller));
        CheckSet(offenders, "exact production controller actions", types.Values.Where(IsController)
                .SelectMany(ControllerActions).Select(MethodId),
            JobManifestControllerActions.SelectMany(controller => controller.Actions.Select(name =>
                Method(types[("LearnStack.Api", controller.Controller)], name))));
        foreach (var contract in new[] { typeof(IBackgroundJobDefinitionCatalog), typeof(IBackgroundJobRequestCatalog) })
        {
            var declaration = types[(KernelAssembly, contract.FullName!)];
            CheckSet(offenders, "closed job catalogue implementations " + contract.Name,
                types.Values.Where(type => !type.IsInterface && Derives(type, declaration, types)).Select(TypeId), [TypeId(definitions)]);
        }

        // Scan every production body, not just the Development branch executed
        // by the host proof. Four mappings and their three fixed metadata
        // attachments are the complete registration capability population.
        var api = census.Modules.Single(module => module.Assembly.Name.Name == "LearnStack.Api");
        var main = Method(types[("LearnStack.Api", "Program")], "<Main>$");
        var openApi = Method(types[("LearnStack.Api", "LearnStack.Api.Versioning.ApiVersioningExtensions")], "MapLearnStackOpenApi");
        var endpointBuilder = typeof(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder);
        var attachMetadata = typeof(Microsoft.AspNetCore.Builder.RoutingEndpointConventionBuilderExtensions).GetMethods()
            .Single(method => method.Name == "WithMetadata" && method.IsGenericMethodDefinition);
        var approvedRoutes = new[]
        {
            (main, typeof(Microsoft.AspNetCore.Builder.EndpointRouteBuilderExtensions).GetMethod("MapGet", [endpointBuilder, typeof(string), typeof(Delegate)])!),
            (main, typeof(Microsoft.AspNetCore.Builder.ControllerEndpointRouteBuilderExtensions).GetMethod("MapControllers", [endpointBuilder])!),
            (openApi, typeof(Microsoft.AspNetCore.Builder.OpenApiEndpointRouteBuilderExtensions).GetMethod("MapOpenApi", [endpointBuilder, typeof(string)])!),
            (openApi, typeof(Scalar.AspNetCore.ScalarEndpointRouteBuilderExtensions).GetMethod("MapScalarApiReference",
                [endpointBuilder, typeof(string), typeof(Action<Scalar.AspNetCore.ScalarOptions>)])!),
            (main, attachMetadata.MakeGenericMethod(typeof(Microsoft.AspNetCore.Builder.RouteHandlerBuilder))),
            (openApi, attachMetadata.MakeGenericMethod(typeof(Microsoft.AspNetCore.Builder.IEndpointConventionBuilder))),
            (openApi, attachMetadata.MakeGenericMethod(typeof(Microsoft.AspNetCore.Builder.IEndpointConventionBuilder))),
        };
        CheckSet(offenders, "exact endpoint registration capabilities", sites.Where(site => EndpointCapability(site.Target))
                .Select(site => MethodId(site.Owner) + "|" + MethodId(site.Target) + "|" + site.Instruction.OpCode.Name),
            approvedRoutes.Select(route => route.Item1 + "|" + ExpectedEndpointMethod(route.Item2) + "|call"));
        foreach (var site in sites.Where(site => site.Target.Name == "MapGet" && EndpointCapability(site.Target)))
            if (!EndpointComposition.HasLiteralPath(site.Owner, site.Instruction, "/healthz"))
                offenders.Add("Only the direct literal /healthz infrastructure mapping is admitted: " + MethodId(site.Owner));
        foreach (var site in sites.Where(site => site.Target.Name == "WithMetadata" && EndpointCapability(site.Target)))
            if (!EndpointComposition.IsFixedInfrastructureMetadata(site.Owner, site.Instruction))
                offenders.Add("Invalid infrastructure metadata attachment: " + MethodId(site.Owner));
        return offenders;

        string ExpectedEndpointMethod(System.Reflection.MethodInfo method)
        {
            var imported = api.ImportReference(method);
            if (imported is GenericInstanceMethod { Name: "WithMetadata" } metadata)
            {
                // Reflection import names its method parameter TBuilder; emitted
                // MemberRefs use !!0. Normalize only this exact known generic slot.
                metadata.ElementMethod.GenericParameters[0].Name = "!!0";
            }
            return MethodId(imported);
        }

        IEnumerable<MethodDefinition> ControllerActions(TypeDefinition controller)
        {
            var current = controller;
            var visited = new HashSet<(string Assembly, string Type)>();
            while (visited.Add(Key(current)))
            {
                foreach (var method in current.Methods.Where(method => method.IsPublic && !method.IsStatic && !method.IsConstructor
                             && !method.CustomAttributes.Any(attribute => attribute.AttributeType.FullName == "Microsoft.AspNetCore.Mvc.NonActionAttribute")))
                    yield return method;
                if (current.BaseType is not { } parent || !types.TryGetValue(Key(parent), out var known)) yield break;
                current = known;
            }
        }

        bool IsController(TypeDefinition type)
        {
            if (!(type.IsPublic || type.IsNestedPublic) || type.IsAbstract
                || type.CustomAttributes.Any(attribute => attribute.AttributeType.FullName == "Microsoft.AspNetCore.Mvc.NonControllerAttribute")) return false;
            if (type.Name.EndsWith("Controller", StringComparison.Ordinal)
                || type.CustomAttributes.Any(attribute => attribute.AttributeType.FullName == "Microsoft.AspNetCore.Mvc.ControllerAttribute")) return true;
            var parent = type.BaseType;
            var visited = new HashSet<(string Assembly, string Type)>();
            while (parent is not null && visited.Add(Key(parent)))
            {
                if (parent.FullName is "Microsoft.AspNetCore.Mvc.ControllerBase" or "Microsoft.AspNetCore.Mvc.Controller") return true;
                parent = types.TryGetValue(Key(parent), out var known) ? known.BaseType : null;
            }
            return false;
        }

        string Method(TypeDefinition type, string name)
        {
            var methods = type.Methods.Where(method => method.Name == name).ToArray();
            if (methods.Length == 1) return MethodId(methods[0]);
            offenders.Add("Missing/ambiguous manifest factory: " + type.FullName + "." + name);
            return "missing manifest factory";
        }
        string Lambda(TypeDefinition registration, string name)
        {
            var generated = registration.NestedTypes.Where(type => type.Name == "<>c").ToArray();
            if (generated.Length == 1) return Method(generated[0], name);
            offenders.Add("Missing exact manifest registration factory: " + registration.FullName);
            return "missing registration factory";
        }
        void Factory(TypeDefinition target, string name, string[] expected, OpCode opcode)
        {
            var actualSites = sites.Where(site => SameType(site.Target.DeclaringType, target) && site.Target.Name == name).ToArray();
            CheckSet(offenders, "exact manifest factory " + target.FullName + "." + name,
                actualSites.Select(site => MethodId(site.Owner)), expected);
            if (actualSites.Any(site => site.Instruction.OpCode != opcode))
                offenders.Add("Manifest factory cannot escape through an indirect/delegate path: " + target.FullName + "." + name);
        }
    }

    private static bool DashboardCapability(TypeReference? type) => type is not null
        && (type.FullName.StartsWith("Hangfire.Dashboard", StringComparison.Ordinal)
            || type.FullName is "Hangfire.DashboardOptions" or "Hangfire.DashboardMiddleware"
            || type.FullName.Contains("HangfireApplicationBuilderExtensions", StringComparison.Ordinal)
            || type.FullName == "Hangfire.HangfireEndpointRouteBuilderExtensions"
            || type is GenericInstanceType generic && generic.GenericArguments.Any(DashboardCapability)
            || type is TypeSpecification specification && DashboardCapability(specification.ElementType));

    private static bool DashboardMethodCapability(MethodReference method) => DashboardCapability(method.DeclaringType)
        || DashboardCapability(method.ReturnType) || method.Parameters.Any(parameter => DashboardCapability(parameter.ParameterType))
        || method is GenericInstanceMethod generic && generic.GenericArguments.Any(DashboardCapability);

    private static bool EndpointCapability(MethodReference method) => EndpointComposition.IsCapability(method)
        || method.Name.StartsWith("Map", StringComparison.Ordinal) && DashboardCapability(method.DeclaringType);
}
