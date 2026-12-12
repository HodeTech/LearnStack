using FluentAssertions;
using Npgsql;
using Xunit;

namespace LearnStack.Tests.Integration.Database;

public sealed partial class GlobalIdentitySchemaTests
{
    [Fact]
    public async Task Audit_bootstrap_preserves_an_existing_crypto_installation_and_refuses_an_incompatible_namespace()
    {
        await using var isolated = await DisposableSchemaDatabase.CreateAsync(fixture.Postgres, applyMigrations: false);
        var database = new NpgsqlConnectionStringBuilder(isolated.MigrationConnectionString).Database!;
        await fixture.Postgres.InstallAuditExportOwnerAsync(database);
        await fixture.Postgres.ExecuteAsSuperuserAsync("CREATE SCHEMA other_crypto; ALTER EXTENSION pgcrypto SET SCHEMA other_crypto;", database);
        var install = () => fixture.Postgres.InstallAuditExportOwnerAsync(database);
        await install.Should().ThrowAsync<InvalidOperationException>().WithMessage("Superuser statement failed (SQLSTATE 55000).");
        await using var owner = (NpgsqlConnection)await PostgresFixture.OpenAsync(isolated.MigrationConnectionString);
        (await ScalarAsync<bool>(owner, null, """
            SELECT extnamespace='other_crypto'::regnamespace FROM pg_extension WHERE extname='pgcrypto'
            """)).Should().BeTrue("bootstrap must not move or recreate an independently managed extension");
        await fixture.Postgres.ExecuteAsSuperuserAsync("ALTER EXTENSION pgcrypto SET SCHEMA audit_export_crypto;", database);
        await install();
    }

    [Fact]
    public async Task Only_the_confined_projection_owner_can_read_the_verifier_key_and_subject_columns()
    {
        await using var owner = (NpgsqlConnection)await PostgresFixture.OpenAsync(fixture.Postgres.MigrationConnectionString);
        (await ScalarAsync<bool>(owner, null, """
            SELECT NOT (rolcanlogin OR rolinherit OR rolbypassrls OR rolsuper OR rolcreaterole OR rolcreatedb OR rolreplication)
                AND NOT EXISTS (SELECT FROM pg_auth_members m WHERE r.oid IN (m.roleid,m.member))
                AND NOT EXISTS (SELECT FROM pg_namespace n WHERE has_schema_privilege(r.oid,n.oid,'CREATE'))
                AND has_database_privilege(r.oid,current_database(),'TEMPORARY')
                AND NOT has_database_privilege(r.oid,current_database(),'CREATE')
                AND has_schema_privilege(r.oid,'audit_export_private','USAGE')
                AND has_schema_privilege(r.oid,'audit_export_crypto','USAGE')
                AND (SELECT bool_and(relrowsecurity AND relforcerowsecurity) AND count(*)=2
                    FROM pg_class WHERE oid IN ('public.audit_log'::regclass,'public.memberships'::regclass))
            FROM pg_roles r WHERE rolname='learnstack_audit_export'
            """)).Should().BeTrue();

        const string relations = """
            SELECT COALESCE(array_agg(n.nspname || '.' || c.relname ORDER BY n.nspname,c.relname),ARRAY[]::text[])
            FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
            WHERE n.nspname IN ('public','audit_export_private') AND c.relkind IN ('r','p','v','m','f')
                AND (has_any_column_privilege('learnstack_audit_export',c.oid,'SELECT,INSERT,UPDATE,REFERENCES')
                    OR has_table_privilege('learnstack_audit_export',c.oid,'DELETE,TRUNCATE,TRIGGER,MAINTAIN'))
            """;
        (await ScalarAsync<string[]>(owner, null, relations)).Should().Equal("audit_export_private.signing_keys", "public.audit_log");
        (await ScalarAsync<string[]>(owner, null, """
            SELECT array_agg(attname::text ORDER BY attname) FROM pg_attribute
            WHERE attrelid='public.audit_log'::regclass AND attnum>0 AND NOT attisdropped
                AND has_column_privilege('learnstack_audit_export',attrelid,attnum,'SELECT')
            """)).Should().BeEquivalentTo("id", "timestamp", "tenant_id", "organization_id", "actor_user_id",
                "module", "operation", "operation_type", "operation_class", "entity_type", "entity_id", "outcome",
                "ip_address", "user_agent", "before_state", "after_state", "changes", "metadata", "identity_creation_subject_key");
        (await ScalarAsync<bool>(owner, null, """
            SELECT NOT EXISTS (SELECT FROM pg_class c WHERE c.oid IN
                ('audit_export_private.signing_keys'::regclass,'public.audit_log'::regclass)
                AND (has_any_column_privilege('learnstack_audit_export',c.oid,'INSERT,UPDATE,REFERENCES')
                    OR has_table_privilege('learnstack_audit_export',c.oid,'DELETE,TRUNCATE,TRIGGER,MAINTAIN')))
                AND NOT EXISTS (SELECT FROM pg_roles r WHERE r.rolname IN
                    ('learnstack_app','learnstack_platform','learnstack_outbox_admin','learnstack_identity_rebind',
                     'learnstack_identity_ingress')
                    AND (has_schema_privilege(r.oid,'audit_export_private','USAGE,CREATE')
                        OR has_schema_privilege(r.oid,'audit_export_crypto','USAGE,CREATE')
                        OR has_any_column_privilege(r.oid,'audit_export_private.signing_keys','SELECT,INSERT,UPDATE')))
            """)).Should().BeTrue();
        (await ScalarAsync<string[]>(owner, null, """
            SELECT array_agg(p.oid::regprocedure::text) FROM pg_proc p
            WHERE p.pronamespace='audit_export_crypto'::regnamespace
                AND has_function_privilege('learnstack_audit_export',p.oid,'EXECUTE')
            """)).Should().Equal("audit_export_crypto.hmac(bytea,bytea,text)");

        // A planted column grant must be visible even though the projection still has no table-wide SELECT.
        await using var transaction = await owner.BeginTransactionAsync();
        await ExecuteAsync(owner, transaction, "GRANT SELECT (id) ON public.users TO learnstack_audit_export");
        (await ScalarAsync<string[]>(owner, transaction, relations)).Should().Contain("public.users");
        await transaction.RollbackAsync();
        (await ScalarAsync<string[]>(owner, null, relations)).Should().NotContain("public.users");
    }
}
