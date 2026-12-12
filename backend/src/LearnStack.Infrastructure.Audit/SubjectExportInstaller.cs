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

        -- Uncorrelated policy subqueries can initialize once per scan. Re-reading a 4,096-element
        -- census for every candidate row would turn an indexed page into thousands of private reads.
        CREATE FUNCTION audit_export_private.verified_scope()
        RETURNS TABLE(tenant uuid, person uuid, binding text, authority uuid, members text[])
        LANGUAGE plpgsql STABLE SECURITY INVOKER SET search_path=pg_catalog AS $scope$
        BEGIN
            IF current_user<>'learnstack_audit_export' OR session_user<>'learnstack_app' THEN RETURN; END IF;
            RETURN QUERY SELECT s.tenant,s.person,s.binding,s.authority,s.members FROM pg_temp.ls_audit_export_sequence s
                WHERE s.active AND s.pid=pg_backend_pid() AND s.xid=pg_current_xact_id_if_assigned();
        END $scope$;
        REVOKE ALL ON FUNCTION audit_export_private.verified_scope() FROM PUBLIC;
        -- PostgreSQL checks EXECUTE even for an unselected branch. These login roles have no private
        -- schema USAGE and the invoker returns no scope unless the projection is already active.
        GRANT EXECUTE ON FUNCTION audit_export_private.verified_scope()
            TO learnstack_app,learnstack_identity_rebind,learnstack_audit_export;

        ALTER POLICY audit_log_isolation ON public.audit_log
        USING (CASE WHEN current_user='learnstack_audit_export' THEN
            (tenant_id=(SELECT s.tenant FROM audit_export_private.verified_scope() s) AND (
                actor_user_id=(SELECT s.person FROM audit_export_private.verified_scope() s)
                OR (entity_type='User' AND entity_id=(SELECT s.person::text FROM audit_export_private.verified_scope() s))
                OR (entity_type='Membership' AND entity_id IN (SELECT unnest(s.members) FROM audit_export_private.verified_scope() s))))
            OR (tenant_id='00000000-0000-7000-8000-000000000002'::uuid AND organization_id IS NULL
                AND module='identity' AND operation='identity.user.create'
                AND operation_type='SecurityEvent' AND operation_class='Must' AND entity_type='User'
                AND (outcome IN ('failed','indeterminate') OR (outcome='success'
                    AND entity_id=(SELECT s.person::text FROM audit_export_private.verified_scope() s)))
                AND metadata->>'identity_source' IN ('identity-bootstrap','identity-seed-adoption')
                AND metadata->>'identity_subject_key'=(SELECT s.binding FROM audit_export_private.verified_scope() s)
                AND metadata->>'identity_authority_id'=(SELECT s.authority::text FROM audit_export_private.verified_scope() s))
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
