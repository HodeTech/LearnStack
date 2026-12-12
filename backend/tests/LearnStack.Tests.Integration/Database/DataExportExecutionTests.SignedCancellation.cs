using System.Security.Cryptography;
using FluentAssertions;
using LearnStack.Api.Jobs;
using LearnStack.Infrastructure.Jobs;
using LearnStack.SharedKernel.Audit;
using LearnStack.SharedKernel.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static LearnStack.Tests.Integration.Database.DataRequestSchemaSeed;
using static LearnStack.Tests.Integration.Database.IdentityMembershipFixture;

namespace LearnStack.Tests.Integration.Database;

public sealed partial class DataExportExecutionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancellation_after_signing_a_continuation_rolls_back_and_the_same_job_retries_as_one_no_op(bool finish)
    {
        await using var database = await OpenDatabaseAsync();
        await SeedSubjectRowsAsync(null, new DateTime(2026, 11, 22, 9, 0, 0, DateTimeKind.Utc));
        var gate = new SignedGate(finish);
        await using var host = Host(services =>
        {
            services.AddScoped<DataRequestExportWitness>();
            services.AddScoped<IDataRequestExportWitness>(provider =>
                new PausedWitness(provider.GetRequiredService<DataRequestExportWitness>(), gate));
        });
        var request = await FileExportAsync(SchemaFixture.TenantA, null, PersonA, LearnerMembershipA);
        var job = await SubmitAsync(SchemaFixture.TenantA, null, request);
        var before = await ArtifactsAsync(SchemaFixture.TenantA, null, PersonA);
        var earlier = TenantWideA.Artifact!.Value;
        before.Single(row => row.Id == earlier).Status.Should().Be("available");
        var oldBytes = await ChunkDigestAsync(earlier);

        var run = RunAsync(host.Services, job);
        try
        {
            var first = await Task.WhenAny(gate.Signed.Task, run).WaitAsync(TimeSpan.FromSeconds(30));
            first.Should().BeSameAs(gate.Signed.Task, "the first Audit page must have succeeded");
            (await gate.Signed.Task).Should().Be(finish ? 2 : 1);
            await using var app = await OpenAppAsync();
            await using var transaction = await app.BeginTransactionAsync();
            await ExecuteAsync(app, transaction, "SET LOCAL lock_timeout = '2s'");
            await FenceAsync(app, transaction, SchemaFixture.TenantA, null, null);
            await StepAsync(app, transaction, request, "status='cancelled'");
            await transaction.CommitAsync();
        }
        finally
        {
            gate.Release.TrySetResult();
        }

        var failed = await run;
        failed.KnownRollback.Should().BeTrue("the signed page no longer has a requested export");
        failed.CommitAcknowledged.Should().BeFalse();
        failed.Decision.Disposition.Should().Be(BackgroundJobFailureDisposition.Retry);
        (await RequestAsync(SchemaFixture.TenantA, null, request)).Status.Should().Be("cancelled");
        (await ArtifactsAsync(SchemaFixture.TenantA, null, PersonA)).Should().BeEquivalentTo(before);
        (await SuccessfulFulfilmentsAsync(request)).Should().Be(0);
        var calls = gate.Issued;

        var retry = await RetryAfterKnownRollbackAsync(host.Services, database, job, failed);

        retry.CommitAcknowledged.Should().BeTrue();
        retry.Receipt.Envelope.JobId.Should().Be(job);
        retry.Receipt.NormalAttemptOrdinal.Should().Be(2);
        retry.Receipt.AttemptId.Should().NotBe(failed.Receipt.AttemptId);
        gate.Issued.Should().Be(calls, "the retry must observe cancellation before collecting any data");
        (await RequestAsync(SchemaFixture.TenantA, null, request)).Status.Should().Be("cancelled");
        (await SuccessfulFulfilmentsAsync(request)).Should().Be(1, "only the retry commits the no-op MUST entry");
        (await ArtifactsAsync(SchemaFixture.TenantA, null, PersonA)).Should().BeEquivalentTo(before);
        (await ChunkDigestAsync(earlier)).Should().Equal(oldBytes);
    }

    private async Task<long> SuccessfulFulfilmentsAsync(Guid request)
    {
        await using var app = await OpenAppAsync();
        await using var transaction = await app.BeginTransactionAsync();
        await ScopeAsync(app, transaction, SchemaFixture.TenantA);
        return await ScalarAsync<long>(app, transaction, """
            SELECT count(*) FROM public.audit_log
            WHERE tenant_id=@tenant AND organization_id IS NULL AND entity_id=@request
              AND operation='identity.data_request.fulfill_export' AND operation_class='Must' AND outcome='success'
            """, ("tenant", SchemaFixture.TenantA), ("request", request.ToString("D")));
    }

    private async Task<byte[]> ChunkDigestAsync(Guid artifact)
    {
        await using var app = await OpenAppAsync();
        await using var transaction = await app.BeginTransactionAsync();
        await ScopeAsync(app, transaction, SchemaFixture.TenantA);
        return await ScalarAsync<byte[]>(app, transaction, """
            SELECT sha256(nonce || ciphertext || tag) FROM public.data_export_chunks
            WHERE tenant_id=@tenant AND organization_id IS NULL AND artifact_id=@artifact AND chunk_index=0
            """, ("tenant", SchemaFixture.TenantA), ("artifact", artifact));
    }

    private sealed class SignedGate(bool finish)
    {
        internal bool Finish { get; } = finish;
        internal int Issued;
        internal TaskCompletionSource<int> Signed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>Pause after issuance, before Audit sends the page on the same transaction.</summary>
    private sealed class PausedWitness(DataRequestExportWitness issuer, SignedGate gate) : IDataRequestExportWitness
    {
        public async Task<SubjectExportProof> SignAsync(UserDataSubject subject, Guid nonce, int ordinal, DateTime? afterTimestamp,
            AuditEntryId? afterId, bool finish, CancellationToken cancellationToken)
        {
            var proof = await issuer.SignAsync(subject, nonce, ordinal, afterTimestamp, afterId, finish, cancellationToken);
            Interlocked.Increment(ref gate.Issued);
            if (ordinal > 0 && finish == gate.Finish)
            {
                gate.Signed.TrySetResult(ordinal);
                try
                {
                    await gate.Release.Task.WaitAsync(cancellationToken);
                }
                catch
                {
                    CryptographicOperations.ZeroMemory(proof.Signature);
                    throw;
                }
            }
            return proof;
        }
    }
}
