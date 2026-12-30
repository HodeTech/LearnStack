using FluentAssertions;
using Npgsql;
using Xunit;

namespace LearnStack.Tests.Integration.Database;

public sealed partial class TenancySchemaTests
{
    // Pin the reviewed grants as well as the write attempts. Revoking a grant
    // must not silently remove the corresponding positive-control case.
    private static readonly (string Table, bool Reassign, bool Delete)[] ForeignWriteCases =
    [
        ("tenants", true, false),
        ("organizations", true, true),
        ("tenant_domains", true, true),
        ("tenant_locales", true, true),
        ("tenant_settings", true, true),
        ("tenant_feature_flags", true, true),
        ("platform_entitlement_cache", true, false),
        ("platform_host_to_tenant", true, true),
        ("idempotency_keys", true, false),
        ("tenant_content_types", true, true),
        ("tenant_level_taxonomies", true, true),
        ("tenant_level_taxonomy_items", true, true),
        ("customization_generations", true, false),
        ("tenant_custom_field_defs", true, false),
        ("courses", true, false),
        ("lessons", true, false),
        ("memberships", true, false),
        ("membership_profiles", true, false),
        ("roles", true, false),
        ("invitations", true, false),
        ("federation_connections", true, false),
        ("membership_role_assignments", false, true),
        ("role_permission_grants", false, true),
        ("data_export_chunks", false, true),
    ];

    public static TheoryData<string, bool, bool> ForeignWriteRights()
    {
        var cases = new TheoryData<string, bool, bool>();
        foreach (var (table, reassign, delete) in ForeignWriteCases) cases.Add(table, reassign, delete);
        return cases;
    }

    [Fact]
    public async Task Every_application_grant_to_reassign_or_delete_tenant_rows_has_a_foreign_write_case()
    {
        await using var app = (NpgsqlConnection)await PostgresFixture.OpenAsync(_schema.Postgres.AppConnectionString);
        await SchemaQueries.AssertApplicationRoleAsync(app);
        await using var command = new NpgsqlCommand("""
            SELECT c.relname, has_column_privilege(current_user, c.oid, a.attnum, 'UPDATE'),
                   has_table_privilege(current_user, c.oid, 'DELETE')
            FROM pg_class c JOIN pg_attribute a ON a.attrelid=c.oid
            WHERE c.relnamespace='public'::regnamespace AND c.relkind IN ('r','p')
                AND a.attname=CASE WHEN c.relname='tenants' THEN 'id' ELSE 'tenant_id' END
                AND NOT a.attisdropped
            """, app);
        await using var rows = await command.ExecuteReaderAsync();
        var granted = new List<(string Table, bool Reassign, bool Delete)>();
        while (await rows.ReadAsync())
        {
            if (rows.GetBoolean(1) || rows.GetBoolean(2))
                granted.Add((rows.GetString(0), rows.GetBoolean(1), rows.GetBoolean(2)));
        }
        granted.Should().NotBeEmpty().And.BeEquivalentTo(ForeignWriteCases);
    }

    [Theory]
    [MemberData(nameof(ForeignWriteRights))]
    public async Task Foreign_rows_cannot_be_reassigned_or_deleted(string table, bool canReassign, bool canDelete)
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
            if (canReassign)
            {
                await using var update = new NpgsqlCommand(
                    $"UPDATE public.{table} SET {tenantColumn}=@tenant{predicate}", app, transaction);
                update.Parameters.AddWithValue("tenant", tenant);
                update.Parameters.AddWithValue("foreign", SchemaFixture.TenantB);
                (await update.ExecuteNonQueryAsync()).Should().Be(0);
            }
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
