using FluentAssertions;
using Npgsql;
using Xunit;
using static LearnStack.Tests.Integration.Database.IdentityMembershipFixture;

namespace LearnStack.Tests.Integration.Database;

[Trait(RequiresDocker.Key, RequiresDocker.Value)]
[Collection(SharedSchema.Name)]
public sealed class CreationTransactionWitnessTests(SchemaFixture fixture)
{
    [Theory]
    [InlineData("fn_identity_complete_graph_guard", "fn_identity_role_created_in_xact", "fn_identity_capture_role_creation")]
    [InlineData("fn_identity_contextual_mutation_guard", "fn_identity_role_created_in_xact", "fn_identity_capture_role_creation")]
    [InlineData("fn_tenancy_administration_guard", "fn_tenancy_tenant_created_in_xact", "fn_tenancy_capture_tenant_creation")]
    public async Task Creation_witnesses_are_private_to_the_current_transaction(string guard, string verifier, string capture)
    {
        await using var app = new NpgsqlConnection(fixture.Postgres.AppConnectionString);
        await app.OpenAsync();
        await SchemaQueries.AssertApplicationRoleAsync(app);
        var sql = await ScalarAsync<string>(app, null, "SELECT pg_get_functiondef(@name::regprocedure)", ("name", "public." + guard + "()"));
        sql.Should().Contain("public." + verifier + "(").And.NotContain(".xmin");
        (await ScalarAsync<bool>(app, null, """
            SELECT NOT has_database_privilege(current_database(), 'TEMPORARY')
               AND NOT has_database_privilege('learnstack_platform', current_database(), 'TEMPORARY')
               AND has_database_privilege('learnstack_migration', current_database(), 'TEMPORARY')
               AND NOT has_function_privilege(@capture::regprocedure, 'EXECUTE')
               AND has_function_privilege(@verifier::regprocedure, 'EXECUTE')
               AND NOT has_function_privilege('learnstack_outbox_admin', @verifier::regprocedure, 'EXECUTE')
               AND NOT EXISTS (SELECT 1 FROM pg_attribute
                   WHERE attrelid IN ('public.roles'::regclass,'public.tenants'::regclass)
                   AND attname = 'creation_xact_id' AND NOT attisdropped)
            """, ("capture", "public." + capture + "()"), ("verifier", "public." + verifier + "(uuid)"))).Should().BeTrue();
    }

    [Fact]
    public async Task Identical_low_bits_in_another_epoch_do_not_match_either_receipt()
    {
        // Only this isolated owner fixture can supply an artificial epoch. Exercise the installed
        // verifiers as the application and check the exact-full-ID positive control in the same call.
        await using var database = await DisposableSchemaDatabase.CreateAsync(fixture.Postgres);
        await using (var owner = new NpgsqlConnection(database.MigrationConnectionString))
        {
            await owner.OpenAsync();
            await ExecuteAsync(owner, null, """
                CREATE FUNCTION public.seed_epoch_controls(fresh uuid, prior uuid) RETURNS boolean
                    LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $probe$
                DECLARE
                    actual xid8 := pg_current_xact_id();
                    other_epoch xid8 := (actual::text::bigint # 4294967296::bigint)::text::xid8;
                BEGIN
                    CREATE TEMP TABLE pg_temp.ls_role_creations (id uuid, xact_id xid8) ON COMMIT DROP;
                    CREATE TEMP TABLE pg_temp.ls_tenant_creations (id uuid, xact_id xid8) ON COMMIT DROP;
                    INSERT INTO pg_temp.ls_role_creations VALUES (fresh, actual), (prior, other_epoch);
                    INSERT INTO pg_temp.ls_tenant_creations VALUES (fresh, actual), (prior, other_epoch);
                    RETURN actual <> other_epoch AND actual::xid = other_epoch::xid;
                END $probe$;
                REVOKE ALL ON FUNCTION public.seed_epoch_controls(uuid,uuid) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION public.seed_epoch_controls(uuid,uuid) TO learnstack_app;
                """);
        }

        await using var app = new NpgsqlConnection(database.AppConnectionString);
        await app.OpenAsync();
        await SchemaQueries.AssertApplicationRoleAsync(app);
        await using var transaction = await app.BeginTransactionAsync();
        var fresh = Guid.CreateVersion7();
        var prior = Guid.CreateVersion7();
        (await ScalarAsync<bool>(app, transaction, "SELECT public.seed_epoch_controls(@fresh,@prior)",
            ("fresh", fresh), ("prior", prior))).Should().BeTrue();
        (await ScalarAsync<bool>(app, transaction, """
            SELECT public.fn_identity_role_created_in_xact(@fresh) AND public.fn_tenancy_tenant_created_in_xact(@fresh)
               AND NOT public.fn_identity_role_created_in_xact(@prior) AND NOT public.fn_tenancy_tenant_created_in_xact(@prior)
            """, ("fresh", fresh), ("prior", prior))).Should().BeTrue();
    }

    [Fact]
    public async Task Caller_owned_temporary_relations_never_establish_initiality()
    {
        // This isolated database deliberately keeps PostgreSQL's PUBLIC temporary privilege.
        await using var database = await DisposableSchemaDatabase.CreateAsync(fixture.Postgres);
        await using var app = new NpgsqlConnection(database.AppConnectionString);
        await app.OpenAsync();
        await using var transaction = await app.BeginTransactionAsync();
        var id = Guid.CreateVersion7();
        await ExecuteAsync(app, transaction, """
            CREATE TEMP TABLE ls_role_creations (id uuid, xact_id xid8);
            CREATE TEMP TABLE ls_tenant_creations (id uuid, xact_id xid8);
            INSERT INTO ls_role_creations VALUES (@id, pg_current_xact_id());
            INSERT INTO ls_tenant_creations VALUES (@id, pg_current_xact_id());
            """, ("id", id));
        (await ScalarAsync<bool>(app, transaction, """
            SELECT public.fn_identity_role_created_in_xact(@id) OR public.fn_tenancy_tenant_created_in_xact(@id)
            """, ("id", id))).Should().BeFalse();
    }
}
