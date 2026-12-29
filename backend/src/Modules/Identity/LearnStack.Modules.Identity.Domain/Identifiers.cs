using LearnStack.SharedKernel;
using LearnStack.SharedKernel.Identifiers;
using Vogen;

namespace LearnStack.Modules.Identity.Domain;

[ValueObject<Guid>(LearnStackVogenDefaults.IdMask)]
public readonly partial record struct ProviderEventTargetId : IStronglyTypedId<Guid>;

[ValueObject<Guid>(LearnStackVogenDefaults.IdMask)]
public readonly partial record struct MembershipId : IStronglyTypedId<Guid>;

[ValueObject<Guid>(LearnStackVogenDefaults.IdMask)]
public readonly partial record struct RoleId : IStronglyTypedId<Guid>;

[ValueObject<Guid>(LearnStackVogenDefaults.IdMask)]
public readonly partial record struct InvitationId : IStronglyTypedId<Guid>;

[ValueObject<Guid>(LearnStackVogenDefaults.IdMask)]
public readonly partial record struct InvitationGenerationId : IStronglyTypedId<Guid>;

[ValueObject<Guid>(LearnStackVogenDefaults.IdMask)]
public readonly partial record struct InvitationEmailReceiptId : IStronglyTypedId<Guid>;

[ValueObject<Guid>(LearnStackVogenDefaults.IdMask)]
public readonly partial record struct FederationConnectionId : IStronglyTypedId<Guid>;

[ValueObject<Guid>(LearnStackVogenDefaults.IdMask)]
public readonly partial record struct FederationOperationId : IStronglyTypedId<Guid>;

[ValueObject<Guid>(LearnStackVogenDefaults.IdMask)]
public readonly partial record struct FederationTestAttemptId : IStronglyTypedId<Guid>;

[ValueObject<Guid>(LearnStackVogenDefaults.IdMask)]
public readonly partial record struct DataSubjectRequestId : IStronglyTypedId<Guid>;

[ValueObject<Guid>(LearnStackVogenDefaults.IdMask)]
public readonly partial record struct DataExportArtifactId : IStronglyTypedId<Guid>;

[ValueObject<Guid>(LearnStackVogenDefaults.IdMask)]
public readonly partial record struct DataExportTicketId : IStronglyTypedId<Guid>;
