using FluentAssertions;
using Npgsql;
using Xunit;

namespace LearnStack.Tests.Integration.Database;

public sealed partial class TenancySchemaTests
{
    [Theory]
    [InlineData("tenants", false)]
    [InlineData("organizations", true)]
    [InlineData("tenant_domains", true)]
    [InlineData("tenant_locales", true)]
    [InlineData("tenant_settings", true)]
    [InlineData("tenant_feature_flags", true)]
    [InlineData("platform_entitlement_cache", false)]
    [InlineData("platform_host_to_tenant", true)]
    [InlineData("idempotency_keys", false)]
    [InlineData("tenant_content_types", true)]
    [InlineData("tenant_level_taxonomies", true)]
    [InlineData("tenant_level_taxonomy_items", true)]
    [InlineData("customization_generations", false)]
    [InlineData("tenant_custom_field_defs", false)]
    public async Task Foreign_rows_cannot_be_reassigned_or_deleted(string table, bool canDelete)
    {
        // Only the fixed table names above enter SQL. Read B's actual rows on
        // the same transaction, so a write cannot hide behind rollback or MVCC.
        var tenantColumn = table == "tenants" ? "id" : "tenant_id";
        await using var app = (NpgsqlConnection)await PostgresFixture.OpenAsync(_schema.Postgres.AppConnectionString);
        await SchemaQueries.AssertApplicationRoleAsync(app);
        await using var transaction = await app.BeginTransactionAsync();
        await SchemaQueries.SetSettingAsync(app, transaction, "app.resolving_host", SchemaFixture.HostB);
        var before = await ReadForeignRowsAsync();
        before.Should().NotBeEmpty();

        await AssertNoWritesAsync(SchemaFixture.TenantA, $" WHERE {tenantColumn}=@foreign");
        // Reading a column in WHERE also applies the SELECT policy, which
        // could mask a broken command-specific USING predicate. Ask again
        // with no SELECT dependency and a tenant that owns no rows at all.
        await AssertNoWritesAsync(Guid.CreateVersion7(), "");
        (await ReadForeignRowsAsync()).Should().Equal(before);

        async Task AssertNoWritesAsync(Guid tenant, string predicate)
        {
            await SchemaQueries.SetTenantAsync(app, transaction, tenant);
            await using var update = new NpgsqlCommand(
                $"UPDATE public.{table} SET {tenantColumn}=@tenant{predicate}", app, transaction);
            update.Parameters.AddWithValue("tenant", tenant);
            update.Parameters.AddWithValue("foreign", SchemaFixture.TenantB);
            (await update.ExecuteNonQueryAsync()).Should().Be(0);
            if (!canDelete) return;
            await using var delete = new NpgsqlCommand($"DELETE FROM public.{table}{predicate}", app, transaction);
            delete.Parameters.AddWithValue("foreign", SchemaFixture.TenantB);
            (await delete.ExecuteNonQueryAsync()).Should().Be(0);
        }

        async Task<List<string>> ReadForeignRowsAsync()
        {
            await SchemaQueries.SetTenantAsync(app, transaction, SchemaFixture.TenantB);
            await using var command = new NpgsqlCommand(
                $"SELECT to_jsonb(t)::text FROM public.{table} t WHERE {tenantColumn}=@foreign ORDER BY 1", app, transaction);
            command.Parameters.AddWithValue("foreign", SchemaFixture.TenantB);
            var rows = new List<string>();
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) rows.Add(reader.GetString(0));
            return rows;
        }
    }
}
