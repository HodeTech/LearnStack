using FluentAssertions;
using LearnStack.SharedKernel.Domain;
using LearnStack.SharedKernel.Email;
using LearnStack.SharedKernel.Entitlements;
using LearnStack.SharedKernel.Idempotency;
using LearnStack.SharedKernel.Identifiers;
using LearnStack.SharedKernel.Identity;
using LearnStack.SharedKernel.Platform;
using Xunit;

namespace LearnStack.Tests.Unit.SharedKernel;

public sealed class KernelValueGuardTests
{
    [Fact]
    public void JsonValue_NestingLimit_MatchesBothValidationPaths()
    {
        static string Nested(int depth) => new string('[', depth) + "0" + new string(']', depth);
        var within = Nested(JsonValue.MaxDepth);
        JsonValue.IsWellFormed(within).Should().BeTrue();
        JsonValue.EnsureWellFormed(within, "value");
        var beyond = Nested(JsonValue.MaxDepth + 1);
        JsonValue.IsWellFormed(beyond).Should().BeFalse();
        FluentActions.Invoking(() => JsonValue.EnsureWellFormed(beyond, "value"))
            .Should().Throw<ArgumentException>().WithParameterName("value");
    }

    [Fact]
    public void ValueGuards_NullInput_NamesTheCallersParameter()
    {
        UrlSlug.IsUrlSafe(null).Should().BeFalse();
        FluentActions.Invoking(() => UrlSlug.EnsureUrlSafe(null!, "slug")).Should()
            .Throw<ArgumentException>().WithParameterName("slug");
        FluentActions.Invoking(() => MappedLength.EnsureAtMost(null!, 10, "title")).Should()
            .Throw<ArgumentNullException>().WithParameterName("title");
    }

    [Fact]
    public void ClaimResult_ContradictoryState_RejectsBeforeConsumption()
    {
        var response = new IdempotentResponse(204, null, new Dictionary<string, IReadOnlyList<string>>(), []);
        var token = Guid.NewGuid();
        FluentActions.Invoking(() => new IdempotencyClaimResult(IdempotencyClaim.Acquired, Guid.Empty, null))
            .Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => new IdempotencyClaimResult(IdempotencyClaim.Completed, Guid.Empty, null))
            .Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => new IdempotencyClaimResult(IdempotencyClaim.InFlight, token, null))
            .Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => new IdempotencyClaimResult(IdempotencyClaim.Unreplayable, Guid.Empty, response))
            .Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => new IdempotencyClaimResult((IdempotencyClaim)99, Guid.Empty, null))
            .Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void EntitlementProjection_NegativeGeneration_IsRejected()
    {
        var create = () => new EntitlementProjection(TenantId.From(Guid.CreateVersion7()), "test",
            new Dictionary<string, bool>(), new Dictionary<string, long>(), ComplianceCaps.None, null, null, -1);
        create.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void FederationClientSecret_ReservedPrefix_IsDistinctFromEmbeddedLiteralText()
    {
        FederationClientSecret.TryCreate("${reference}", out var secret).Should().BeFalse();
        secret.Should().BeNull();
        FederationClientSecret.TryCreate("before${reference}after", out _).Should().BeTrue();
    }

    [Fact]
    public void PlatformOperatorSubject_MultilineIssuer_IsRejected()
    {
        FluentActions.Invoking(() => PlatformOperatorSubject.Digest("first\nsecond", "subject"))
            .Should().Throw<ArgumentException>().WithParameterName("issuer");
    }

    [Fact]
    public void DeliveryStatus_DefaultValue_IsUnavailable() =>
        default(InvitationEmailDeliveryStatus).Should().Be(InvitationEmailDeliveryStatus.Unavailable);
}
