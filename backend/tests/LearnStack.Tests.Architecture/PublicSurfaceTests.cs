using System.Reflection;
using FluentAssertions;
using LearnStack.Api.PublicReads;
using LearnStack.Infrastructure.Audit;
using LearnStack.SharedKernel.Audit;
using LearnStack.SharedKernel.Identifiers;
using LearnStack.SharedKernel.Results;
using LearnStack.SharedKernel.Tenancy;
using LearnStack.SharedKernel.Validation;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace LearnStack.Tests.Architecture;

public sealed class PublicSurfaceTests
{
    [Fact]
    public void PublicSurface_Requests_Are_Registered_Off()
    {
        var marked = ProductionAssemblies.All().SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.IsDefined(typeof(PublicSurfaceAttribute), false)).ToArray();
        marked.Should().NotBeEmpty("the public endpoint census must have a real request");
        NonOff(marked, AuditCatalogDiscovery.Catalogue()).Should().BeEmpty(
            "every public request must be explicitly Off, rather than audited or unclassified");
    }

    [Fact]
    public void Off_guard_detects_every_audit_tier_and_unregistered_requests()
    {
        var catalogue = new AuditCatalog([new ProbeSource()]);
        NonOff([typeof(MustProbe), typeof(ShouldProbe), typeof(MayProbe), typeof(UnregisteredProbe), typeof(OffProbe)], catalogue)
            .Should().BeEquivalentTo([nameof(MustProbe), nameof(ShouldProbe), nameof(MayProbe), nameof(UnregisteredProbe)]);
    }

    [Fact]
    public void PublicSurface_Endpoints_Dispatch_Through_The_Pipeline()
    {
        var controllers = ProductionAssemblies.All().SelectMany(assembly => assembly.GetTypes()).Where(IsPublicController).ToArray();
        controllers.Should().BeEquivalentTo([typeof(PublicSiteController), typeof(PublicEducationController), typeof(PublicSignInController)],
            "add each approved public controller to the census; ADR-0099 adds the Identity-owned sign-in read");
        using var module = ModuleDefinition.ReadModule(typeof(PublicSiteController).Assembly.Location);
        foreach (var controller in controllers)
        {
            var actions = controller.GetMethods().Where(method => method.IsDefined(typeof(HttpMethodAttribute), true)).ToArray();
            actions.Should().HaveCount(controller == typeof(PublicEducationController) ? 6 : 2);
            foreach (var route in actions.SelectMany(method => method.GetCustomAttributes<HttpMethodAttribute>()).GroupBy(attribute => attribute.Template ?? ""))
                route.SelectMany(attribute => attribute.HttpMethods).Should().BeEquivalentTo(["GET", "HEAD"]);
            var type = module.GetType(controller.FullName!);
            foreach (var action in actions)
                Dispatches(type, action.Name).Should().BeTrue($"{controller.Name}.{action.Name} must construct a marked query and call ISender.Send");
        }
        MinimalBypasses(module).Should().BeEmpty("the only direct data-free MapGet admitted here is the existing healthz bootstrap");
        EndpointCompositionControls.Plant(module, (prefix, because) => MinimalBypasses(module).Should().Contain(
            prefix == "Unapproved endpoint mapping:" ? "SurfaceProbe.HiddenEndpointComposition" : "Program", because));
        EndpointCompositionControls.PlantMetadata(module, (owner, because) => MinimalBypasses(module).Should().Contain(owner, because));
        MinimalBypasses(module).Should().BeEmpty("restoring production composition restores the clean control");
    }

    [Fact]
    public void Dispatch_guard_detects_handler_helper_and_minimal_api_bypasses()
    {
        using var module = ModuleDefinition.ReadModule(typeof(PublicSurfaceTests).Assembly.Location);
        IsPublicController(typeof(PublicController)).Should().BeTrue("controller tokens must not hide the public prefix");
        IsPublicController(typeof(UppercaseController)).Should().BeTrue("routing is case-insensitive and may put the suffix on the action");
        IsPublicController(typeof(CleanController)).Should().BeFalse();
        Dispatches(Definition<CleanController>(module), "Get").Should().BeTrue();
        Dispatches(Definition<DirectHandlerController>(module), "Get").Should().BeFalse();
        Dispatches(Definition<HelperController>(module), "Get").Should().BeFalse();
        Dispatches(Definition<UnmarkedController>(module), "Get").Should().BeFalse();
        Dispatches(Definition<DiscardedMarkedController>(module), "Get").Should().BeFalse();
        Dispatches(Definition<MixedController>(module), "Get").Should().BeFalse();
        Dispatches(Definition<LambdaSendController>(module), "Get").Should().BeFalse();
        Dispatches(Definition<PrivateSendController>(module), "Get").Should().BeFalse();
        Dispatches(Definition<DecoratedPrivateSendController>(module), "Get").Should().BeFalse();
        Dispatches(Definition<VariableController>(module), "Get").Should().BeFalse("unverifiable request provenance must fail closed");
        MinimalBypasses(module).Should().Contain(typeof(MinimalProbe).FullName!);
        var program = new TypeDefinition("", "Program", Mono.Cecil.TypeAttributes.Class);
        module.Types.Add(program);
        var map = new MethodDefinition("Map", Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static, module.TypeSystem.Void);
        program.Methods.Add(map);
        // These in-memory instruction lists are scanned, never executed.
        var call = Il.Methods(module.GetType(typeof(MinimalProbe).FullName!.Replace('+', '/'))).SelectMany(method => method.Definition.Body.Instructions)
            .Select(instruction => instruction.Operand).OfType<MethodReference>().Single(reference => reference.Name == "MapGet");
        var writer = map.Body.GetILProcessor();
        writer.Emit(Mono.Cecil.Cil.OpCodes.Ldnull);
        writer.Emit(Mono.Cecil.Cil.OpCodes.Ldstr, "/healthz");
        writer.Emit(Mono.Cecil.Cil.OpCodes.Ldnull);
        writer.Emit(Mono.Cecil.Cil.OpCodes.Call, call);
        MinimalBypasses(module).Should().NotContain("Program", "one existing health bootstrap is the clean control");
        writer.Emit(Mono.Cecil.Cil.OpCodes.Call, call);
        MinimalBypasses(module).Should().Contain("Program", "a second mapping cannot borrow the healthz exception");
    }

    [Fact]
    public void PublicSurface_Controllers_Do_Not_Access_Persistence()
    {
        var modules = ProductionAssemblies.All().Select(assembly => ModuleDefinition.ReadModule(assembly.Location)).ToArray();
        try
        {
            var map = Types(modules).ToDictionary(Key, StringComparer.Ordinal);
            var roots = ProductionAssemblies.All().SelectMany(assembly => assembly.GetTypes()).Where(IsPublicController)
                .Select(type => map[$"{type.Assembly.GetName().Name}:{type.FullName!.Replace('+', '/')}"]).ToArray();
            roots.Should().NotBeEmpty();
            PersistenceOffenders(roots, map).Should().BeEmpty(
                "public controllers and their production helpers must dispatch through the pipeline, never acquire persistence or a handler");
        }
        finally { foreach (var module in modules) module.Dispose(); }
    }

    [Fact]
    public void Persistence_guard_follows_helpers_concrete_types_and_service_location()
    {
        using var module = ModuleDefinition.ReadModule(typeof(PublicSurfaceTests).Assembly.Location);
        using var kernel = ModuleDefinition.ReadModule(typeof(TenantId).Assembly.Location);
        var map = Types([module, kernel]).ToDictionary(Key, StringComparer.Ordinal);
        PersistenceOffenders([Definition<CleanController>(module)], map).Should().BeEmpty();
        PersistenceOffenders([Definition<CleanGenericHelperController>(module)], map).Should().BeEmpty();
        PersistenceOffenders([Definition<CleanIdentifierProbe>(module)], map).Should().BeEmpty();
        PersistenceOffenders([Definition<CleanGenericIdentifierProbe>(module)], map).Should().BeEmpty();
        var predicate = kernel.GetType(typeof(StronglyTypedId).FullName!);
        var plantedAcquisition = new FieldDefinition("BorrowedIdentityService", Mono.Cecil.FieldAttributes.Private | Mono.Cecil.FieldAttributes.Static,
            kernel.ImportReference(typeof(IStronglyTypedId<Guid>)));
        predicate.Fields.Add(plantedAcquisition);
        try
        {
            PersistenceOffenders([Definition<CleanGenericIdentifierProbe>(module)], map).Should().NotBeEmpty(
                "a real interface acquisition in the predicate must restore implementation traversal");
        }
        finally { predicate.Fields.Remove(plantedAcquisition); }
        Dispatches(Definition<PostDispatchHelperController>(module), "Get").Should().BeTrue(
            "the transitive persistence guard must independently refuse helper dispatch after a clean direct Send");
        foreach (var type in new[] { typeof(DirectHandlerController), typeof(HelperController), typeof(ConnectionProbe), typeof(ServiceLocatorProbe), typeof(InterfaceHelperController), typeof(AbstractHelperController), typeof(GenericInterfaceHelperController), typeof(GenericAbstractHelperController), typeof(PostDispatchHelperController), typeof(ConcreteMediatorProbe), typeof(PublisherProbe), typeof(DomainIdentifierProbe), typeof(IdentityServiceProbe) })
            PersistenceOffenders([module.GetType(type.FullName!.Replace('+', '/'))], map).Should().NotBeEmpty(type.Name);
    }

    [Fact]
    public void PublicSurface_Reads_Do_Not_Invoke_JsonSchema_Validation()
    {
        var modules = ProductionAssemblies.All().Select(assembly => ModuleDefinition.ReadModule(assembly.Location)).ToArray();
        try
        {
            var map = Types(modules).ToDictionary(Key, StringComparer.Ordinal);
            var roots = PublicReadHandlers(map);
            roots.Should().HaveCount(5, "all five approved public queries must have an inspected handler");
            ValidationOffenders(roots, map).Should().BeEmpty("public display may parse admitted metadata, but never evaluate a JSON schema");
        }
        finally { foreach (var module in modules) module.Dispose(); }
    }

    [Fact]
    public void Public_validation_guard_follows_direct_concrete_interface_and_generic_helpers()
    {
        using var module = ModuleDefinition.ReadModule(typeof(PublicSurfaceTests).Assembly.Location);
        var map = Types([module]).ToDictionary(Key, StringComparer.Ordinal);
        ValidationOffenders([Definition<CleanGenericHelperController>(module)], map).Should().BeEmpty();
        foreach (var probe in new[] { typeof(ValidationProbe), typeof(ConcreteValidationProbe), typeof(ValidationHelperProbe), typeof(ValidationInterfaceProbe) })
            ValidationOffenders([module.GetType(probe.FullName!.Replace('+', '/'))], map).Should().NotBeEmpty(probe.Name);
    }

    [Fact]
    public void Public_validation_guard_uses_the_production_census_across_all_helper_layers()
    {
        var modules = ProductionAssemblies.All().Select(assembly => ModuleDefinition.ReadModule(assembly.Location)).ToArray();
        try
        {
            var application = modules.Single(module => module.Name == "LearnStack.Modules.Education.Application.dll");
            var handler = application.GetType(typeof(LearnStack.Modules.Education.Application.PublicReads.GetPublicLessonQueryHandler).FullName!);
            foreach (var name in new[] { "LearnStack.Modules.Education.Domain.dll", "LearnStack.Modules.Education.Application.Contracts.dll", "LearnStack.Infrastructure.dll" })
            {
                // Only in-memory metadata changes; the actual production root and
                // assembly census must discover the planted helper on each pass.
                var owner = modules.Single(module => module.Name == name);
                var helper = new TypeDefinition("ReviewProbe", "PublicValidationHelper", Mono.Cecil.TypeAttributes.Class | Mono.Cecil.TypeAttributes.Public);
                owner.Types.Add(helper);
                helper.Fields.Add(new FieldDefinition("Validator", Mono.Cecil.FieldAttributes.Public, owner.ImportReference(typeof(IJsonSchemaValidator))));
                var field = new FieldDefinition("PlantedHelper", Mono.Cecil.FieldAttributes.Private, application.ImportReference(helper));
                handler.Fields.Add(field);
                var map = Types(modules).ToDictionary(Key, StringComparer.Ordinal);
                ValidationOffenders(PublicReadHandlers(map), map).Should().Contain(helper.FullName, name);
                handler.Fields.Remove(field);
                owner.Types.Remove(helper);
            }
        }
        finally { foreach (var module in modules) module.Dispose(); }
    }

    private static TypeDefinition[] PublicReadHandlers(Dictionary<string, TypeDefinition> map) => ProductionAssemblies.All()
        .SelectMany(assembly => assembly.GetTypes())
        .Where(type => type.GetInterfaces().Any(contract => contract.IsGenericType
            && contract.GetGenericTypeDefinition() == typeof(IRequestHandler<,>)
            && contract.GenericTypeArguments[0].IsDefined(typeof(PublicSurfaceAttribute), false)))
        .Select(type => map[$"{type.Assembly.GetName().Name}:{type.FullName!.Replace('+', '/')}"]).ToArray();

    private static IEnumerable<string> ValidationOffenders(IEnumerable<TypeDefinition> roots, Dictionary<string, TypeDefinition> map)
    {
        ILookup<string, TypeDefinition>? implementations = null;
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<TypeDefinition>(roots);
        while (queue.TryDequeue(out var type))
        {
            if (!visited.Add(Key(type))) continue;
            if (type.IsInterface || type.IsAbstract)
                foreach (var implementation in (implementations ??= Implementations(map))[Key(type)])
                    queue.Enqueue(implementation);
            foreach (var reference in Il.ReferencedTypeReferences(type))
            {
                if (reference.GetElementType().FullName == typeof(IJsonSchemaValidator).FullName
                    || reference.FullName.StartsWith("Json.Schema.", StringComparison.Ordinal)
                    || reference.FullName == typeof(LearnStack.Infrastructure.Validation.JsonSchemaNetValidator).FullName)
                    yield return type.FullName;
                if (map.TryGetValue(Key(reference), out var helper)) queue.Enqueue(helper);
            }
        }
    }

    private static IEnumerable<string> NonOff(IEnumerable<Type> marked, AuditCatalog catalogue) => marked
        .Where(type => !catalogue.TryGet(type, out var registration) || !registration.WritesNoRow || registration.Entries.Count != 0)
        .Select(type => type.Name);

    private static bool IsPublicController(Type type)
    {
        if (type.IsAbstract || !typeof(ControllerBase).IsAssignableFrom(type)) return false;
        var name = type.Name.EndsWith("Controller", StringComparison.Ordinal) ? type.Name[..^10] : type.Name;
        return type.GetCustomAttributes<RouteAttribute>().Any(route => type.GetMethods()
            .SelectMany(method => method.GetCustomAttributes<HttpMethodAttribute>()).Any(action =>
            {
                var path = $"{route.Template?.Trim('/')}/{action.Template?.Trim('/')}".Trim('/')
                    .Replace("[controller]", name, StringComparison.OrdinalIgnoreCase);
                return path.Equals("public", StringComparison.OrdinalIgnoreCase)
                    || path.StartsWith("public/", StringComparison.OrdinalIgnoreCase);
            }));
    }

    // Each action is checked independently, including its generated async body.
    // Merely finding Send somewhere else in the same controller is insufficient.
    internal static bool Dispatches(TypeDefinition type, string action, string? exactRequest = null,
        IEnumerable<string>? directActions = null)
    {
        // The authenticated census supplies the independently declared unkeyed actions.
        // Public reads keep their GET/HEAD census, including the planted controls below.
        var actionNames = (directActions ?? type.Methods.Where(method => method.IsPublic && method.CustomAttributes.Any(attribute =>
                attribute.AttributeType.FullName == typeof(HttpGetAttribute).FullName
                || attribute.AttributeType.FullName == typeof(HttpHeadAttribute).FullName))
            .Select(method => method.Name).Append(action)).ToHashSet(StringComparer.Ordinal);
        if (!actionNames.Contains(action)) return false;
        var allSends = Il.Methods(type).Where(method => method.Definition.HasBody)
            .SelectMany(method => method.Definition.Body.Instructions)
            .Count(instruction => instruction.Operand is MethodReference call
                && call.DeclaringType.FullName == typeof(ISender).FullName && call.Name == "Send");
        if (allSends != actionNames.Count) return false;
        var sends = Il.Methods(type).Where(method => (method.DeclaredAs == action || method.Definition.Name.StartsWith("<" + action + ">", StringComparison.Ordinal)) && method.Definition.HasBody)
            .SelectMany(method => method.Definition.Body.Instructions.Select((instruction, index) => (method.Definition, instruction, index)))
            .Where(item => item.instruction.Operand is MethodReference call
                && call.DeclaringType.FullName == typeof(ISender).FullName && call.Name == "Send").ToArray();
        // Approved actions dispatch once, constructing the request at that call.
        // Locals, branches and helper-produced requests are deliberately unverifiable.
        if (sends.Length != 1) return false;
        var (definition, instruction, index) = sends[0];
        var send = (MethodReference)instruction.Operand;
        if (!send.HasThis || send.Parameters.Count != 2
            || send.Parameters[1].ParameterType.FullName != typeof(CancellationToken).FullName) return false;
        var position = index - 1;
        if (!SkipValue(definition.Body.Instructions, ref position)) return false;
        while (position >= 0 && definition.Body.Instructions[position].OpCode == OpCodes.Nop) position--;
        return position >= 0 && definition.Body.Instructions[position].OpCode == OpCodes.Newobj
            && definition.Body.Instructions[position].Operand is MethodReference constructor
            && (exactRequest is null
                ? MarkedNames.Contains(constructor.DeclaringType.FullName.Replace('/', '+'))
                : constructor.DeclaringType.FullName == exactRequest);
    }

    // Walk the cancellation-token expression backwards. Stop at control flow and
    // unsupported stack shapes rather than guessing the request argument's origin.
    internal static bool SkipValue(Mono.Collections.Generic.Collection<Instruction> instructions, ref int position)
    {
        var needed = 1;
        while (position >= 0 && needed > 0)
        {
            var instruction = instructions[position--];
            if (instruction.OpCode == OpCodes.Nop) continue;
            if (instruction.OpCode.FlowControl is FlowControl.Branch or FlowControl.Cond_Branch or FlowControl.Return or FlowControl.Throw) return false;
            var push = instruction.OpCode.StackBehaviourPush switch
            {
                StackBehaviour.Push1 or StackBehaviour.Pushi or StackBehaviour.Pushi8 or StackBehaviour.Pushr4 or StackBehaviour.Pushr8 or StackBehaviour.Pushref => 1,
                StackBehaviour.Varpush when instruction.Operand is MethodReference call =>
                    instruction.OpCode == OpCodes.Newobj || call.ReturnType.FullName != "System.Void" ? 1 : 0,
                _ => 0
            };
            var pop = instruction.OpCode.StackBehaviourPop switch
            {
                StackBehaviour.Pop0 => 0,
                StackBehaviour.Pop1 or StackBehaviour.Popi or StackBehaviour.Popref => 1,
                StackBehaviour.Varpop when instruction.Operand is MethodReference call =>
                    call.Parameters.Count + (call.HasThis && instruction.OpCode != OpCodes.Newobj ? 1 : 0),
                _ => -1
            };
            if (push != 1 || pop < 0) return false;
            needed = needed - push + pop;
        }
        return needed == 0;
    }

    private static readonly HashSet<string> MarkedNames = ProductionAssemblies.All()
        .Append(typeof(PublicSurfaceTests).Assembly).SelectMany(assembly => assembly.GetTypes())
        .Where(type => type.IsDefined(typeof(PublicSurfaceAttribute), false))
        .Select(type => type.FullName!).ToHashSet(StringComparer.Ordinal);

    // The platform operator surface (ADR-0101 § 4) is its own closed surface with its own scheme: minimal
    // endpoints in a group, one verb, one policy, one fixed metadata. It is excluded by exact type (and the
    // compiler's nested types of it), so a mapping anywhere else is still a bypass; its own population is
    // asserted in PlatformOperatorHttpTests.
    private const string OperatorSurface = "LearnStack.Api.Platform.PlatformOperatorEndpoints";

    private static IEnumerable<string> MinimalBypasses(ModuleDefinition module) => Types([module])
        .Where(type => type.FullName != OperatorSurface && !type.FullName.StartsWith(OperatorSurface + "/", StringComparison.Ordinal))
        .Where(type =>
    {
        var methods = Il.Methods(type).Where(method => method.Definition.HasBody).ToArray();
        var composition = methods.SelectMany(method => method.Definition.Body.Instructions
                .Where(instruction => instruction.Operand is MethodReference call && EndpointComposition.IsCapability(call)
                    && !EndpointComposition.IsFixedInfrastructureMetadata(method.Definition, instruction))
                .Select(instruction => (method.Definition, Instruction: instruction, Call: (MethodReference)instruction.Operand)))
            .ToArray();
        var calls = composition.Where(site => !(site.Instruction.OpCode == OpCodes.Call
            && composition.Count(candidate => candidate.Call.Name == site.Call.Name) == 1
            && (site.Call.Name == "MapControllers" && type.FullName == "Program" && site.Definition.Name == "<Main>$"
                || site.Call.Name is "MapOpenApi" or "MapScalarApiReference"
                    && type.FullName == "LearnStack.Api.Versioning.ApiVersioningExtensions" && site.Definition.Name == "MapLearnStackOpenApi"))).ToArray();
        return calls.Length != 0 && !(type.Name == "Program" && calls.Length == 1 && calls[0].Call.Name == "MapGet"
            && calls[0].Instruction.OpCode == OpCodes.Call
            && EndpointComposition.HasLiteralPath(calls[0].Definition, calls[0].Instruction, "/healthz"));
    }).Select(type => type.FullName.Replace('/', '+'));

    internal static IEnumerable<string> PersistenceOffenders(IEnumerable<TypeDefinition> roots, Dictionary<string, TypeDefinition> map,
        Func<TypeDefinition, IEnumerable<TypeReference>>? referenceProjection = null,
        Func<TypeDefinition, bool>? validatedSenderBoundary = null)
    {
        var controllers = roots.ToArray();
        var controllerKeys = controllers.Select(Key).ToHashSet(StringComparer.Ordinal);
        var queue = new Queue<(TypeDefinition Type, bool ExpandImplementations)>(controllers.Select(type => (type, true)));
        var paths = controllers.ToDictionary(Key, type => type.FullName, StringComparer.Ordinal);
        ILookup<string, TypeDefinition>? implementations = null;
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var expanded = new HashSet<string>(StringComparer.Ordinal);
        while (queue.TryDequeue(out var current))
        {
            var type = current.Type;
            if (current.ExpandImplementations && (type.IsInterface || type.IsAbstract) && expanded.Add(Key(type)))
                foreach (var implementation in (implementations ??= Implementations(map))[Key(type)])
                {
                    paths.TryAdd(Key(implementation), paths[Key(type)] + " -> " + implementation.FullName);
                    queue.Enqueue((implementation, true));
                }
            if (!visited.Add(Key(type))) continue;
            var references = (referenceProjection?.Invoke(type) ?? Il.ReferencedTypeReferences(type)).ToArray();
            if (references.Any(reference => Forbidden(reference.FullName))
                || (!controllerKeys.Contains(Key(type)) && validatedSenderBoundary?.Invoke(type) is not true && references.Any(reference =>
                    reference.FullName == typeof(ISender).FullName || reference.FullName == typeof(IMediator).FullName))
                || Il.Methods(type).Any(method => method.Definition.HasBody && method.Definition.Body.Instructions.Any(instruction =>
                    instruction.Operand is MethodReference call && call.Name == "get_RequestServices")))
                yield return paths[Key(type)];
            foreach (var reference in references)
                if (map.TryGetValue(Key(reference), out var helper)
                    // A value object's own identifier-interface declaration is
                    // metadata, not acquisition of every ID implementation. An
                    // injected interface still follows implementations normally.
                    && !(reference.GetElementType().FullName == typeof(IStronglyTypedId<>).FullName
                        && (type.IsValueType && type.Interfaces.Any(contract => Key(contract.InterfaceType) == Key(reference))
                            || IsPureIdentifierConstraint(type, reference)))
                    // Il already scans generated members as part of their owner.
                    // Re-enqueuing an action's state machine would misclassify its
                    // sanctioned sender as a separate helper dependency.
                    && !(helper.IsNested && visited.Contains(Key(helper.DeclaringType))
                        && helper.CustomAttributes.Any(attribute => attribute.AttributeType.Name == "CompilerGeneratedAttribute")))
                {
                    paths.TryAdd(Key(helper), paths[Key(type)] + " -> " + helper.FullName);
                    // Inheriting a base class acquires its members, not every
                    // sibling implementation. An actual abstract collaborator
                    // in a field/signature still expands its concrete services.
                    var ownOrInherited = Key(type) == Key(reference)
                        || type.BaseType is { } parent && Key(parent) == Key(reference);
                    queue.Enqueue((helper, (!ownOrInherited || Acquires(type, Key(reference)))
                        && !IsExceptionStatusObservation(type, reference)));
                }
        }
    }

    // These two fixed HTTP projections inspect the Error carried by an already
    // supplied exception; they do not acquire or construct a concrete exception.
    private static bool IsExceptionStatusObservation(TypeDefinition owner, TypeReference reference)
    {
        const string exception = "LearnStack.SharedKernel:LearnStack.SharedKernel.Errors.LearnStackException";
        var ownerKey = Key(owner);
        var statusMap = ownerKey == "LearnStack.Api:LearnStack.Api.Common.HttpStatusMap";
        var problemFactory = ownerKey == "LearnStack.Api:LearnStack.Api.Common.ProblemDetailsFactory";
        if ((!statusMap && !problemFactory) || Key(reference) != exception || Acquires(owner, exception)) return false;
        bool ExactMethod(MethodDefinition method) => method.IsStatic && method.Name == "For"
            && method.Parameters.Count == (statusMap ? 1 : 2)
            && method.Parameters[0].ParameterType.FullName == "System.Exception"
            && (statusMap ? method.ReturnType.FullName == "System.Int32"
                : method.ReturnType.FullName == "Microsoft.AspNetCore.Mvc.ProblemDetails"
                    && method.Parameters[1].ParameterType.FullName == "Microsoft.AspNetCore.Http.HttpContext");
        var methods = Il.Methods(owner).Where(pair => pair.Definition.HasBody).ToArray();
        var locals = methods.SelectMany(pair => pair.Definition.Body.Variables
            .Where(variable => Key(variable.VariableType) == exception).Select(_ => pair.Definition)).ToArray();
        if (locals.Length != 1 || locals.Any(method => !ExactMethod(method))) return false;
        var uses = methods.SelectMany(pair => pair.Definition.Body.Instructions
            .Where(instruction => instruction.Operand is TypeReference type && Key(type) == exception
                || instruction.Operand is MethodReference method && Key(method.DeclaringType) == exception)
            .Select(instruction => (pair.Definition, Instruction: instruction))).ToArray();
        var getters = statusMap ? 1 : 4;
        return uses.Length == getters + 1 && uses.All(use => ExactMethod(use.Definition))
            && uses.Count(use => use.Instruction.OpCode == OpCodes.Isinst && use.Instruction.Operand is TypeReference) == 1
            && uses.Count(use => use.Instruction.OpCode == OpCodes.Callvirt && use.Instruction.Operand is MethodReference method
                && method.Name == "get_Error" && method.Parameters.Count == 0
                && method.ReturnType.FullName == "LearnStack.SharedKernel.Results.Error") == getters;
    }

    // A value-constrained generic predicate reads the actual supplied struct;
    // its constraint does not acquire every unrelated ID implementation. An
    // interface field/parameter/return remains an acquisition and is expanded.
    private static bool IsPureIdentifierConstraint(TypeDefinition type, TypeReference reference) =>
        type.FullName == typeof(StronglyTypedId).FullName && type.IsAbstract && type.IsSealed
        && !type.HasFields && !type.HasProperties && type.Methods.Count == 2 && !Acquires(type, Key(reference))
        && type.Methods.All(method => method.IsStatic && method.Name is "IsAssigned" or "IsAssignedWhenPresent"
            && method.Parameters.Count == 1 && method.GenericParameters.Count == 1
            && method.GenericParameters[0].HasNotNullableValueTypeConstraint
            && method.GenericParameters[0].Constraints.Any(constraint => Key(constraint.ConstraintType) == Key(reference)));

    private static bool Acquires(TypeDefinition owner, string dependency) => owner.Fields
        .SelectMany(field => Il.ExpandedTypeReferences(field.FieldType))
        .Concat(owner.Properties.SelectMany(property => Il.ExpandedTypeReferences(property.PropertyType)))
        .Concat(owner.Methods.SelectMany(method => method.Parameters.SelectMany(parameter => Il.ExpandedTypeReferences(parameter.ParameterType))
            .Concat(Il.ExpandedTypeReferences(method.ReturnType))))
        .Any(reference => Key(reference) == dependency);

    // Reverse the same interface/base closure once per walk. Each candidate
    // contributes at most once per contract, in the original map order. An
    // edge back to the candidate itself still counts in cyclic metadata.
    internal static ILookup<string, TypeDefinition> Implementations(Dictionary<string, TypeDefinition> map)
    {
        IEnumerable<string> Contracts(TypeDefinition candidate)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Stack<TypeDefinition>();
            pending.Push(candidate);
            while (pending.TryPop(out var current))
            {
                foreach (var parent in current.Interfaces.Select(item => item.InterfaceType)
                    .Concat(current.BaseType is { } basis ? [basis] : []))
                {
                    var key = Key(parent);
                    if (!seen.Add(key)) continue;
                    yield return key;
                    if (map.TryGetValue(key, out var declaration)) pending.Push(declaration);
                }
            }
        }
        return map.Values.Where(candidate => !candidate.IsInterface)
            .SelectMany(candidate => Contracts(candidate), (candidate, key) => (candidate, key))
            .ToLookup(entry => entry.key, entry => entry.candidate, StringComparer.Ordinal);
    }

    internal static bool Implements(TypeDefinition type, string contract, Dictionary<string, TypeDefinition> map, HashSet<string> visited)
    {
        if (!visited.Add(Key(type))) return false;
        return type.Interfaces.Select(item => item.InterfaceType).Concat(type.BaseType is { } parent ? [parent] : [])
            .Any(reference => Key(reference) == contract
                || (map.TryGetValue(Key(reference), out var definition) && Implements(definition, contract, map, visited)));
    }

    private static bool Forbidden(string name) => name.StartsWith("Npgsql", StringComparison.Ordinal)
        || name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
        || name.StartsWith("System.Data.", StringComparison.Ordinal)
        || name.StartsWith("MediatR.IRequestHandler", StringComparison.Ordinal)
        || name.StartsWith("MediatR.INotificationHandler", StringComparison.Ordinal)
        || name == typeof(IMediator).FullName || name == typeof(Mediator).FullName || name == typeof(IPublisher).FullName
        || name.StartsWith("Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions", StringComparison.Ordinal)
        || name == typeof(IServiceProvider).FullName
        || name.StartsWith("LearnStack.SharedKernel.Persistence.IUnitOfWork", StringComparison.Ordinal)
        || (name.StartsWith("LearnStack.Modules.", StringComparison.Ordinal)
            && (name.Contains(".Infrastructure.", StringComparison.Ordinal) || name.Contains(".Domain.", StringComparison.Ordinal)
                || (name.Contains(".Application.", StringComparison.Ordinal) && !name.Contains(".Application.Contracts.", StringComparison.Ordinal))))
        || name.EndsWith("IPublicTenantConfigurationReader", StringComparison.Ordinal)
        || name.EndsWith("ITenantSettingsAccessor", StringComparison.Ordinal);

    private static string Key(TypeReference type)
    {
        var definition = type.GetElementType();
        return $"{definition.Scope?.Name?.Replace(".dll", "", StringComparison.Ordinal)}:{definition.FullName}";
    }
    private static IEnumerable<TypeDefinition> Types(IEnumerable<ModuleDefinition> modules) => modules.SelectMany(module => module.Types.SelectMany(Flatten));
    private static IEnumerable<TypeDefinition> Flatten(TypeDefinition type) => new[] { type }.Concat(type.NestedTypes.SelectMany(Flatten));
    private static TypeDefinition Definition<T>(ModuleDefinition module) => module.GetType(typeof(T).FullName!.Replace('+', '/'));

    [PublicSurface] private sealed record OffProbe : IRequest<Result<string>>;
    [PublicSurface] private sealed record MustProbe;
    [PublicSurface] private sealed record ShouldProbe;
    [PublicSurface] private sealed record MayProbe;
    [PublicSurface] private sealed record UnregisteredProbe;
    private sealed record UnmarkedProbe : IRequest<Result<string>>;
    private sealed class ProbeSource : IAuditCatalogSource
    {
        public string ModuleName => "probe";
        public void Describe(IAuditCatalogBuilder builder) => builder.Off<OffProbe>()
            .MustAudit<MustProbe>("probe.page.read", OperationType.ReadSensitive, typeof(object))
            .ShouldAudit<ShouldProbe>("probe.page.read", OperationType.ReadSensitive, typeof(object))
            .MayAudit<MayProbe>("probe.page.read", OperationType.ReadSensitive, typeof(object));
    }
    private sealed class CleanController(ISender sender)
    {
        public Task<Result<string>> Get(CancellationToken cancellationToken) => sender.Send(new OffProbe(), cancellationToken);
    }
    private sealed class DirectHandlerController(IRequestHandler<OffProbe, Result<string>> handler)
    {
        public Task<Result<string>> Get(CancellationToken cancellationToken) => handler.Handle(new OffProbe(), cancellationToken);
    }
    private sealed class HelperController(DirectHandlerController helper)
    {
        public Task<Result<string>> Get(CancellationToken cancellationToken) => helper.Get(cancellationToken);
    }
    private sealed class UnmarkedController(ISender sender)
    {
        public Task<Result<string>> Get(CancellationToken cancellationToken) => sender.Send(new UnmarkedProbe(), cancellationToken);
    }
    private sealed class DiscardedMarkedController(ISender sender)
    {
        public Task<Result<string>> Get(CancellationToken cancellationToken)
        {
            _ = new OffProbe();
            return sender.Send(new UnmarkedProbe(), cancellationToken);
        }
    }
    private sealed class MixedController(ISender sender)
    {
        public async Task<Result<string>> Get(CancellationToken cancellationToken)
        {
            var result = await sender.Send(new OffProbe(), cancellationToken);
            await sender.Send(new UnmarkedProbe(), cancellationToken);
            return result;
        }
    }
    private sealed class LambdaSendController(ISender sender)
    {
        public async Task<Result<string>> Get(CancellationToken cancellationToken)
        {
            var result = await sender.Send(new OffProbe(), cancellationToken);
            Func<Task<Result<string>>> extra = () => sender.Send(new UnmarkedProbe(), cancellationToken);
            await extra();
            return result;
        }
    }
    private sealed class PrivateSendController(ISender sender)
    {
        public async Task<Result<string>> Get(CancellationToken cancellationToken)
        {
            var result = await sender.Send(new OffProbe(), cancellationToken);
            await HiddenSend(cancellationToken);
            return result;
        }
        private Task<Result<string>> HiddenSend(CancellationToken cancellationToken) => sender.Send(new UnmarkedProbe(), cancellationToken);
    }
    private sealed class DecoratedPrivateSendController(ISender sender)
    {
        public async Task<Result<string>> Get(CancellationToken cancellationToken)
        {
            var result = await sender.Send(new OffProbe(), cancellationToken);
            await HiddenSend(cancellationToken);
            return result;
        }
        [HttpGet]
        private Task<Result<string>> HiddenSend(CancellationToken cancellationToken) => sender.Send(new UnmarkedProbe(), cancellationToken);
    }
    private sealed class VariableController(ISender sender, IRequest<Result<string>> request)
    {
        public Task<Result<string>> Get(CancellationToken cancellationToken)
        {
            _ = new OffProbe();
            return sender.Send(request, cancellationToken);
        }
    }
    private interface IConnectionProbe
    {
        Task<string> Get(CancellationToken cancellationToken);
    }
    private sealed class InterfaceHelperController(IConnectionProbe helper)
    {
        public Task<string> Get(CancellationToken cancellationToken) => helper.Get(cancellationToken);
    }
    private abstract class AbstractConnectionProbe
    {
        public abstract Task<string> Get(CancellationToken cancellationToken);
    }
    private sealed class AbstractHelperController(AbstractConnectionProbe helper)
    {
        public Task<string> Get(CancellationToken cancellationToken) => helper.Get(cancellationToken);
    }
    private sealed class ConcreteConnectionProbe(Npgsql.NpgsqlDataSource source) : AbstractConnectionProbe
    {
        public override async Task<string> Get(CancellationToken cancellationToken)
        {
            await using var connection = await source.OpenConnectionAsync(cancellationToken);
            return connection.State.ToString();
        }
    }
    private sealed class ConnectionProbe(Npgsql.NpgsqlDataSource source) : IConnectionProbe
    {
        public async Task<string> Get(CancellationToken cancellationToken)
        {
            await using var connection = await source.OpenConnectionAsync(cancellationToken);
            return connection.State.ToString();
        }
    }
    private interface IGenericConnectionProbe<T>
    {
        Task<string> Get(CancellationToken cancellationToken);
    }
    private abstract class GenericAbstractConnectionProbe<T>
    {
        public abstract Task<string> Get(CancellationToken cancellationToken);
    }
    private sealed class GenericConnectionProbe<T>(Npgsql.NpgsqlDataSource source)
        : GenericAbstractConnectionProbe<T>, IGenericConnectionProbe<T>
    {
        public override async Task<string> Get(CancellationToken cancellationToken)
        {
            await using var connection = await source.OpenConnectionAsync(cancellationToken);
            return connection.State.ToString();
        }
    }
    private sealed class GenericInterfaceHelperController(IGenericConnectionProbe<string> helper)
    {
        public Task<string> Get(CancellationToken cancellationToken) => helper.Get(cancellationToken);
    }
    private sealed class GenericAbstractHelperController(GenericAbstractConnectionProbe<string> helper)
    {
        public Task<string> Get(CancellationToken cancellationToken) => helper.Get(cancellationToken);
    }
    private interface ICleanGenericHelper<T>
    {
        T Get();
    }
    private sealed class CleanGenericHelper<T> : ICleanGenericHelper<T>
    {
        public T Get() => default!; // Never executed; clean generic implementation traversal control.
    }
    private sealed class CleanGenericHelperController(ICleanGenericHelper<string> helper)
    {
        public string Get() => helper.Get();
    }
    private sealed class HiddenSendHelper(ISender sender)
    {
        public Task<Result<string>> Get(CancellationToken cancellationToken) => sender.Send(new UnmarkedProbe(), cancellationToken);
    }
    private sealed class PostDispatchHelperController(ISender sender, HiddenSendHelper helper)
    {
        public async Task<Result<string>> Get(CancellationToken cancellationToken)
        {
            var result = await sender.Send(new OffProbe(), cancellationToken);
            await helper.Get(cancellationToken);
            return result;
        }
    }
    private sealed class ConcreteMediatorProbe(Mediator mediator)
    {
        public Task<Result<string>> Get(CancellationToken cancellationToken) => mediator.Send(new UnmarkedProbe(), cancellationToken);
    }
    private sealed class PublisherProbe(IPublisher publisher)
    {
        public Task Get(CancellationToken cancellationToken) => publisher.Publish(new object(), cancellationToken);
    }
    private sealed class ServiceLocatorProbe(IServiceProvider services)
    {
        public object? Get() => services.GetService(typeof(Npgsql.NpgsqlDataSource));
    }
    private sealed class CleanIdentifierProbe
    {
        public static TenantId Read() => TenantId.From(Guid.NewGuid());
    }
    private sealed class CleanGenericIdentifierProbe
    {
        public static bool Read() => StronglyTypedId.IsAssigned(TenantId.From(Guid.NewGuid()));
    }
    private sealed class DomainIdentifierProbe
    {
        public static LearnStack.Modules.Audit.Domain.AuditConfigId? Read() => null;
    }
    private sealed class IdentityServiceProbe(IStronglyTypedId<Guid> identity)
    {
        public Guid Read() => identity.Value;
    }
    private sealed class HiddenIdentityService(Npgsql.NpgsqlDataSource source) : IStronglyTypedId<Guid>
    {
        public Guid Value => source.GetType().GUID;
        public bool IsInitialized() => true;
    }
    private sealed class ValidationProbe(IJsonSchemaValidator validator)
    {
        public IJsonSchemaValidator Value => validator;
    }
    private sealed class ConcreteValidationProbe
    {
        public static LearnStack.Infrastructure.Validation.JsonSchemaNetValidator? Value => null;
    }
    private sealed class ValidationHelperProbe(ValidationProbe helper)
    {
        public ValidationProbe Value => helper;
    }
    private interface IValidationHelper<T> { T Read(); }
    private sealed class HiddenValidationHelper<T>(IJsonSchemaValidator validator) : IValidationHelper<T>
    {
        public T Read() => throw new NotSupportedException(validator.GetType().Name); // Scanned, never executed.
    }
    private sealed class ValidationInterfaceProbe(IValidationHelper<string> helper)
    {
        public string Read() => helper.Read();
    }
    [Route("[controller]")]
    private sealed class PublicController : ControllerBase
    {
        [HttpGet("site")] public OkObjectResult Get() => Ok("probe");
    }
    [Route("PUBLIC")]
    private sealed class UppercaseController : ControllerBase
    {
        [HttpHead("site")] public OkObjectResult Head() => Ok("probe");
    }
    private static class MinimalProbe
    {
        public static void Map(WebApplication app) => app.MapGet("/api/v1/public/probe", () => "bypass");
    }
}
