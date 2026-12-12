using System.Globalization;
using System.Security.Cryptography;
using FluentAssertions;
using LearnStack.Api.Jobs;
using LearnStack.Application.Jobs;
using LearnStack.SharedKernel.Audit;
using LearnStack.SharedKernel.DataProtection;
using LearnStack.SharedKernel.Identifiers;
using LearnStack.SharedKernel.Jobs;
using LearnStack.SharedKernel.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using NpgsqlTypes;
using Xunit;
using static LearnStack.Tests.Integration.Database.IdentityMembershipFixture;

namespace LearnStack.Tests.Integration.Database;

public sealed partial class DataExportExecutionTests
{
    [Fact]
    public async Task A_missing_witness_rolls_back_the_self_export_without_publishing_or_withdrawing_any_artifact()
    {
        await using var database = await OpenDatabaseAsync();
        await using var host = Host(services => services.RemoveAll<IDataRequestExportWitness>());
        var request = await FileExportAsync(SchemaFixture.TenantA, null, PersonA, LearnerMembershipA);
        var before = await ArtifactsAsync(SchemaFixture.TenantA, null, PersonA);

        var result = await RunAsync(host.Services, await SubmitAsync(SchemaFixture.TenantA, null, request));

        result.KnownRollback.Should().BeTrue();
        (await RequestAsync(SchemaFixture.TenantA, null, request)).Status.Should().Be("requested");
        (await ArtifactsAsync(SchemaFixture.TenantA, null, PersonA)).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task The_real_job_witness_is_bound_to_one_live_attempt_transaction_and_ordered_sequence()
    {
        await using var database = await OpenDatabaseAsync();
        var request = await FileExportAsync(SchemaFixture.TenantA, null, PersonA, LearnerMembershipA);
        var other = await FileExportAsync(SchemaFixture.TenantA, null, AdminA, AdminMembershipA);
        var observation = new WitnessObservation();
        await using var host = Host(services =>
        {
            var production = services.Single(service => service.ServiceType == typeof(IDataRequestExportWitness));
            production.Lifetime.Should().Be(ServiceLifetime.Scoped);
            production.ImplementationType.Should().Be<DataRequestExportWitness>();
            services.Remove(production);
            services.AddScoped<DataRequestExportWitness>();
            services.AddScoped<IDataRequestExportWitness>(provider => new WitnessProbe(
                provider.GetRequiredService<DataRequestExportWitness>(), provider.GetRequiredService<SubjectExportSigner>(),
                provider.GetRequiredService<IUnitOfWork>(), database.AppConnectionString, other, observation));
        });

        var result = await RunAsync(host.Services, await SubmitAsync(SchemaFixture.TenantA, null, request));

        observation.Stage.Should().Be("closed", "the registered witness must run every refusal probe");
        result.CommitAcknowledged.Should().BeTrue("disposition {0}, code {1}", result.Decision.Disposition, result.Decision.ErrorCode);
        (await RequestAsync(SchemaFixture.TenantA, null, request)).Status.Should().Be("completed");
        (await RequestAsync(SchemaFixture.TenantA, null, other)).Status.Should().Be("requested");
    }

    private sealed class WitnessObservation
    {
        // The job executor translates exceptions. Record only a fixed probe name for a useful failure.
        internal string Stage { get; set; } = "before admission";
    }

    private sealed record WitnessPage(UserDataSubject Subject, Guid Nonce, int Ordinal, DateTime? Timestamp,
        AuditEntryId? Id, bool Finish, SubjectExportProof Proof)
    {
        public override string ToString() => nameof(WitnessPage);
    }

    /// <summary>
    /// Decorate the actual job's scoped issuer. Test-only re-signing isolates the database predicates from
    /// the MAC check. No key, signature or request data leaves this scope.
    /// </summary>
    private sealed class WitnessProbe(IDataRequestExportWitness issuer, SubjectExportSigner signer, IUnitOfWork unit,
        string appConnectionString, Guid otherRequest, WitnessObservation observation) : IDataRequestExportWitness, IDisposable
    {
        private WitnessPage? _first;

        public async Task<SubjectExportProof> SignAsync(UserDataSubject subject, Guid nonce, int ordinal,
            DateTime? afterTimestamp, AuditEntryId? afterId, bool finish, CancellationToken cancellationToken)
        {
            var transaction = (NpgsqlTransaction)unit.Transaction!;
            var connection = (NpgsqlConnection)unit.Connection;
            var other = new UserDataSubject(otherRequest, DataRequestKind.Export, DataRequestOrigin.Self,
                UserId.From(AdminA), subject.Group, [AdminMembershipA]);
            if (ordinal == 0)
            {
                observation.Stage = "substituted request at issuance";
                var substitute = () => issuer.SignAsync(other, nonce, 0, null, null, false, cancellationToken);
                await substitute.Should().ThrowAsync<InvalidOperationException>();
                observation.Stage = "substituted group at issuance";
                var branch = new UserDataSubject(subject.RequestId, subject.Kind, subject.Origin, subject.SubjectUserId,
                    new(subject.Group.TenantId, OrganizationId.From(SchemaFixture.OrgA1)), [BranchMembershipA1]);
                var retarget = () => issuer.SignAsync(branch, nonce, 0, null, null, false, cancellationToken);
                await retarget.Should().ThrowAsync<InvalidOperationException>();
            }

            observation.Stage = "production issuance";
            var proof = await issuer.SignAsync(subject, nonce, ordinal, afterTimestamp, afterId, finish, cancellationToken);
            observation.Stage = "repeated issuance";
            var repeat = () => issuer.SignAsync(subject, nonce, ordinal, afterTimestamp, afterId, finish, cancellationToken);
            await repeat.Should().ThrowAsync<InvalidOperationException>();
            var page = new WitnessPage(subject, nonce, ordinal, afterTimestamp, afterId, finish, proof);
            var xid = ulong.Parse(await ScalarAsync<string>(connection, transaction, "SELECT pg_current_xact_id()::text"),
                CultureInfo.InvariantCulture);
            if (ordinal == 0)
            {
                _first = page with { Proof = proof with { Signature = proof.Signature.ToArray() } };
                await CheckFirstPageAsync(transaction, page, other, xid);
            }
            else if (finish)
            {
                await CheckFinishAsync(transaction, page, xid);
            }

            return proof;
        }

        private async Task CheckFirstPageAsync(NpgsqlTransaction transaction, WitnessPage page, UserDataSubject other, ulong xid)
        {
            var proof = page.Proof;
            var pid = transaction.Connection!.ProcessID;
            await RejectAsync(transaction, "signature", page with { Proof = proof with { Signature = new byte[32] } });
            await RejectAsync(transaction, "nonce", page with { Nonce = Guid.NewGuid() });
            await RejectAsync(transaction, "unsigned expiry change", page with { Proof = proof with { ExpiresMicroseconds = proof.ExpiresMicroseconds - 1 } });
            await RejectAsync(transaction, "unsigned request substitution", page with { Subject = other });
            await RejectAsync(transaction, "wrong backend", page, xid, pid + 1);
            await RejectAsync(transaction, "different xid epoch", page, xid ^ (1UL << 32), pid);
            await RejectAsync(transaction, "wrong job", page with
            {
                Proof = proof with { JobId = BackgroundJobId.From(Guid.CreateVersion7()) },
            }, xid, pid);
            await RejectAsync(transaction, "wrong attempt", page with
            {
                Proof = proof with { AttemptId = BackgroundJobAttemptId.From(Guid.CreateVersion7()) },
            }, xid, pid);
            await RejectAsync(transaction, "another pending self request", page with { Subject = other }, xid, pid);
            await RejectAsync(transaction, "expired proof", page with { Proof = proof with { ExpiresMicroseconds = 1 } }, xid, pid);
            await RejectAsync(transaction, "beyond deadline", page with
            {
                Proof = proof with { ExpiresMicroseconds = proof.ExpiresMicroseconds + 3_600_000_000L },
            }, xid, pid);
            await RejectAsync(transaction, "wrong organization announcement", page, organization: SchemaFixture.OrgA1);
            await RejectAsync(transaction, "tenant-wide GUC", page, widen: true);

            observation.Stage = "second app connection";
            await using var second = await DataExportTestKit.OpenAppAsync(appConnectionString);
            await using var independent = await second.BeginTransactionAsync();
            await ScopeAsync(second, independent, SchemaFixture.TenantA);
            await ExecuteAsync(second, independent, "SELECT set_config('app.scope', '', true)");
            second.ProcessID.Should().NotBe(pid);
            await RejectAsync(independent, "other connection with identical announcement", page);
            observation.Stage = "production first page";
        }

        private async Task CheckFinishAsync(NpgsqlTransaction transaction, WitnessPage page, ulong xid)
        {
            var pid = transaction.Connection!.ProcessID;
            await RejectAsync(transaction, "already consumed ordinal", _first!);
            await RejectAsync(transaction, "skipped ordinal", page with { Ordinal = page.Ordinal + 1 }, xid, pid);
            await RejectAsync(transaction, "changed cursor id", page with { Id = AuditEntryId.From(Guid.CreateVersion7()) }, xid, pid);
            await RejectAsync(transaction, "changed cursor timestamp", page with
            {
                Timestamp = page.Timestamp!.Value.AddTicks(TimeSpan.TicksPerMicrosecond),
            }, xid, pid);
            await RejectAsync(transaction, "changed finish flag", page with { Finish = false });

            // Exercise the real signed finish, then roll back just this probe so Audit can execute it itself.
            observation.Stage = "valid finish";
            await transaction.SaveAsync("witness_finish");
            (await ReadAsync(transaction, page)).Should().Be(1);
            await RejectAsync(transaction, "repeated finish", page);
            await RejectAsync(transaction, "restarted nonce after finish", _first!);
            await transaction.RollbackAsync("witness_finish");
            await transaction.ReleaseAsync("witness_finish");
            observation.Stage = "closed";
        }

        private async Task RejectAsync(NpgsqlTransaction transaction, string label, WitnessPage page,
            ulong? xid = null, int pid = 0, Guid? organization = null, bool widen = false)
        {
            observation.Stage = label;
            if (xid is { } transactionId)
            {
                var attempt = new SubjectExportAttempt(page.Proof.JobId, page.Proof.AttemptId, "{}", DateTimeOffset.UnixEpoch);
                page = page with
                {
                    Proof = signer.Sign(attempt, page.Subject, pid, transactionId, page.Nonce, page.Ordinal,
                        page.Timestamp, page.Id, page.Proof.ExpiresMicroseconds, page.Finish),
                };
            }

            try
            {
                var failure = await DataExportTestKit.RefuseAsync(transaction, async () =>
                {
                    if (organization.HasValue)
                        await ScopeAsync(transaction.Connection!, transaction, SchemaFixture.TenantA, organization);
                    if (widen)
                        await ExecuteAsync(transaction.Connection!, transaction, "SELECT set_config('app.scope','tenant',true)");
                    await ReadAsync(transaction, page);
                });
                failure.SqlState.Should().Be(PostgresErrorCodes.InsufficientPrivilege);
            }
            finally
            {
                if (xid.HasValue) CryptographicOperations.ZeroMemory(page.Proof.Signature);
            }
        }

        private static async Task<long> ReadAsync(NpgsqlTransaction transaction, WitnessPage page)
        {
            await using var command = new NpgsqlCommand("""
                SELECT count(*) FROM public.fn_audit_read_subject_export(
                    @job, @attempt, @request, @tenant, @organization, @nonce, @ordinal,
                    @after_time, @after_id, @expires_us, @finish, @signature)
                """, transaction.Connection!, transaction);
            command.Parameters.AddWithValue("job", page.Proof.JobId.Value);
            command.Parameters.AddWithValue("attempt", page.Proof.AttemptId.Value);
            command.Parameters.AddWithValue("request", page.Subject.RequestId);
            command.Parameters.AddWithValue("tenant", page.Subject.Group.TenantId.Value);
            command.Parameters.AddWithValue("organization", NpgsqlDbType.Uuid, (object?)page.Subject.Group.OrganizationId?.Value ?? DBNull.Value);
            command.Parameters.AddWithValue("nonce", page.Nonce);
            command.Parameters.AddWithValue("ordinal", page.Ordinal);
            command.Parameters.AddWithValue("after_time", NpgsqlDbType.TimestampTz, (object?)page.Timestamp ?? DBNull.Value);
            command.Parameters.AddWithValue("after_id", NpgsqlDbType.Uuid, (object?)page.Id?.Value ?? DBNull.Value);
            command.Parameters.AddWithValue("expires_us", page.Proof.ExpiresMicroseconds);
            command.Parameters.AddWithValue("finish", page.Finish);
            command.Parameters.AddWithValue("signature", NpgsqlDbType.Bytea, page.Proof.Signature);
            return (long)(await command.ExecuteScalarAsync())!;
        }

        public void Dispose()
        {
            if (_first is not null) CryptographicOperations.ZeroMemory(_first.Proof.Signature);
        }
    }
}
