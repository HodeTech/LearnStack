using System.Security.Cryptography;
using LearnStack.Infrastructure.DataProtection;
using LearnStack.Infrastructure.Email;
using LearnStack.Modules.Identity.Infrastructure.Bindings;
using LearnStack.SharedKernel.Identifiers;
using Npgsql;

namespace LearnStack.Tools.IdentityAuthorityInstaller;

/// <summary>Deployment-only installation; receives migration credentials through the process environment, never argv.</summary>
internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length != 0) return Refuse();
        try
        {
            var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Migration");
            var authorityText = Environment.GetEnvironmentVariable("Identity__AuthorityId");
            var issuer = Environment.GetEnvironmentVariable("Authentication__Tenant__Issuer");
            if (string.IsNullOrWhiteSpace(connectionString)
                || !Guid.TryParseExact(authorityText, "D", out var authorityId) || authorityId == Guid.Empty
                || issuer is null
                || new NpgsqlConnectionStringBuilder(connectionString).Username != "learnstack_migration") return Refuse();
            var registration = new IdentityAuthorityRegistration(IdentityAuthorityId.From(authorityId), issuer);
            var witnessKey = AuditWitnessKey.Decode(Environment.GetEnvironmentVariable("DataExport__AuditWitnessKey"));
            try
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await InstallAsync(connectionString, registration, witnessKey, deadline.Token);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(witnessKey);
            }
            Console.WriteLine("identity-authority: installed or verified the registration and Audit witness key.");
            return 0;
        }
#pragma warning disable CA1031 // The deployment CLI emits fixed diagnostics, never provider/credential exception payloads.
        catch (Exception)
#pragma warning restore CA1031
        {
            return Refuse();
        }
    }

    private static async Task InstallAsync(string connectionString, IdentityAuthorityRegistration registration,
        byte[] witnessKey, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var privacy = new NpgsqlCommand(InvitationEmailDatabasePrivacy.QualificationSql + """

            AND session_user = 'learnstack_migration' AND current_user = session_user
            """, connection, transaction))
            if (await privacy.ExecuteScalarAsync(cancellationToken) is not true)
                throw new InvalidOperationException("Deployment connection qualification refused.");

        await IdentityAuthorityDeploymentInstaller.InstallInTransactionAsync(transaction, registration, cancellationToken);
        await using (var insert = new NpgsqlCommand("""
            INSERT INTO audit_export_private.signing_keys (key_version, key_bytes)
            VALUES (@version, @key) ON CONFLICT (key_version) DO NOTHING
            """, connection, transaction))
        {
            insert.Parameters.AddWithValue("version", AuditWitnessKey.Version);
            insert.Parameters.AddWithValue("key", witnessKey);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }
        // Compare inside PostgreSQL. An existing key never leaves its private table.
        await using var verify = new NpgsqlCommand("""
            SELECT key_bytes = @key FROM audit_export_private.signing_keys
            WHERE key_version = @version FOR SHARE
            """, connection, transaction);
        verify.Parameters.AddWithValue("version", AuditWitnessKey.Version);
        verify.Parameters.AddWithValue("key", witnessKey);
        if (await verify.ExecuteScalarAsync(cancellationToken) is not true)
            throw new InvalidOperationException("Audit witness key verification refused.");
        await transaction.CommitAsync(cancellationToken);
    }

    private static int Refuse()
    {
        Console.Error.WriteLine("identity-authority: installation refused. Verify migration role, PostgreSQL diagnostic privacy, stable Identity__AuthorityId, exact Authentication__Tenant__Issuer and DataExport__AuditWitnessKey. Existing registrations and keys are never overwritten.");
        return 2;
    }
}
