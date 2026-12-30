using FluentAssertions;
using Mono.Cecil;

namespace LearnStack.Tests.Architecture;

public sealed partial class OutboxDispatchConventionTests
{
    [Flags]
    private enum StoreUse { None = 0, Outbox = 1, Delivery = 2, Routing = 4, Bridge = 8 }

    // Four complete walks previously differed only by the store name.
    // Keep the type memo within this evaluation. Every mutation and undo
    // must observe current signatures, local types and instruction operands.
    private static Dictionary<string, HashSet<string>> IndexStoreConsumers(ProductionCensus census)
    {
        var stores = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)
        {
            [Store] = new(StringComparer.Ordinal),
            [DeliveryStore] = new(StringComparer.Ordinal),
            [JobRoutingStore] = new(StringComparer.Ordinal),
            [JobBridgeStore] = new(StringComparer.Ordinal),
        };
        var types = new Dictionary<TypeReference, StoreUse>(ReferenceEqualityComparer.Instance);
        foreach (var (body, owner) in OwnedBodies(census)) Observe(body, owner);
        foreach (var type in census.Types.Values)
            foreach (var method in type.Methods)
                if (!method.HasBody) Observe(method, method);
        return stores;

        StoreUse Referenced(TypeReference type)
        {
            if (types.TryGetValue(type, out var known)) return known;
            var use = type.FullName switch
            {
                Store => StoreUse.Outbox,
                DeliveryStore => StoreUse.Delivery,
                JobRoutingStore => StoreUse.Routing,
                JobBridgeStore => StoreUse.Bridge,
                _ => StoreUse.None,
            };
            if (type is GenericInstanceType generic)
                foreach (var argument in generic.GenericArguments) use |= Referenced(argument);
            if (type is TypeSpecification specification) use |= Referenced(specification.ElementType);
            return types[type] = use;
        }

        StoreUse Signature(MethodReference method)
        {
            var use = Referenced(method.ReturnType);
            foreach (var parameter in method.Parameters) use |= Referenced(parameter.ParameterType);
            return use;
        }

        void Observe(MethodDefinition method, MethodDefinition owner)
        {
            var use = Signature(method);
            if (method.HasBody)
            {
                foreach (var local in method.Body.Variables) use |= Referenced(local.VariableType);
                foreach (var instruction in method.Body.Instructions)
                    switch (instruction.Operand)
                    {
                        case MethodReference call:
                            use |= Referenced(call.DeclaringType) | Signature(call);
                            if (call is GenericInstanceMethod generic)
                                foreach (var argument in generic.GenericArguments) use |= Referenced(argument);
                            break;
                        case FieldReference field: use |= Referenced(field.FieldType); break;
                        case TypeReference type: use |= Referenced(type); break;
                    }
            }
            if (use == StoreUse.None) return;
            Record(StoreUse.Outbox, Store);
            Record(StoreUse.Delivery, DeliveryStore);
            Record(StoreUse.Routing, JobRoutingStore);
            Record(StoreUse.Bridge, JobBridgeStore);

            void Record(StoreUse flag, string name)
            {
                if ((use & flag) != 0 && owner.DeclaringType.FullName != name) stores[name].Add(MethodId(owner));
            }
        }
    }

    private static void AssertStoreConsumerIndex(ProductionCensus census)
    {
        using var scan = census.BeginDetectorScan();
        foreach (var store in new[] { Store, DeliveryStore, JobRoutingStore, JobBridgeStore })
        {
            var raw = OwnedBodies(census).Where(item => item.Owner.DeclaringType.FullName != store
                    && ReferencesCapability(item.Body, store)).Select(item => MethodId(item.Owner))
                .Concat(census.Types.Values.SelectMany(type => type.Methods).Where(method =>
                    !method.HasBody && method.DeclaringType.FullName != store && ReferencesCapability(method, store)).Select(MethodId))
                .ToHashSet(StringComparer.Ordinal);
            raw.Should().NotBeEmpty();
            raw.SetEquals(census.StoreConsumers(store)).Should().BeTrue("the independent full walk must agree for {0}", store);
        }
    }
}
