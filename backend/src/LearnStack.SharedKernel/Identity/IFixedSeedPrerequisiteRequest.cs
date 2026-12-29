namespace LearnStack.SharedKernel.Identity;

/// <summary>
/// Seed writers that require ADR-0080's prerequisite check. The marker grants no authority.
/// The source must still verify the exact request, declaration, operation and lock plan.
/// </summary>
public interface IFixedSeedPrerequisiteRequest;
