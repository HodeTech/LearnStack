-- ADR-0109. The administrator installs this fixed entry point without giving the
-- migration login membership of the projection role or CREATE on the database.
-- The private, invoker-only implementation arrives with the Identity migration.
BEGIN;
DO $bootstrap$
BEGIN
    IF EXISTS (SELECT FROM pg_extension e WHERE e.extname='pgcrypto'
               AND (e.extnamespace IS DISTINCT FROM to_regnamespace('audit_export_crypto')
                    OR e.extowner<>current_user::regrole))
        OR EXISTS (SELECT FROM pg_namespace n WHERE
            (n.nspname='audit_export_crypto' AND n.nspowner<>current_user::regrole)
            OR (n.nspname='audit_export_private' AND n.nspowner<>'learnstack_migration'::regrole)) THEN
        RAISE EXCEPTION 'Audit export requires administrator-owned pgcrypto in audit_export_crypto and migration-owned audit_export_private. Verify the existing installation before retrying.'
            USING ERRCODE='55000';
    END IF;
    EXECUTE format('GRANT TEMPORARY ON DATABASE %I TO learnstack_audit_export', current_database());
END $bootstrap$;
CREATE SCHEMA IF NOT EXISTS audit_export_private AUTHORIZATION learnstack_migration;
CREATE SCHEMA IF NOT EXISTS audit_export_crypto;
CREATE EXTENSION IF NOT EXISTS pgcrypto WITH SCHEMA audit_export_crypto;
REVOKE ALL ON SCHEMA audit_export_private, audit_export_crypto FROM PUBLIC;
REVOKE ALL ON SCHEMA public, audit_export_private, audit_export_crypto FROM learnstack_audit_export;
GRANT USAGE ON SCHEMA public, audit_export_private, audit_export_crypto TO learnstack_audit_export;
REVOKE EXECUTE ON ALL FUNCTIONS IN SCHEMA audit_export_crypto FROM PUBLIC;
GRANT EXECUTE ON FUNCTION audit_export_crypto.hmac(bytea,bytea,text) TO learnstack_audit_export;

CREATE OR REPLACE FUNCTION public.fn_audit_read_subject_export(
    p_job uuid, p_attempt uuid, p_request uuid, p_tenant uuid, p_org uuid, p_nonce uuid,
    p_ordinal integer, p_after timestamptz, p_after_id uuid, p_expires bigint, p_finish boolean, p_mac bytea)
RETURNS TABLE(row_id uuid, at_time timestamptz, module_name text, operation_name text, result_code text,
    entity_kind text, entity_key text, actor uuid, address text, agent text, old_state jsonb,
    new_state jsonb, delta jsonb, is_sentinel boolean, is_own_membership boolean, over_bound boolean, total_count bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog AS $entry$
BEGIN
    IF session_user <> 'learnstack_app' OR current_user <> 'learnstack_audit_export' THEN
        RAISE EXCEPTION 'Subject export refused.' USING ERRCODE='42501';
    END IF;
    RETURN QUERY SELECT * FROM audit_export_private.read_page(
        p_job, p_attempt, p_request, p_tenant, p_org, p_nonce, p_ordinal, p_after, p_after_id, p_expires, p_finish, p_mac);
END $entry$;
ALTER FUNCTION public.fn_audit_read_subject_export(uuid,uuid,uuid,uuid,uuid,uuid,integer,timestamptz,uuid,bigint,boolean,bytea)
    OWNER TO learnstack_audit_export;
REVOKE ALL ON FUNCTION public.fn_audit_read_subject_export(uuid,uuid,uuid,uuid,uuid,uuid,integer,timestamptz,uuid,bigint,boolean,bytea)
    FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.fn_audit_read_subject_export(uuid,uuid,uuid,uuid,uuid,uuid,integer,timestamptz,uuid,bigint,boolean,bytea)
    TO learnstack_app;
COMMIT;
