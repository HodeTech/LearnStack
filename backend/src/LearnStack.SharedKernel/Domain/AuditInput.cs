using LearnStack.SharedKernel.Identifiers;

namespace LearnStack.SharedKernel.Domain;

/// <summary>
/// The pair every audit stamp is made of: a meaningful instant and a real actor.
/// </summary>
/// <remarks>
/// Lifted out of <see cref="AuditableEntity{TId}"/> because the rule is the pair,
/// not the base class. An entity that carries <c>updated_at</c> / <c>updated_by</c>
/// without deriving — a composite-keyed row with no surrogate id, which cannot
/// derive — needs the same guard, and the one that skipped it accepted
/// <c>default(DateTimeOffset)</c> and an uninitialized actor and threw
/// <c>ValueObjectValidationException</c> from inside the Vogen EF converter at
/// persist time instead: three layers from the call, and naming neither the
/// property nor the aggregate.
/// </remarks>
public static class AuditInput
{
    /// <summary>
    /// Refuses the two programmer-error sentinels: the default timestamp
    /// (0001-01-01) and the default / empty <see cref="UserId"/>.
    /// </summary>
    public static void EnsureValid(DateTimeOffset at, UserId by)
    {
        if (at == default)
        {
            throw new ArgumentException(
                "Audit timestamp must be a meaningful instant, not default(DateTimeOffset). Pass the value from IClock.UtcNow.",
                nameof(at));
        }

        // IsInitialized() first: reading Value on an unset Vogen id throws
        // ValueObjectValidationException from inside the id type, which is neither
        // this guard's contract nor a message a caller can act on.
        if (!by.IsInitialized() || by.Value == Guid.Empty)
        {
            throw new ArgumentException(
                "Audit actor must be a real UserId, not default(UserId). Pass the resolved ITenantContext.UserId.",
                nameof(by));
        }
    }
}
