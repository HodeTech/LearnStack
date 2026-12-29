using Npgsql;

namespace LearnStack.Tests.Integration.Database;

/// <summary>
/// An isolated database for proofs that deliberately remove a control or reverse a
/// migration. Setup commits before a separate authenticated application connection
/// exercises the remaining controls; the shared schema and its grants stay intact.
/// </summary>
internal sealed class DisposableSchemaDatabase : IAsyncDisposable
{
    private readonly PostgresFixture _postgres;
    private readonly string _database;

    private DisposableSchemaDatabase(PostgresFixture postgres)
    {
        _postgres = postgres;
        // Generated here, never caller input. The closed alphabet makes this safe as
        // a PostgreSQL identifier, which CREATE/DROP DATABASE cannot parameterize.
        _database = "scope_proof_" + Guid.NewGuid().ToString("N");
        MigrationConnectionString = For(postgres.MigrationConnectionString);
        AppConnectionString = For(postgres.AppConnectionString);
        PlatformConnectionString = For(postgres.PlatformConnectionString);
        OutboxConnectionString = For(postgres.OutboxConnectionString);
        IdentityRebindConnectionString = For(postgres.IdentityRebindConnectionString);
    }

    public string MigrationConnectionString { get; }
    public string AppConnectionString { get; }
    public string PlatformConnectionString { get; }
    public string OutboxConnectionString { get; }
    public string IdentityRebindConnectionString { get; }

    internal static async Task<string> CreateTemplateAsync(PostgresFixture postgres)
    {
        var template = await CreateAsync(postgres, applyMigrations: false);
        try
        {
            // All connections to the template are unpooled. Seal it before
            // publishing its name so no case can seed or alter another's copy.
            await MigrationChains.ApplyAllAsync(template.MigrationConnectionString);
            await postgres.ExecuteAsSuperuserAsync($"ALTER DATABASE {template._database} ALLOW_CONNECTIONS false");
            return template._database;
        }
        catch
        {
            await template.DisposeAsync();
            throw;
        }
    }

    public static async Task<DisposableSchemaDatabase> CreateAsync(
        PostgresFixture postgres, bool applyMigrations = true)
    {
        var database = new DisposableSchemaDatabase(postgres);
        var template = applyMigrations ? await postgres.MigratedTemplateAsync() : "template1";
        await postgres.ExecuteAsSuperuserAsync(
            $"CREATE DATABASE {database._database} OWNER learnstack_migration TEMPLATE {template}");

        try
        {
            // CREATE DATABASE copies schema objects, but not database privileges.
            await postgres.InstallAuditExportOwnerAsync(database._database);
            return database;
        }
        catch
        {
            await database.DisposeAsync();
            throw;
        }
    }

    /// <summary>Starts an isolated historical Platform proof while retaining every other deployed chain.</summary>
    public static async Task<DisposableSchemaDatabase> CreateAtPlatformMigrationAsync(
        PostgresFixture postgres, string platformTargetMigration)
    {
        var database = await CreateAsync(postgres, applyMigrations: false);
        try
        {
            await MigrationChains.ApplyThroughPlatformMigrationAsync(database.MigrationConnectionString, platformTargetMigration);
            return database;
        }
        catch
        {
            await database.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync() =>
        await _postgres.ExecuteAsSuperuserAsync($"DROP DATABASE {_database} WITH (FORCE)");

    private string For(string connectionString) =>
        new NpgsqlConnectionStringBuilder(connectionString)
        {
            Database = _database,
            Pooling = false,
        }.ConnectionString;
}
