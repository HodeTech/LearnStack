using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LearnStack.Modules.Tenancy.Infrastructure.Persistence.Migrations;

/// <summary>Preserves the same-transaction default organization witness across xid epochs.</summary>
[DbContext(typeof(TenancyDbContext))]
[Migration("20261212080110_bind_tenant_creation_transaction")]
public sealed class bind_tenant_creation_transaction : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $preflight$
            BEGIN
                IF NOT has_database_privilege(current_user, current_database(), 'TEMPORARY') THEN
                    RAISE EXCEPTION 'Reapply the database role bootstrap before migrating creation witnesses.';
                END IF;
            END $preflight$;

            CREATE FUNCTION public.fn_tenancy_capture_tenant_creation() RETURNS trigger
                LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog AS $guard$
            BEGIN
                IF TG_RELID <> 'public.tenants'::regclass OR TG_OP <> 'INSERT' THEN
                    RAISE EXCEPTION 'Tenant creation witness source refused.' USING ERRCODE='23514';
                END IF;
                IF to_regclass('pg_temp.ls_tenant_creations') IS NULL THEN
                    CREATE TEMP TABLE pg_temp.ls_tenant_creations
                        (id uuid PRIMARY KEY, xact_id xid8 NOT NULL) ON COMMIT DROP;
                ELSIF NOT EXISTS (SELECT 1 FROM pg_class WHERE oid=to_regclass('pg_temp.ls_tenant_creations')
                    AND relowner=current_user::regrole AND relnamespace=pg_my_temp_schema()
                    AND relpersistence='t' AND relkind='r') THEN
                    RAISE EXCEPTION 'Tenant creation witness storage refused.' USING ERRCODE='23514';
                END IF;
                INSERT INTO pg_temp.ls_tenant_creations (id, xact_id) VALUES (NEW.id, pg_current_xact_id());
                RETURN NEW;
            END $guard$;
            REVOKE ALL ON FUNCTION public.fn_tenancy_capture_tenant_creation() FROM PUBLIC;
            CREATE TRIGGER tg_tenants_a_capture_creation AFTER INSERT ON public.tenants
                FOR EACH ROW EXECUTE FUNCTION public.fn_tenancy_capture_tenant_creation();

            CREATE FUNCTION public.fn_tenancy_tenant_created_in_xact(target uuid) RETURNS boolean
                LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog AS $guard$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_class WHERE oid=to_regclass('pg_temp.ls_tenant_creations')
                    AND relowner=current_user::regrole AND relnamespace=pg_my_temp_schema()
                    AND relpersistence='t' AND relkind='r') THEN
                    RETURN false;
                END IF;
                RETURN EXISTS (SELECT 1 FROM pg_temp.ls_tenant_creations
                    WHERE id=target AND xact_id=pg_current_xact_id());
            END $guard$;
            REVOKE ALL ON FUNCTION public.fn_tenancy_tenant_created_in_xact(uuid) FROM PUBLIC;
            GRANT EXECUTE ON FUNCTION public.fn_tenancy_tenant_created_in_xact(uuid) TO learnstack_app;
            GRANT EXECUTE ON FUNCTION public.fn_tenancy_tenant_created_in_xact(uuid) TO learnstack_platform;
            """);
        TenancyRetainedDefaultDdl.BindTenantCreation(migrationBuilder);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Tenancy transaction witnesses require a reviewed forward migration.");
}
