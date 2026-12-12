using Microsoft.EntityFrameworkCore.Migrations;

namespace LearnStack.Modules.Identity.Infrastructure.Persistence;

/// <summary>
/// ADR-0111. The app sees one eligibility bit for the exact pending record. An unknown observation
/// returns NULL. Only a confirmed Closing or Closed User can cause an inactivity refusal.
/// </summary>
internal static class ClosureJobEligibilityDdl
{
    // The typed job owns the locks. A separate statement after waiting observes the winning commit.
    private const string Admission = """
        IF (session_user='learnstack_app' AND current_user='learnstack_migration'
            AND current_setting('transaction_isolation')='read committed'
            AND current_setting('transaction_read_only')='off'
            AND NULLIF(current_setting('app.scope',true),'') IS NULL
            AND NULLIF(current_setting('app.identity_authority_id',true),'') IS NULL
            AND NULLIF(current_setting('app.identity_subject_key',true),'') IS NULL) IS NOT TRUE
        THEN RETURN NULL; END IF;
        """;

    internal static void Install(MigrationBuilder migration)
    {
        ArgumentNullException.ThrowIfNull(migration);
        migration.Sql($"""
            CREATE FUNCTION public.fn_identity_invitation_prepare_allowed(p_invitation uuid,p_generation uuid,p_job uuid)
            RETURNS boolean LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog AS $prepare$
            BEGIN
                {Admission}
                RETURN (
                    SELECT CASE u.status WHEN 'Active' THEN true WHEN 'Closing' THEN false WHEN 'Closed' THEN false END
                    FROM public.invitations i JOIN public.users u ON u.id=i.inviter_user_id
                    WHERE i.id=p_invitation AND i.generation_id=p_generation AND i.current_delivery_job_id=p_job
                        AND i.status='Pending' AND u.deleted_at IS NULL AND u.deleted_by IS NULL
                        AND i.tenant_id::text=current_setting('app.tenant_id',true)
                        AND COALESCE(i.organization_id::text,'')=current_setting('app.organization_id',true));
            END $prepare$;
            ALTER FUNCTION public.fn_identity_invitation_prepare_allowed(uuid,uuid,uuid) OWNER TO learnstack_migration;
            REVOKE ALL ON FUNCTION public.fn_identity_invitation_prepare_allowed(uuid,uuid,uuid) FROM PUBLIC;
            GRANT EXECUTE ON FUNCTION public.fn_identity_invitation_prepare_allowed(uuid,uuid,uuid) TO learnstack_app;

            CREATE FUNCTION public.fn_identity_export_publish_allowed(p_request uuid)
            RETURNS boolean LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog AS $publish$
            BEGIN
                {Admission}
                RETURN (
                    SELECT CASE u.status WHEN 'Active' THEN true WHEN 'Closing' THEN false WHEN 'Closed' THEN false END
                    FROM public.data_subject_requests d JOIN public.users u ON u.id=d.subject_user_id
                    WHERE d.id=p_request AND d.kind='export' AND d.status='requested'
                        AND d.origin IN ('self','administrator') AND u.deleted_at IS NULL AND u.deleted_by IS NULL
                        AND d.tenant_id::text=current_setting('app.tenant_id',true)
                        AND COALESCE(d.organization_id::text,'')=current_setting('app.organization_id',true));
            END $publish$;
            ALTER FUNCTION public.fn_identity_export_publish_allowed(uuid) OWNER TO learnstack_migration;
            REVOKE ALL ON FUNCTION public.fn_identity_export_publish_allowed(uuid) FROM PUBLIC;
            GRANT EXECUTE ON FUNCTION public.fn_identity_export_publish_allowed(uuid) TO learnstack_app;
            """);
    }
}
