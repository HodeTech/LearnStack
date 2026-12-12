using Microsoft.EntityFrameworkCore.Migrations;

namespace LearnStack.Modules.Identity.Infrastructure.Persistence;

/// <summary>
/// Only the projection owner can ask Identity for a verified subject. The extra Membership read arm
/// sees a migration-owned receipt only between the verifier's INSERT and DELETE in the same transaction.
/// No context announcement is changed and the existing WITH CHECK remains in force.
/// </summary>
internal static class SubjectExportRequestDdl
{
    internal static void Install(MigrationBuilder migration)
    {
        ArgumentNullException.ThrowIfNull(migration);
        migration.Sql("""
            CREATE TABLE audit_export_private.membership_receipt (
                pid integer PRIMARY KEY, xid xid8 NOT NULL, tenant uuid NOT NULL, subject uuid NOT NULL);
            REVOKE ALL ON audit_export_private.membership_receipt FROM PUBLIC, learnstack_audit_export;

            CREATE FUNCTION audit_export_private.membership_allowed(target_tenant uuid, member_user uuid)
            RETURNS boolean LANGUAGE plpgsql STABLE SECURITY INVOKER SET search_path=pg_catalog AS $allowed$
            BEGIN
                IF current_user<>'learnstack_migration' OR session_user<>'learnstack_app' THEN RETURN false; END IF;
                RETURN EXISTS (SELECT FROM audit_export_private.membership_receipt r
                    WHERE r.pid=pg_backend_pid() AND r.xid=pg_current_xact_id_if_assigned()
                        AND r.tenant=target_tenant AND r.subject=member_user);
            END $allowed$;
            REVOKE ALL ON FUNCTION audit_export_private.membership_allowed(uuid,uuid) FROM PUBLIC;
            -- Expression initialization checks EXECUTE even on a skipped CASE. The app has no schema USAGE.
            GRANT EXECUTE ON FUNCTION audit_export_private.membership_allowed(uuid,uuid) TO learnstack_app;

            ALTER POLICY memberships_isolation ON public.memberships
                USING ((tenant_id=NULLIF(current_setting('app.tenant_id',true),'')::uuid
                    AND (organization_id IS NULL OR organization_id=NULLIF(current_setting('app.organization_id',true),'')::uuid
                        OR NULLIF(current_setting('app.scope',true),'')='tenant'))
                    OR (current_user='learnstack_migration' AND session_user='learnstack_identity_ingress'
                        AND status IN ('Active','Suspended') AND deleted_at IS NULL AND deleted_by IS NULL)
                    OR (current_user='learnstack_migration' AND status='Active' AND deleted_at IS NULL
                        AND EXISTS (SELECT FROM public.users u WHERE u.id=public.memberships.user_id
                            AND u.authority_id::text=NULLIF(current_setting('app.identity_authority_id',true),'')
                            AND encode(u.subject_key,'hex')=NULLIF(current_setting('app.identity_subject_key',true),'')
                            AND u.status='Active'))
                    OR (current_user='learnstack_migration' AND session_user='learnstack_app'
                        AND NULLIF(current_setting('app.tenant_id',true),'') IS NULL
                        AND NULLIF(current_setting('app.organization_id',true),'') IS NULL
                        AND NULLIF(current_setting('app.scope',true),'') IS NULL
                        AND NULLIF(current_setting('app.identity_authority_id',true),'') IS NULL
                        AND NULLIF(current_setting('app.identity_subject_key',true),'') IS NULL
                        AND current_setting('transaction_read_only')='on')
                    OR CASE WHEN current_user='learnstack_migration' AND session_user='learnstack_app'
                        THEN audit_export_private.membership_allowed(tenant_id,user_id) ELSE false END);
            """);
        migration.Sql("""
            CREATE FUNCTION public.fn_identity_verify_subject_export_request(p_request uuid, p_tenant uuid, p_org uuid)
            RETURNS TABLE(subject uuid, subject_key text, authority_id uuid, membership_ids text[], over_bound boolean)
            LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog AS $verify$
            BEGIN
                IF (session_user='learnstack_app' AND current_user='learnstack_migration'
                    AND current_setting('app.tenant_id',true)=p_tenant::text
                    AND current_setting('app.organization_id',true)=COALESCE(p_org::text,'')
                    AND current_setting('app.scope',true)=''
                    AND NULLIF(current_setting('app.identity_authority_id',true),'') IS NULL
                    AND NULLIF(current_setting('app.identity_subject_key',true),'') IS NULL
                    AND current_setting('transaction_isolation')='read committed'
                    AND current_setting('transaction_read_only')='off') IS NOT TRUE THEN
                    RAISE EXCEPTION 'Subject export refused.' USING ERRCODE='42501';
                END IF;
                SELECT u.id, encode(u.subject_key,'hex'), u.authority_id INTO subject,subject_key,authority_id
                FROM public.data_subject_requests d JOIN public.users u ON u.id=d.subject_user_id
                WHERE d.id=p_request AND d.tenant_id=p_tenant AND d.organization_id IS NOT DISTINCT FROM p_org
                    AND d.kind='export' AND d.origin='self' AND d.requester_user_id=d.subject_user_id
                    AND d.status='requested' AND u.status='Active' AND u.deleted_at IS NULL AND u.deleted_by IS NULL;
                IF NOT FOUND OR subject_key IS NULL OR authority_id IS NULL THEN
                    RAISE EXCEPTION 'Subject export refused.' USING ERRCODE='42501';
                END IF;
                INSERT INTO audit_export_private.membership_receipt
                    VALUES (pg_backend_pid(),pg_current_xact_id(),p_tenant,subject);
                SELECT ARRAY(SELECT m.id::text FROM public.memberships m
                    WHERE m.tenant_id=p_tenant AND m.user_id=subject ORDER BY m.id LIMIT 4097) INTO membership_ids;
                DELETE FROM audit_export_private.membership_receipt r
                    WHERE r.pid=pg_backend_pid() AND r.xid=pg_current_xact_id();
                over_bound := cardinality(membership_ids)>4096;
                IF over_bound THEN membership_ids := ARRAY[]::text[]; END IF;
                RETURN NEXT;
            END $verify$;
            ALTER FUNCTION public.fn_identity_verify_subject_export_request(uuid,uuid,uuid) OWNER TO learnstack_migration;
            REVOKE ALL ON FUNCTION public.fn_identity_verify_subject_export_request(uuid,uuid,uuid) FROM PUBLIC;
            GRANT EXECUTE ON FUNCTION public.fn_identity_verify_subject_export_request(uuid,uuid,uuid)
                TO learnstack_audit_export;
            """);
    }
}
