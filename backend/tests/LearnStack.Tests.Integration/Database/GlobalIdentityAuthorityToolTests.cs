using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using FluentAssertions;
using Npgsql;
using Xunit;

namespace LearnStack.Tests.Integration.Database;

[Trait(RequiresDocker.Key, RequiresDocker.Value)]
[Collection(SharedSchema.Name)]
public sealed class GlobalIdentityAuthorityToolTests(SchemaFixture schema)
{
    private const string Authority = "019a1929-5450-7bbb-8df1-516e8e002501";
    private const string Issuer = "https://installer-proof.invalid/realms/learnstack";

    [Fact]
    public async Task Deployment_child_installs_once_verifies_repeat_and_refuses_rebind_or_app_credentials_without_values()
    {
        await using var database = await DisposableSchemaDatabase.CreateAsync(schema.Postgres);
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var otherKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await using var connection = (NpgsqlConnection)await PostgresFixture.OpenAsync(database.MigrationConnectionString);
        // The disposable schema has the API fixture key. An attempted rebind must
        // also roll back the new authority registration in this same deployment.
        var conflict = await RunAsync(database.MigrationConnectionString, Issuer, otherKey);
        conflict.Code.Should().Be(2);
        await using (var check = new NpgsqlCommand("SELECT count(*) FROM public.identity_authority", connection))
            (await check.ExecuteScalarAsync()).Should().Be(0L);
        await using (var reset = new NpgsqlCommand("TRUNCATE audit_export_private.signing_keys", connection))
            await reset.ExecuteNonQueryAsync();
        // Only this generated disposable database gets unsafe bind logging. No
        // key may be sent to a connection that has not passed the privacy gate.
        await schema.Postgres.ExecuteAsSuperuserAsync($"ALTER DATABASE {connection.Database} SET log_parameter_max_length = -1");
        var unsafeLogging = await RunAsync(database.MigrationConnectionString, Issuer, key);
        unsafeLogging.Code.Should().Be(2);
        await schema.Postgres.ExecuteAsSuperuserAsync($"ALTER DATABASE {connection.Database} RESET log_parameter_max_length");
        var absent = await RunAsync(database.MigrationConnectionString, Issuer, null);
        var invalid = await RunAsync(database.MigrationConnectionString, Issuer, key.TrimEnd('='));
        absent.Code.Should().Be(2);
        invalid.Code.Should().Be(2);
        var first = await RunAsync(database.MigrationConnectionString, Issuer, key);
        var repeat = await RunAsync(database.MigrationConnectionString, Issuer, key);
        first.Code.Should().Be(0);
        repeat.Code.Should().Be(0);
        var mismatch = await RunAsync(database.MigrationConnectionString,
            "https://private-issuer-canary.invalid/realms/learnstack", key);
        mismatch.Code.Should().Be(2);
        mismatch.Text.Should().NotContain("private-issuer-canary");
        var app = await RunAsync(database.AppConnectionString, Issuer, key);
        app.Code.Should().Be(2);
        var keyMismatch = await RunAsync(database.MigrationConnectionString, Issuer, otherKey);
        keyMismatch.Code.Should().Be(2);
        foreach (var result in new[] { conflict, unsafeLogging, absent, invalid, first, repeat, mismatch, app, keyMismatch })
        {
            result.Text.Should().NotContain(key.TrimEnd('=')).And.NotContain(otherKey);
            result.Text.Should().NotContain(database.MigrationConnectionString).And.NotContain(database.AppConnectionString);
            result.Text.Should().NotContain(Authority).And.NotContain(Issuer);
            result.Text.Length.Should().BeLessThan(1024);
        }
        await using (var check = new NpgsqlCommand("""
            SELECT key_bytes = @key FROM audit_export_private.signing_keys WHERE key_version = 1
            """, connection))
        {
            check.Parameters.AddWithValue("key", Convert.FromBase64String(key));
            (await check.ExecuteScalarAsync()).Should().Be(true);
        }
        await using var read = new NpgsqlCommand("SELECT authority_id::text, issuer FROM public.identity_authority WHERE id = 1", connection);
        await using var reader = await read.ExecuteReaderAsync();
        (await reader.ReadAsync()).Should().BeTrue();
        reader.GetString(0).Should().Be(Authority);
        reader.GetString(1).Should().Be(Issuer);
        (await reader.ReadAsync()).Should().BeFalse();
    }

    private static async Task<(int Code, string Text)> RunAsync(string connection, string issuer, string? witnessKey)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("exec");
        start.ArgumentList.Add("--runtimeconfig");
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "LearnStack.Tests.Integration.runtimeconfig.json"));
        start.ArgumentList.Add("--depsfile");
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "LearnStack.Tests.Integration.deps.json"));
        start.ArgumentList.Add(Assembly.Load("LearnStack.Tools.IdentityAuthorityInstaller").Location);
        start.Environment.Clear();
        foreach (var key in new[] { "PATH", "SystemRoot", "DOTNET_ROOT", "HOME" })
            if (Environment.GetEnvironmentVariable(key) is { } value) start.Environment[key] = value;
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["ConnectionStrings__Migration"] = connection;
        start.Environment["Identity__AuthorityId"] = Authority;
        start.Environment["Authentication__Tenant__Issuer"] = issuer;
        if (witnessKey is not null) start.Environment["DataExport__AuditWitnessKey"] = witnessKey;
        using var child = new Process { StartInfo = start };
        child.Start().Should().BeTrue();
        var output = child.StandardOutput.ReadToEndAsync();
        var errors = child.StandardError.ReadToEndAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try { await child.WaitForExitAsync(deadline.Token); }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
                await child.WaitForExitAsync(CancellationToken.None);
            }
        }
        return (child.ExitCode, await output + await errors);
    }
}
