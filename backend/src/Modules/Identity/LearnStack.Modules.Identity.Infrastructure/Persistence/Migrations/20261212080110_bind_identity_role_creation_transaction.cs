using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations;

/// <summary>Preserves the same-transaction role witness across xid epochs.</summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261212080110_bind_identity_role_creation_transaction")]
public sealed class bind_identity_role_creation_transaction : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            ALTER TABLE public.roles ADD COLUMN creation_xact_id xid8;
            CREATE FUNCTION public.fn_identity_role_creation_xact() RETURNS trigger
                LANGUAGE plpgsql VOLATILE SECURITY INVOKER SET search_path=pg_catalog AS $guard$
            BEGIN
                IF TG_OP = 'INSERT' THEN
                    NEW.creation_xact_id := pg_current_xact_id();
                ELSIF NEW.creation_xact_id IS DISTINCT FROM OLD.creation_xact_id THEN
                    RAISE EXCEPTION 'Identity Role creation transaction cannot change.' USING ERRCODE='23514';
                END IF;
                RETURN NEW;
            END $guard$;
            REVOKE ALL ON FUNCTION public.fn_identity_role_creation_xact() FROM PUBLIC;
            CREATE TRIGGER tg_roles_creation_xact BEFORE INSERT OR UPDATE ON public.roles
                FOR EACH ROW EXECUTE FUNCTION public.fn_identity_role_creation_xact();

            DO $migration$
            DECLARE
                guard regprocedure;
                definition text;
                previous constant text := 'role.xmin = pg_current_xact_id()::text::xid';
                witness constant text := 'COALESCE(role.creation_xact_id = pg_current_xact_id(), false)';
            BEGIN
                FOREACH guard IN ARRAY ARRAY[
                    'public.fn_identity_complete_graph_guard()'::regprocedure,
                    'public.fn_identity_contextual_mutation_guard()'::regprocedure
                ] LOOP
                    definition := pg_get_functiondef(guard);
                    IF cardinality(string_to_array(definition, previous)) <> 2 THEN
                        RAISE EXCEPTION 'The installed Identity transaction witness differs from its expected definition.';
                    END IF;
                    EXECUTE replace(definition, previous, witness);
                END LOOP;
            END
            $migration$;
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Identity transaction witnesses require a reviewed forward migration.");
}
