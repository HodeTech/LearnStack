using System.Data.Common;
using DotNet.Testcontainers.Configurations;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace LearnStack.Tests.Integration.Database;

/// <summary>
/// The trait that partitions this assembly between CI's two backend jobs.
/// </summary>
/// <remarks>
/// <para>
/// <c>LearnStack.Tests.Integration</c> holds two kinds of test. The
/// <c>WebApplicationFactory</c> HTTP tests need no Docker and run in the
/// <c>backend</c> job with everything else. Anything carrying this trait needs a
/// real Docker socket and runs in one of the two Docker execution jobs.
/// </para>
/// <para>
/// <b>The two filters are exact complements.</b> `backend` runs
/// <c>--filter "Requires!=Docker"</c>. The integration aggregate requires both
/// Docker partitions: <c>NativeCrashProof=true</c> and its complement. Together
/// they cover <c>Requires=Docker</c>, so every test runs exactly once.
/// No count is written here on purpose: one was, and it
/// went stale in the same commit that added a test.
/// </para>
/// <para>
/// The value is a constant because a mistyped one lands in the <b>wrong</b> job,
/// <b>silently</b>. <c>Requires!=Docker</c> matches every test whose value differs
/// — including <c>Requires=Dockerr</c> — so a mis-traited Docker test runs in
/// <c>backend</c>; and both jobs run on <c>ubuntu-latest</c>, which carries a
/// Docker socket natively, so it starts its container and passes. Nothing goes
/// red; the Docker suite just stops being where the Docker tests live. One
/// constant removes the typo, and
/// <c>Every_Database_Test_Carries_The_Docker_Trait</c> removes the omission.
/// </para>
/// </remarks>
internal static class RequiresDocker
{
    public const string Key = "Requires";
    public const string Value = "Docker";
}

/// <summary>
/// ADR-0062's native proof partition. The architecture census restricts this
/// trait to the two complete proof classes; CI checks actual discovered case IDs.
/// </summary>
internal static class NativeCrashProof
{
    public const string Key = "NativeCrashProof";
    public const string Value = "true";
}

/// <summary>
/// A real PostgreSQL 18 with LearnStack's four-role model provisioned, shared by
/// every test that needs a database.
/// </summary>
/// <remarks>
/// <para>
/// <b>Postgres only.</b> Not Valkey, not Kafka — nothing the backend runs calls
/// either, and both sit behind the gated compose profile
/// (<see href="../../../../docs/decisions/0035-demand-gated-infrastructure.md">ADR-0035</see>).
/// A fixture that started them would make every data test pay for containers no
/// assertion touches.
/// </para>
/// <para>
/// <b>The four roles are the point.</b> The container's own superuser owns
/// nothing LearnStack uses: <see cref="MigrationConnectionString"/> owns every
/// table and <see cref="AppConnectionString"/> is what tests connect as. A test
/// that connected as the owner — or as either <c>BYPASSRLS</c> role — would pass
/// against policies that constrain nothing, which is the failure mode
/// <see href="../../../../docs/decisions/0003-tenant-isolation-defense-in-depth.md">ADR-0003
/// Amendment 3</see> names by hand. That is why this fixture exposes four
/// connection strings and not one.
/// </para>
/// <para>
/// The roles are created by the same SQL the compose stack runs, read from
/// <c>infra/compose/postgres-init/02-create-roles.sql</c> rather than restated
/// here — a second copy is a second thing to keep true, and the copy is what
/// would drift. It is executed through <c>psql</c> inside the container because
/// the script uses psql client directives (<c>\getenv</c>, <c>\gexec</c>) that a
/// Npgsql command cannot interpret.
/// </para>
/// </remarks>
public sealed class PostgresFixture : IAsyncLifetime
{
    private const string Database = "learnstack";
    private const string MigrationPassword = "migration-test";
    private const string AppPassword = "app-test";
    private const string PlatformPassword = "platform-test";
    private const string OutboxPassword = "outbox-test";
    private const string IngressPassword = "ingress-test";
    private const string RebindPassword = "rebind-test";
    private const string ContainerScriptPath = "/tmp/02-create-roles.sql";

    // Pinned to the tag infra/compose/dev.yml runs. A fixture on a different major would
    // test a database no deployment uses.
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18.4-alpine")
        .WithDatabase(Database)
        // Qualification can hold the supported job application (128) and
        // privileged (160) source boundaries together, plus fixture observers.
        .WithCommand("-c", "max_connections=300", "-c", "log_error_verbosity=terse",
            "-c", "log_min_error_statement=panic", "-c", "log_statement=none",
            "-c", "log_min_duration_statement=-1", "-c", "log_min_duration_sample=-1",
            "-c", "log_transaction_sample_rate=0", "-c", "log_parameter_max_length=0",
            "-c", "log_parameter_max_length_on_error=0")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .WithEnvironment("LEARNSTACK_MIGRATION_PW", MigrationPassword)
        .WithEnvironment("LEARNSTACK_APP_PW", AppPassword)
        .WithEnvironment("LEARNSTACK_PLATFORM_PW", PlatformPassword)
        .WithEnvironment("LEARNSTACK_OUTBOX_PW", OutboxPassword)
        .WithEnvironment("LEARNSTACK_IDENTITY_INGRESS_PW", IngressPassword)
        .WithEnvironment("LEARNSTACK_IDENTITY_REBIND_PW", RebindPassword)
        // Keep concurrent publishers in one allocator address family, including identity fixtures.
        .WithCreateParameterModifier(parameters => ContainerLoopbackPorts.Configure(parameters, "5432/tcp"))
        .Build();

    // Each container owns its own template until teardown. Role-only and
    // historical migration proofs never request it.
    private readonly Lazy<Task<string>> _migratedTemplate;

    public PostgresFixture() =>
        _migratedTemplate = new(() => DisposableSchemaDatabase.CreateTemplateAsync(this));

    internal Task<string> MigratedTemplateAsync() => _migratedTemplate.Value;

    /// <summary>Owns every table. `dotnet ef database update` and nothing else.</summary>
    public string MigrationConnectionString => For("learnstack_migration", MigrationPassword);

    /// <summary>What a test connects as. <c>NOBYPASSRLS</c>.</summary>
    public string AppConnectionString => For("learnstack_app", AppPassword);

    /// <summary><c>BYPASSRLS</c>; only <c>PlatformAdminScope</c>'s equivalent.</summary>
    public string PlatformConnectionString => For("learnstack_platform", PlatformPassword);

    /// <summary><c>BYPASSRLS</c>; only the outbox dispatcher's equivalent.</summary>
    public string OutboxConnectionString => For("learnstack_outbox_admin", OutboxPassword);

    public string IdentityIngressConnectionString => For("learnstack_identity_ingress", IngressPassword);

    /// <summary><c>NOBYPASSRLS</c>; only the offline issuer-rebind tool's equivalent (ADR-0104).</summary>
    public string IdentityRebindConnectionString => For("learnstack_identity_rebind", RebindPassword);

    // An owned auxiliary fixture may attach this database to its disposable Docker network.
    internal string ContainerId => _container.Id;

    internal async Task<bool> PublishedPortsAreLoopbackAsync()
    {
        using var docker = TestcontainersSettings.OS.DockerEndpointAuthConfig.GetDockerClientBuilder(Guid.NewGuid()).Build();
        var actual = await docker.Containers.InspectContainerAsync(_container.Id);
        return ContainerLoopbackPorts.IsExclusive(actual, "5432/tcp");
    }


    public async Task InitializeAsync()
    {
        try
        {
            await _container.StartAsync();
            if (!await PublishedPortsAreLoopbackAsync())
                throw new InvalidOperationException("Application fixture published port is not exclusively loopback.");
            await BootstrapAsync(_container, CancellationToken.None);
        }
        catch
        {
            await _container.DisposeAsync();
            throw;
        }
    }

    // The independent native supervisor database needs exactly the same
    // administrator bootstrap before it can run the full migration inventory.
    // Keep the scripts in separate psql sessions, as in the Compose entry point.
    internal static async Task BootstrapAsync(PostgreSqlContainer container, CancellationToken token,
        Action<string>? reportStage = null)
    {
        await RunAsync("postgres_role", RepositoryPath.RolesScript(), ContainerScriptPath);
        await RunAsync("postgres_audit_export", RepositoryPath.AuditExportScript(), "/tmp/03-audit-export.sql");

        async Task RunAsync(string stage, string source, string destination)
        {
            reportStage?.Invoke(stage + "_script_read");
            var script = await File.ReadAllBytesAsync(source, token);
            reportStage?.Invoke(stage + "_script_copy");
            await container.CopyAsync(script, destination, ct: token);
            reportStage?.Invoke(stage + "_exec");
            var result = await container.ExecAsync(
                ["psql", "-v", "ON_ERROR_STOP=1", "-U", "postgres", "-d", Database, "-f", destination], token);
            if (result.ExitCode == 0) return;

            // Provider output may include fixture material. Expose only the
            // fixed setup stage and the documented psql exit categories.
            var suffix = result.ExitCode switch { 1 => "_exit_1", 2 => "_exit_2", 3 => "_exit_3", _ => "_exit_other" };
            reportStage?.Invoke(stage + suffix);
            throw new InvalidOperationException("PostgreSQL bootstrap failed at " + stage + suffix);
        }
    }

    internal async Task InstallAuditExportOwnerAsync(string database) =>
        await ExecuteAsSuperuserAsync(await File.ReadAllTextAsync(RepositoryPath.AuditExportScript()), database);

    public async Task DisposeAsync() => await _container.DisposeAsync();

    internal async Task<bool> ServerLogContainsSyntheticCanaryAsync(string canary)
    {
        if (!canary.StartsWith("smtp-proof-", StringComparison.Ordinal)) throw new ArgumentException("Synthetic canary required.");
        var output = await _container.GetLogsAsync();
        return output.Stdout.Contains(canary, StringComparison.Ordinal) || output.Stderr.Contains(canary, StringComparison.Ordinal);
    }


    // A positive LOCK acknowledgement, followed by caller-controlled release.
    // The superuser connection stays private and the task joins actual rollback/disposal.
    internal async Task HoldRoleCatalogLockAsync(TaskCompletionSource<int> acquired, Task release)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var connectionString = new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Pooling = false,
            Enlist = false,
            Timeout = 30,
            CommandTimeout = 30,
            CancellationTimeout = 2000,
        }.ConnectionString;
        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(deadline.Token);
            await using var transaction = await connection.BeginTransactionAsync(deadline.Token);
            await using (var command = new NpgsqlCommand(
                "LOCK TABLE pg_catalog.pg_authid IN ACCESS EXCLUSIVE MODE", connection, transaction))
                await command.ExecuteNonQueryAsync(deadline.Token);
            acquired.TrySetResult(connection.ProcessID);
            await release.WaitAsync(deadline.Token);
        }
        catch (Exception exception) when (exception is NpgsqlException or OperationCanceledException)
        {
            var failure = new InvalidOperationException("Role-catalog lock control failed.");
            acquired.TrySetException(failure);
            throw failure;
        }
    }

    // Outage qualification creates its own local fixture. Never call these on
    // SchemaFixture.Postgres: pausing that shared container would affect other proofs.
    internal Task PauseOwnedServerAsync(CancellationToken cancellationToken = default) =>
        _container.PauseAsync(cancellationToken);

    internal Task UnpauseOwnedServerAsync(CancellationToken cancellationToken = default) =>
        _container.UnpauseAsync(cancellationToken);

    /// <summary>
    /// Runs the roles script a second time against the already-provisioned
    /// cluster, so a test can assert that a re-run is a no-op rather than an error.
    /// </summary>
    public Task<DotNet.Testcontainers.Containers.ExecResult> RunRolesScriptAgainAsync() =>
        _container.ExecAsync(
        [
            "psql", "-v", "ON_ERROR_STOP=1", "-U", "postgres", "-d", Database,
            "-f", ContainerScriptPath,
        ]);

    /// <summary>
    /// Runs one statement as the container's superuser.
    /// </summary>
    /// <remarks>
    /// For the few assertions that need to change the cluster itself rather than
    /// its data — <c>ALTER ROLE … BYPASSRLS</c> is the case — which none of the
    /// four LearnStack roles may do: <c>learnstack_migration</c> owns tables, not
    /// roles, and PostgreSQL requires <c>CREATEROLE</c> plus <c>ADMIN OPTION</c>.
    /// Every caller reverts what it did in a <c>finally</c>: the cluster is shared,
    /// and an isolation suite running against a bypass role is vacuous.
    /// </remarks>
    /// <param name="sql">The statement batch.</param>
    /// <param name="database">A database other than the container's own, for an object that belongs to one database.</param>
    public async Task ExecuteAsSuperuserAsync(string sql, string? database = null)
    {
        const int timeoutSeconds = 30;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        var connectionString = new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = database ?? new NpgsqlConnectionStringBuilder(_container.GetConnectionString()).Database,
            // This helper retains the container superuser privately. Every call
            // owns a physical connection, outside any caller's ambient transaction.
            Pooling = false,
            Enlist = false,
            Timeout = timeoutSeconds,
            CommandTimeout = timeoutSeconds,
            CancellationTimeout = 2000,
        }.ConnectionString;
        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(deadline.Token);
            // Keep each caller's SQL intact, including its existing statement batch.
            // Do not start a transaction: CREATE/DROP DATABASE must remain legal.
            await using var command = new NpgsqlCommand(sql, connection)
            {
                CommandTimeout = timeoutSeconds,
            };
            await command.ExecuteNonQueryAsync(deadline.Token);
        }
        catch (PostgresException exception)
        {
            // Provider-role setup contains a generated password. Never include
            // SQL, connection strings or provider error text in the test receipt.
            throw new InvalidOperationException($"Superuser statement failed (SQLSTATE {exception.SqlState}).");
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            throw new InvalidOperationException("Superuser statement exceeded its execution budget.");
        }
        catch (NpgsqlException)
        {
            throw new InvalidOperationException("Superuser statement connection failed.");
        }
    }

    /// <summary>Opens a connection as the given role and returns it open.</summary>
    public static async Task<DbConnection> OpenAsync(
        string connectionString, CancellationToken cancellationToken = default)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private string For(string role, string password) =>
        $"Host={_container.Hostname};Port={_container.GetMappedPublicPort(5432)};"
        + $"Database={Database};Username={role};Password={password};"
        // The fixture's roles are created per container, so pooling across
        // connection strings is safe — but Include Error Detail turns a policy
        // rejection into a message that names the constraint, which is the
        // difference between a useful failure and "23514".
        + "Include Error Detail=true";
}

/// <summary>
/// Locates repository files from a test host whose working directory is
/// <c>bin/Debug/net10.0</c>.
/// </summary>
/// <remarks>
/// <para>
/// A relative path resolves against that directory, where nothing exists — the
/// query silently yields nothing and the assertion over it passes. Walking up to
/// a marker is the only form that fails loudly when it is wrong.
/// </para>
/// <para>
/// <c>LearnStack.Tests.Architecture</c> has its own <c>RepositoryPaths</c> doing
/// the same walk. This is a deliberate duplicate rather than a shared helper: the
/// two assemblies reference nothing in common, and a shared test-utility project
/// referenced by both would be a fourth test project to justify against
/// <see href="../../../../docs/standards/06-testing.md">Standards 06</see>'s three.
/// Both markers are files that only exist at the root.
/// </para>
/// </remarks>
internal static class RepositoryPath
{
    public static string AuditExportScript() =>
        Path.Combine(Root(), "infra", "compose", "postgres-init", "03-audit-export.sql");

    public static string RolesScript() =>
        Path.Combine(Root(), "infra", "compose", "postgres-init", "02-create-roles.sql");

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        // Two markers, because either alone is reachable in a layout that is not
        // the repository: a published output can carry a stray CLAUDE.md, and a
        // git worktree of a submodule can carry a .git file. Both together, at the
        // same level, are the root.
        while (directory is not null
               && !(File.Exists(Path.Combine(directory.FullName, "CLAUDE.md"))
                    && Directory.Exists(Path.Combine(directory.FullName, "infra", "compose"))))
        {
            directory = directory.Parent;
        }

        return directory?.FullName
            ?? throw new InvalidOperationException(
                $"Repository root not found above {AppContext.BaseDirectory}. "
                + "This fixture reads infra/compose/postgres-init/02-create-roles.sql "
                + "from the working tree; it cannot run from a published layout.");
    }
}
