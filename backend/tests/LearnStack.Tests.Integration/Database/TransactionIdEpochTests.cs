using FluentAssertions;
using Npgsql;
using Xunit;

namespace LearnStack.Tests.Integration.Database;

[Trait(RequiresDocker.Key, RequiresDocker.Value)]
[Collection(SharedSchema.Name)]
public sealed class TransactionIdEpochTests(SchemaFixture fixture)
{
    [Fact]
    public async Task Installed_Identity_And_Tenancy_Guards_Use_An_Epoch_Safe_Cast()
    {
        await using var app = new NpgsqlConnection(fixture.Postgres.AppConnectionString);
        await app.OpenAsync();
        var functions = new[]
        {
            "public.fn_identity_complete_graph_guard()",
            "public.fn_identity_contextual_mutation_guard()",
            "public.fn_tenancy_administration_guard()",
        };

        foreach (var function in functions)
        {
            await using var definition = new NpgsqlCommand("SELECT pg_get_functiondef(@name::regprocedure)", app);
            definition.Parameters.AddWithValue("name", function);
            var sql = (string)(await definition.ExecuteScalarAsync())!;
            sql.Should().Contain("pg_current_xact_id()::xid").And.NotContain("pg_current_xact_id()::text::xid");
        }

        // This xid8 is normal transaction 4 in the next epoch.
        await using var cast = new NpgsqlCommand("SELECT '4294967300'::xid8::xid::text", app);
        (await cast.ExecuteScalarAsync()).Should().Be("4");
        cast.CommandText = "SELECT '4294967300'::xid8::text::xid";
        var refusal = await Assert.ThrowsAsync<PostgresException>(() => cast.ExecuteScalarAsync());
        refusal.SqlState.Should().Be(PostgresErrorCodes.NumericValueOutOfRange);
    }
}
