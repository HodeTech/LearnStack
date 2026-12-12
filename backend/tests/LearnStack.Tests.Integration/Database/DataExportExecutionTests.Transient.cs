using FluentAssertions;
using LearnStack.Api.Jobs;
using LearnStack.SharedKernel.Audit;
using LearnStack.SharedKernel.DataProtection;
using LearnStack.SharedKernel.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;
using static LearnStack.Tests.Integration.Database.IdentityMembershipFixture;

namespace LearnStack.Tests.Integration.Database;

public sealed partial class DataExportExecutionTests
{
    [Theory]
    [InlineData("statement_timeout", "dependency_unavailable")]
    [InlineData("lock_timeout", "dependency_unavailable")]
    [InlineData("invalid_signature", "unexpected_fault")]
    public async Task A_real_audit_projection_timeout_is_retryable_and_distinct_from_a_database_refusal(
        string condition, string expectedCode)
    {
        await using var database = await OpenDatabaseAsync();
        var attempt = new ProjectionFailure(condition);
        await using var host = Host(services =>
        {
            services.AddScoped<DataRequestExportWitness>();
            services.AddScoped<IDataRequestExportWitness>(provider => new ProjectionProbe(
                provider.GetRequiredService<DataRequestExportWitness>(), provider.GetRequiredService<IUnitOfWork>(), attempt));
        });
        var request = await FileExportAsync(SchemaFixture.TenantA, null, PersonA, LearnerMembershipA);
        var before = await ArtifactsAsync(SchemaFixture.TenantA, null, PersonA);
        var job = await SubmitAsync(SchemaFixture.TenantA, null, request);

        // The migration owner only holds a lock. The real job runs on its ordinary learnstack_app connection.
        await using var holder = (NpgsqlConnection)await PostgresFixture.OpenAsync(database.MigrationConnectionString);
        await using var held = await holder.BeginTransactionAsync();
        if (condition != "invalid_signature")
            await ExecuteAsync(holder, held, "LOCK TABLE audit_export_private.signing_keys IN ACCESS EXCLUSIVE MODE");

        var failed = await RunAsync(host.Services, job);
        await held.RollbackAsync();

        attempt.Applied.Should().BeTrue("the registered Audit participant requested its first real proof");
        failed.KnownRollback.Should().BeTrue();
        failed.Decision.ErrorCode.Should().Be(expectedCode);
        (await RequestAsync(SchemaFixture.TenantA, null, request)).Status.Should().Be("requested");
        (await ArtifactsAsync(SchemaFixture.TenantA, null, PersonA)).Should().BeEquivalentTo(before);

        var retry = await RetryAfterKnownRollbackAsync(host.Services, database, job, failed);
        retry.CommitAcknowledged.Should().BeTrue();
        retry.Receipt.NormalAttemptOrdinal.Should().Be(2);
        (await RequestAsync(SchemaFixture.TenantA, null, request)).Status.Should().Be("completed");
    }

    private sealed class ProjectionFailure(string condition)
    {
        internal string Condition { get; } = condition;
        internal bool Applied { get; set; }
    }

    /// <summary>Only the first projection call is affected. PostgreSQL itself raises each error.</summary>
    private sealed class ProjectionProbe(DataRequestExportWitness issuer, IUnitOfWork unit, ProjectionFailure failure)
        : IDataRequestExportWitness
    {
        public async Task<SubjectExportProof> SignAsync(UserDataSubject subject, Guid nonce, int ordinal, DateTime? afterTimestamp,
            AuditEntryId? afterId, bool finish, CancellationToken cancellationToken)
        {
            var proof = await issuer.SignAsync(subject, nonce, ordinal, afterTimestamp, afterId, finish, cancellationToken);
            if (failure.Applied) return proof;

            if (failure.Condition == "invalid_signature")
                proof.Signature[0] ^= 1;
            else
                await ExecuteAsync((NpgsqlConnection)unit.Connection, (NpgsqlTransaction)unit.Transaction!,
                    failure.Condition == "lock_timeout"
                        ? "SET LOCAL lock_timeout = '250ms'"
                        : "SET LOCAL statement_timeout = '250ms'");
            failure.Applied = true;
            return proof;
        }
    }
}
