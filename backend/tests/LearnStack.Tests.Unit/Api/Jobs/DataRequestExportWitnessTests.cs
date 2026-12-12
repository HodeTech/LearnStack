using FluentAssertions;
using LearnStack.Api.Jobs;
using LearnStack.Application.Jobs;
using LearnStack.Infrastructure.DataProtection;
using LearnStack.SharedKernel.Audit;
using LearnStack.SharedKernel.DataProtection;
using LearnStack.SharedKernel.Identifiers;
using LearnStack.SharedKernel.Jobs;
using LearnStack.SharedKernel.Persistence;
using LearnStack.SharedKernel.Secrets;
using LearnStack.Tests.Unit.Application.Jobs;
using NSubstitute;
using Xunit;

namespace LearnStack.Tests.Unit.Api.Jobs;

public sealed class DataRequestExportWitnessTests
{
    private const string TestKey = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=";
    private const string Active = "AQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQE=";
    private const string Previous = "AgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgI=";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("invalid")]
    [InlineData(TestKey + "\n")]
    [InlineData("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh9=")] // Nonzero pad bits.
    [InlineData("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHg==")] // 31 bytes.
    [InlineData("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8g")] // 33 bytes.
    [InlineData(Active)]
    [InlineData(Previous)]
    public void Startup_rejects_noncanonical_keys_and_reuse_of_any_artifact_key(string? value)
    {
        var secrets = new TestSecrets(value);
        using var cipher = new DataExportCipher(secrets);
        var create = () => new SubjectExportSigner(secrets, cipher);
        var failure = create.Should().Throw<InvalidOperationException>().Which;
        if (!string.IsNullOrEmpty(value)) failure.ToString().Should().NotContain(value);
    }

    // Independent HMAC-SHA256 vectors over exactly 184 bytes. The full transaction ID exceeds Int64.MaxValue.
    [Theory]
    [InlineData(false, "ff319117f6590241e269dd391a5c3742c2347acc0196ab36c3243a87ae4d1a32")]
    [InlineData(true, "533757c5ff8f5b38300117eb911dd1778c4eced48412d55090b368d09142dbbc")]
    public void Wire_format_binds_the_group_cursor_and_full_transaction(bool organization, string digest)
    {
        var secrets = new TestSecrets(TestKey);
        using var cipher = new DataExportCipher(secrets);
        using var signer = new SubjectExportSigner(secrets, cipher);
        var attempt = new SubjectExportAttempt(BackgroundJobId.From(Id(1)), BackgroundJobAttemptId.From(Id(2)),
            "{}", DateTimeOffset.UnixEpoch.AddYears(60));
        var subject = Subject(new(TenantId.From(Id(4)), organization ? OrganizationId.From(Id(5)) : null));
        var timestamp = DateTime.UnixEpoch.AddTicks(17356896001234560L);

        var proof = signer.Sign(attempt, subject, 12345, 0xf1234567abcdef00UL, Id(6), organization ? 1 : 0,
            organization ? timestamp : null, organization ? AuditEntryId.From(Id(7)) : null, 1735689611000000L, organization);

        proof.JobId.Should().Be(attempt.JobId);
        proof.AttemptId.Should().Be(attempt.AttemptId);
        proof.ExpiresMicroseconds.Should().Be(1735689611000000L);
        proof.Signature.Should().Equal(Convert.FromHexString(digest));
        proof.ToString().Should().Be(nameof(SubjectExportProof));
        attempt.ToString().Should().Be(nameof(SubjectExportAttempt));
    }

    [Fact]
    public async Task Ordinary_dispatch_and_an_unrelated_job_root_cannot_sign_or_read_the_database()
    {
        var secrets = new TestSecrets(TestKey);
        using var cipher = new DataExportCipher(secrets);
        using var signer = new SubjectExportSigner(secrets, cipher);
        var unit = Substitute.For<IUnitOfWork>();
        var witness = new DataRequestExportWitness(unit, signer);
        var fixture = new BackgroundJobExecutionAdmissionTests.Fixture();
        var subject = Subject(new(fixture.Context.TenantId, null));
        var sign = () => witness.SignAsync(subject, Id(6), 0, null, null, false, CancellationToken.None);

        await sign.Should().ThrowAsync<InvalidOperationException>();
        using var execution = fixture.Enter();
        BackgroundJobExecutionAdmission.TryEnterRequest(typeof(BackgroundJobExecutionAdmissionTests.Root),
            fixture.Context, out var request).Should().BeTrue();
        using (request)
        {
            await sign.Should().ThrowAsync<InvalidOperationException>();
        }
        var cancelled = () => witness.SignAsync(subject, Id(6), 0, null, null, false, new CancellationToken(true));
        await cancelled.Should().ThrowAsync<OperationCanceledException>();
        unit.ReceivedCalls().Should().BeEmpty();
    }

    private static Guid Id(int index) => Guid.Parse($"019a0bc1-de9f-7123-8abc-{index:x12}");

    private static UserDataSubject Subject(DataRequestScopeGroup group) =>
        new(Id(3), DataRequestKind.Export, DataRequestOrigin.Self, UserId.From(Id(8)), group, [Id(9)]);

    private sealed class TestSecrets(string? witnessKey) : ISecretProvider
    {
        public string? GetSecret(string key) => key switch
        {
            AuditWitnessKey.Setting => witnessKey,
            DataExportCipher.KeyRingSecret => $$$"""{"active":"active","keys":{"active":"{{{Active}}}","previous":"{{{Previous}}}"}}""",
            _ => null,
        };
    }
}
