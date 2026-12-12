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
            sql.Should().Contain("creation_xact_id").And.Contain("pg_current_xact_id()").And.NotContain(".xmin");
        }

        await using var check = new NpgsqlCommand("""
            SELECT '4294967300'::xid8::xid = '4'::xid8::xid
               AND '4294967300'::xid8 <> '4'::xid8
            """, app);
        (await check.ExecuteScalarAsync()).Should().Be(true, "the native short cast loses the epoch while the stored full xid preserves it");
    }
}
