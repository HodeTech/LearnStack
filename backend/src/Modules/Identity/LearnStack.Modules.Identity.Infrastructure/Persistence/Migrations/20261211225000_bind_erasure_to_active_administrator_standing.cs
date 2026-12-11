using LearnStack.Modules.Identity.Domain;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations;

/// <summary>Confines the erasure eligibility read to the same administrator standing as the graph guard.</summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261211225000_bind_erasure_to_active_administrator_standing")]
public sealed class bind_erasure_to_active_administrator_standing : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql($$"""
            CREATE FUNCTION public.fn_data_request_administrator_standing(target_tenant uuid, subject uuid)
                RETURNS TABLE(subject_eligible boolean, other_eligible boolean)
                LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog
            AS $$
            BEGIN
                IF session_user <> 'learnstack_app'
                    OR NULLIF(current_setting('app.organization_id', true), '') IS NOT NULL
                    OR public.fn_identity_lock_held('user', subject, true) IS NOT TRUE THEN
                    RAISE EXCEPTION 'Data request administrator standing requires the subject fence and tenant scope.'
                        USING ERRCODE = 'P0301';
                END IF;
                PERFORM public.fn_identity_assert_tenant_fence(target_tenant, false);
                RETURN QUERY
                    SELECT COALESCE(bool_or(member.user_id = subject), false),
                        COALESCE(bool_or(member.user_id <> subject), false)
                    FROM public.memberships AS member
                    JOIN public.membership_role_assignments AS assignment
                      ON assignment.tenant_id = member.tenant_id AND assignment.membership_id = member.id
                    JOIN public.roles AS role ON role.tenant_id = assignment.tenant_id AND role.id = assignment.role_id
                    JOIN public.users AS person ON person.id = member.user_id
                    WHERE member.tenant_id = target_tenant AND member.organization_id IS NULL
                      AND member.status = 'Active' AND member.deleted_at IS NULL AND member.deleted_by IS NULL
                      AND role.built_in_key = 'TenantAdmin' AND role.permission_scope = 'Tenant'
                      AND role.deleted_at IS NULL AND role.deleted_by IS NULL
                      AND person.status = 'Active' AND person.deleted_at IS NULL AND person.deleted_by IS NULL
                      AND NOT EXISTS (SELECT 1 FROM (VALUES {{IdentityFoundationManifest.Version1.KernelSqlValues}}) AS kernel(scope,permission_key)
                        WHERE NOT EXISTS (SELECT 1 FROM public.role_permission_grants AS grant_row
                            WHERE grant_row.tenant_id = role.tenant_id AND grant_row.role_id = role.id
                              AND grant_row.permission_scope = kernel.scope AND grant_row.permission_key = kernel.permission_key));
            END;
            $$;
            ALTER FUNCTION public.fn_data_request_administrator_standing(uuid, uuid) OWNER TO learnstack_migration;
            REVOKE ALL ON FUNCTION public.fn_data_request_administrator_standing(uuid, uuid) FROM PUBLIC;
            GRANT EXECUTE ON FUNCTION public.fn_data_request_administrator_standing(uuid, uuid) TO learnstack_app;
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Erasure administrator standing requires a reviewed forward migration.");
}
