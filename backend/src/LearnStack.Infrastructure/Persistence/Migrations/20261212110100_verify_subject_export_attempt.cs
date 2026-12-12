using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LearnStack.Infrastructure.Persistence.Migrations;

/// <summary>
/// ADR-0109. Audit can test a single confirmed transactional job without receiving SELECT on job storage.
/// Both tables keep FORCE RLS under the original business transaction's exact announcement.
/// </summary>
[DbContext(typeof(PlatformDbContext))]
[Migration("20261212110100_verify_subject_export_attempt")]
public sealed class verify_subject_export_attempt : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE FUNCTION public.fn_jobs_verify_subject_export_attempt(
                job_id_arg uuid, attempt_id_arg uuid, request_id_arg uuid, tenant_id_arg uuid,
                organization_id_arg uuid, expires_us bigint)
            RETURNS boolean
            LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path = pg_catalog
            AS $verify$
                SELECT EXISTS (
                    SELECT 1
                    FROM public.background_jobs j
                    JOIN public.background_job_attempts a
                      ON a.id = j.current_attempt_id AND a.job_id = j.id AND a.tenant_id = j.tenant_id
                     AND a.organization_id IS NOT DISTINCT FROM j.organization_id
                    WHERE session_user = 'learnstack_app'
                      AND current_setting('app.tenant_id', true) = tenant_id_arg::text
                      AND current_setting('app.organization_id', true) = COALESCE(organization_id_arg::text, '')
                      AND current_setting('app.scope', true) = ''
                      AND j.id = job_id_arg AND j.tenant_id = tenant_id_arg
                      AND j.organization_id IS NOT DISTINCT FROM organization_id_arg
                      AND j.definition_key = CASE WHEN organization_id_arg IS NULL
                            THEN 'identity.data_export_tenant.v1' ELSE 'identity.data_export_organization.v1' END
                      AND j.profile = 'transactional' AND j.queue = 'transactional' AND j.capacity_group IS NULL
                      AND uuid_extract_version(request_id_arg) = 7
                      AND j.parameters = ('{"RequestId":"' || request_id_arg::text || '"}')
                      AND j.phase = 'executing' AND j.ownership_kind = 'execution'
                      AND j.processed_at IS NULL AND j.dead_lettered_at IS NULL
                      AND j.quarantine_reason IS NULL AND j.terminal_reason IS NULL
                      AND a.id = attempt_id_arg AND a.stage = 'normal' AND a.ordinal = j.normal_attempts
                      AND a.admission_token = j.ownership_token AND a.deadline = j.attempt_deadline
                      AND a.admitted_at <= clock_timestamp() AND a.no_start_at IS NULL
                      AND a.execute_intent_at IS NULL AND a.outcome IS NULL
                      AND expires_us <= extract(epoch FROM j.ownership_until) * 1000000
                      AND expires_us <= extract(epoch FROM a.deadline) * 1000000
                      AND expires_us > extract(epoch FROM clock_timestamp()) * 1000000
                );
            $verify$;
            ALTER FUNCTION public.fn_jobs_verify_subject_export_attempt(uuid, uuid, uuid, uuid, uuid, bigint)
                OWNER TO learnstack_migration;
            REVOKE ALL ON FUNCTION public.fn_jobs_verify_subject_export_attempt(uuid, uuid, uuid, uuid, uuid, bigint)
                FROM PUBLIC, learnstack_app, learnstack_platform, learnstack_outbox_admin;
            GRANT EXECUTE ON FUNCTION public.fn_jobs_verify_subject_export_attempt(uuid, uuid, uuid, uuid, uuid, bigint)
                TO learnstack_audit_export;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("The subject export attempt verifier requires a reviewed forward migration.");
}
