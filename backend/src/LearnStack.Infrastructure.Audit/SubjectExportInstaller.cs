using Microsoft.EntityFrameworkCore.Migrations;

namespace LearnStack.Infrastructure.Audit;

/// <summary>
/// The single Audit read policy retains the application and creation arms. The projection role can only
/// use the verified subject arm. Neither the application nor this invoker can switch roles or bypass RLS.
/// </summary>
public static class SubjectExportInstaller
{
    public static void Install(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(Access);
        migrationBuilder.Sql(SubjectExportPage.Sql);
    }

    private const string Access = """
        CREATE TABLE audit_export_private.signing_keys (
            key_version integer PRIMARY KEY CHECK (key_version=1),
            key_bytes bytea NOT NULL CHECK (octet_length(key_bytes)=32));
        REVOKE ALL ON audit_export_private.signing_keys FROM PUBLIC;
        GRANT SELECT ON audit_export_private.signing_keys TO learnstack_audit_export;
        GRANT SELECT (id,"timestamp",tenant_id,organization_id,module,operation,operation_type,operation_class,
            outcome,entity_type,entity_id,actor_user_id,ip_address,user_agent,before_state,after_state,changes,metadata,identity_creation_subject_key)
            ON public.audit_log TO learnstack_audit_export;

        CREATE FUNCTION audit_export_private.row_allowed(
            p_tenant uuid, p_org uuid, p_actor uuid, p_kind text, p_entity text, p_module text, p_operation text,
            p_type text, p_class text, p_result text, p_metadata jsonb)
        RETURNS boolean LANGUAGE plpgsql STABLE SECURITY INVOKER SET search_path=pg_catalog AS $allowed$
        BEGIN
            IF current_user<>'learnstack_audit_export' OR session_user<>'learnstack_app' THEN RETURN false; END IF;
            RETURN EXISTS (
                SELECT 1 FROM pg_temp.ls_audit_export_sequence s
                WHERE s.active AND s.pid=pg_backend_pid() AND s.xid=pg_current_xact_id_if_assigned()
                AND ((p_tenant=s.tenant AND (p_actor=s.person OR (p_kind='User' AND p_entity=s.person::text)
                    OR (p_kind='Membership' AND p_entity=ANY(s.members))))
                    OR (p_tenant='00000000-0000-7000-8000-000000000002'::uuid AND p_org IS NULL
                        AND p_module='identity' AND p_operation='identity.user.create'
                        AND p_type='SecurityEvent' AND p_class='Must' AND p_kind='User'
                        AND (p_result IN ('failed','indeterminate') OR (p_result='success' AND p_entity=s.person::text))
                        AND p_metadata->>'identity_source' IN ('identity-bootstrap','identity-seed-adoption')
                        AND p_metadata->>'identity_subject_key'=s.binding
                        AND p_metadata->>'identity_authority_id'=s.authority::text)));
        END $allowed$;
        REVOKE ALL ON FUNCTION audit_export_private.row_allowed(uuid,uuid,uuid,text,text,text,text,text,text,text,jsonb)
            FROM PUBLIC;
        -- PostgreSQL checks function EXECUTE while initializing even an unselected branch. The application and
        -- rebind roles cannot resolve private names (no schema USAGE) and the invoker itself rejects both.
        GRANT EXECUTE ON FUNCTION audit_export_private.row_allowed(uuid,uuid,uuid,text,text,text,text,text,text,text,jsonb)
            TO learnstack_app,learnstack_identity_rebind,learnstack_audit_export;

        ALTER POLICY audit_log_isolation ON public.audit_log
        USING (CASE WHEN current_user='learnstack_audit_export' THEN
            audit_export_private.row_allowed(tenant_id,organization_id,actor_user_id,entity_type,entity_id,module,
                operation,operation_type,operation_class,outcome,metadata)
        ELSE
            (tenant_id = NULLIF(current_setting('app.tenant_id',true),'')::uuid
             AND (organization_id IS NULL OR organization_id = NULLIF(current_setting('app.organization_id',true),'')::uuid
                  OR current_setting('app.scope',true)='tenant'))
            OR (current_user='learnstack_migration'
                AND tenant_id='00000000-0000-7000-8000-000000000002'::uuid
                AND organization_id IS NULL AND module='identity' AND operation='identity.user.create'
                AND operation_class='Must' AND operation_type='SecurityEvent' AND entity_type='User'
                AND outcome IN ('success','failed','indeterminate')
                AND metadata->>'identity_source' IN ('identity-bootstrap','identity-seed-adoption')
                AND metadata->>'identity_authority_id'=NULLIF(current_setting('app.identity_authority_id',true),'')
                AND metadata->>'identity_subject_key'=NULLIF(current_setting('app.identity_subject_key',true),''))
        END);
        """;
}
