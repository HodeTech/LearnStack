using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LearnStack.Modules.Tenancy.Infrastructure.Persistence.Migrations;

/// <summary>Preserves the same-transaction default organization witness across xid epochs.</summary>
[DbContext(typeof(TenancyDbContext))]
[Migration("20261212080110_bind_tenant_creation_transaction")]
public sealed class bind_tenant_creation_transaction : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            ALTER TABLE public.tenants ADD COLUMN creation_xact_id xid8;
            CREATE FUNCTION public.fn_tenancy_creation_xact() RETURNS trigger
                LANGUAGE plpgsql VOLATILE SECURITY INVOKER SET search_path=pg_catalog AS $guard$
            BEGIN
                IF TG_OP = 'INSERT' THEN
                    NEW.creation_xact_id := pg_current_xact_id();
                ELSIF NEW.creation_xact_id IS DISTINCT FROM OLD.creation_xact_id THEN
                    RAISE EXCEPTION 'Tenant creation transaction cannot change.' USING ERRCODE='23514';
                END IF;
                RETURN NEW;
            END $guard$;
            REVOKE ALL ON FUNCTION public.fn_tenancy_creation_xact() FROM PUBLIC;
            CREATE TRIGGER tg_tenants_creation_xact BEFORE INSERT OR UPDATE ON public.tenants
                FOR EACH ROW EXECUTE FUNCTION public.fn_tenancy_creation_xact();

            DO $migration$
            DECLARE
                definition text := pg_get_functiondef('public.fn_tenancy_administration_guard()'::regprocedure);
                previous constant text := 'tenant.xmin=pg_current_xact_id()::text::xid';
                witness constant text := 'tenant.creation_xact_id=pg_current_xact_id()';
            BEGIN
                IF cardinality(string_to_array(definition, previous)) <> 2 THEN
                    RAISE EXCEPTION 'The installed Tenancy transaction witness differs from its expected definition.';
                END IF;
                EXECUTE replace(definition, previous, witness);
            END
            $migration$;
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Tenancy transaction witnesses require a reviewed forward migration.");
}
