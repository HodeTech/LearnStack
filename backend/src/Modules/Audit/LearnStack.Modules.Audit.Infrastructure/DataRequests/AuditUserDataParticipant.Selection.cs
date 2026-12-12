using System.Security.Cryptography;
using LearnStack.SharedKernel.Audit;
using LearnStack.SharedKernel.DataProtection;
using Npgsql;
using NpgsqlTypes;

namespace LearnStack.Modules.Audit.Infrastructure.DataRequests;

public sealed partial class AuditUserDataParticipant
{
    private const string SubjectExportSql = """
        SELECT * FROM public.fn_audit_read_subject_export(
            @job, @attempt, @request, @tenant, @organization, @nonce, @ordinal,
            @after_time, @after_id, @expires_us, @finish, @signature)
        """;

    private sealed class Selection(UserDataSubject subject)
    {
        public IReadOnlySet<Guid> Aliases { get; } = Own(subject);
        public (DateTime Timestamp, AuditEntryId Id)? Cursor { get; set; }
        public long Included { get; set; }
        public bool OverBound { get; set; }
        public UserDataExportAppend Stop { get; set; } = UserDataExportAppend.Appended;
    }

    private async Task<long?> ExportGroupAsync(UserDataSubject subject, IUserDataExportWriter writer, Selection selection,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            await using var command = Command(PageSql, subject);
            command.Parameters.AddWithValue("after_timestamp", NpgsqlDbType.TimestampTz, selection.Cursor?.Timestamp ?? FirstPageTimestamp);
            command.Parameters.AddWithValue("after_id", selection.Cursor?.Id.Value ?? FirstPageId);
            command.Parameters.AddWithValue("page", Page);
            var rows = await ExecuteAsync(token => ReadPageAsync(command, subject, writer, selection, token), cancellationToken)
                .ConfigureAwait(false);
            if (selection.Stop == UserDataExportAppend.SectionCapReached)
            {
                await using var count = Command(CountSql, subject);
                return (long)(await ExecuteAsync(token => count.ExecuteScalarAsync(token), cancellationToken).ConfigureAwait(false))!;
            }

            if (rows < Page || selection.Stop != UserDataExportAppend.Appended)
            {
                return null;
            }
        }
    }

    private async Task<long?> ExportSelfAsync(UserDataSubject subject, IUserDataExportWriter writer, Selection selection,
        CancellationToken cancellationToken)
    {
        var issuer = witness ?? throw new InvalidOperationException("A self export requires the admitted job's witness.");
        var nonce = Guid.NewGuid();
        var ordinal = 0;
        while (true)
        {
            var rows = await ExecuteAsync(token => ReadSubjectAsync(finish: false,
                command => ReadPageAsync(command, subject, writer, selection, token), token), cancellationToken).ConfigureAwait(false);
            ordinal++;
            if (rows < Page || selection.Stop != UserDataExportAppend.Appended)
            {
                // Even an empty, over-bound or capped export must close its sequence before publication.
                return await ExecuteAsync(token => ReadSubjectAsync(finish: true,
                    command => ReadFinishAsync(command, selection.OverBound, token), token), cancellationToken).ConfigureAwait(false);
            }
        }

        async Task<T> ReadSubjectAsync<T>(bool finish, Func<NpgsqlCommand, Task<T>> read, CancellationToken token)
        {
            var proof = await issuer.SignAsync(subject, nonce, ordinal, selection.Cursor?.Timestamp, selection.Cursor?.Id,
                finish, token).ConfigureAwait(false);
            try
            {
                await using var command = new NpgsqlCommand(SubjectExportSql, (NpgsqlConnection)unit.Connection,
                    (NpgsqlTransaction)unit.Transaction!)
                {
                    CommandTimeout = (int)StatementBudget.TotalSeconds,
                };
                command.Parameters.AddWithValue("job", proof.JobId.Value);
                command.Parameters.AddWithValue("attempt", proof.AttemptId.Value);
                command.Parameters.AddWithValue("request", subject.RequestId);
                command.Parameters.AddWithValue("tenant", subject.Group.TenantId.Value);
                command.Parameters.AddWithValue("organization", NpgsqlDbType.Uuid, (object?)subject.Group.OrganizationId?.Value ?? DBNull.Value);
                command.Parameters.AddWithValue("nonce", nonce);
                command.Parameters.AddWithValue("ordinal", ordinal);
                command.Parameters.AddWithValue("after_time", NpgsqlDbType.TimestampTz, (object?)selection.Cursor?.Timestamp ?? DBNull.Value);
                command.Parameters.AddWithValue("after_id", NpgsqlDbType.Uuid, (object?)selection.Cursor?.Id.Value ?? DBNull.Value);
                command.Parameters.AddWithValue("expires_us", proof.ExpiresMicroseconds);
                command.Parameters.AddWithValue("finish", finish);
                command.Parameters.AddWithValue("signature", NpgsqlDbType.Bytea, proof.Signature);
                return await read(command).ConfigureAwait(false);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(proof.Signature);
            }
        }
    }

    private static async Task<long?> ReadFinishAsync(NpgsqlCommand command, bool overBound, CancellationToken token)
    {
        await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
        if (!await reader.ReadAsync(token).ConfigureAwait(false) || !reader.IsDBNull(0) || reader.GetBoolean(15) != overBound
            || reader.IsDBNull(16) != overBound)
        {
            throw new InvalidOperationException("Audit export sequence did not close.");
        }

        long? total = overBound ? null : reader.GetInt64(16);
        if (await reader.ReadAsync(token).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Unexpected audit export sequence result.");
        }

        return total;
    }

    private static async Task<int> ReadPageAsync(NpgsqlCommand command, UserDataSubject subject, IUserDataExportWriter writer,
        Selection selection, CancellationToken token)
    {
        var self = subject.Origin == DataRequestOrigin.Self;
        var rows = 0;
        await using var reader = await command.ExecuteReaderAsync(System.Data.CommandBehavior.SequentialAccess, token)
            .ConfigureAwait(false);
        while (await reader.ReadAsync(token).ConfigureAwait(false))
        {
            if (self && reader.IsDBNull(0))
            {
                if (selection.Cursor is not null || !reader.GetBoolean(15) || !reader.IsDBNull(16)
                    || await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    throw new InvalidOperationException("Unexpected audit membership census result.");
                }

                selection.OverBound = true;
                return 0;
            }

            var id = AuditEntryId.From(reader.GetGuid(0));
            var timestamp = DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc);
            selection.Cursor = (timestamp, id);
            if (++rows > Page)
            {
                throw new InvalidOperationException("Audit export page exceeded its bound.");
            }

            // The next signed cursor is the last retrieved row, even when a record refused midway through
            // the page ends disclosure. Drain only the keys of the remaining rows.
            if (selection.Stop != UserDataExportAppend.Appended)
            {
                continue;
            }

            var row = new AuditRow(id, timestamp, reader.GetString(2), reader.GetString(3), reader.GetString(4),
                Text(reader, 5), Text(reader, 6), reader.IsDBNull(7) ? null : reader.GetGuid(7), Text(reader, 8),
                Text(reader, 9), Text(reader, 10), Text(reader, 11), Text(reader, 12),
                self && reader.GetBoolean(13), self && reader.GetBoolean(14));
            selection.Stop = await UserDataExportRecord.AppendAsync(writer, Collection,
                json => WriteRecord(json, row, subject, selection.Aliases), token).ConfigureAwait(false);
            if (selection.Stop == UserDataExportAppend.Appended)
            {
                selection.Included++;
            }
        }

        return rows;
    }
}
