namespace LearnStack.Infrastructure.Audit;

internal static class SubjectExportPage
{
    // Limit each ordered seek before deduplication. An actor's own changes often match two branches.
    // Filtering them before LIMIT would scan the entire remaining entity history on every page.
    private const string Actor = "a.tenant_id=p_tenant AND a.actor_user_id=v.subject";
    private const string Person = "a.tenant_id=p_tenant AND a.entity_type='User' AND a.entity_id=v.subject::text";
    private const string Member = "a.tenant_id=p_tenant AND a.entity_type='Membership'";
    private const string Global = """
        a.tenant_id='00000000-0000-7000-8000-000000000002'::uuid AND a.operation='identity.user.create'
            AND a.identity_creation_subject_key=v.subject_key
        """;
    private const string Below = """ AND (a."timestamp",a.id)<(seek_at,seek_id)""";

    private static string Page(string predicate) => $"""
        (SELECT a.id,a."timestamp" FROM public.audit_log a WHERE {predicate}{Below}
            ORDER BY a."timestamp" DESC,a.id DESC LIMIT 200)
        """;

    // Each Membership is a distinct leading index key. Bound even a skewed history per Membership
    // before merging. The outer UNION therefore receives at most 200 keys from this branch too.
    private static readonly string Candidates = $"""
        {Page(Actor)}
        UNION {Page(Person)}
        UNION (
            SELECT hit.id,hit."timestamp" FROM unnest(v.membership_ids) AS ids(member_id)
            CROSS JOIN LATERAL {Page(Member + " AND a.entity_id=ids.member_id")} AS hit
            ORDER BY hit."timestamp" DESC,hit.id DESC LIMIT 200)
        UNION {Page(Global)}
        """;

    // Count only after a cap. Here the branches must be disjoint without materializing the entire tail.
    private static readonly string Tail = string.Join("\nUNION ALL\n", new[]
    {
        Actor,
        Person + " AND a.actor_user_id IS DISTINCT FROM v.subject",
        Member + " AND a.entity_id=ANY(v.membership_ids) AND a.actor_user_id IS DISTINCT FROM v.subject",
        Global,
    }.Select(predicate => $"SELECT count(*) AS n FROM public.audit_log a WHERE {predicate}{Below}"));

    internal static readonly string Sql = $$"""
        CREATE FUNCTION audit_export_private.read_page(
            p_job uuid, p_attempt uuid, p_request uuid, p_tenant uuid, p_org uuid, p_nonce uuid,
            p_ordinal integer, p_after timestamptz, p_after_id uuid, p_expires bigint, p_finish boolean, p_mac bytea)
        RETURNS TABLE(row_id uuid, at_time timestamptz, module_name text, operation_name text, result_code text,
            entity_kind text, entity_key text, actor uuid, address text, agent text, old_state jsonb,
            new_state jsonb, delta jsonb, is_sentinel boolean, is_own_membership boolean, over_bound boolean, total_count bigint)
        LANGUAGE plpgsql VOLATILE SECURITY INVOKER SET search_path=pg_catalog AS $page$
        DECLARE
            nil CONSTANT uuid := '00000000-0000-0000-0000-000000000000';
            expected bytea;
            different integer := 0;
            v record;
            s record;
            r record;
            seek_at timestamptz := COALESCE(p_after,'infinity'::timestamptz);
            seek_id uuid := COALESCE(p_after_id,'ffffffff-ffff-ffff-ffff-ffffffffffff'::uuid);
            fetched integer := 0;
        BEGIN
            IF (current_user='learnstack_audit_export' AND session_user='learnstack_app'
                AND p_job<>nil AND p_attempt<>nil AND p_request<>nil AND p_tenant<>nil
                AND p_tenant<>'00000000-0000-7000-8000-000000000002'::uuid AND p_org IS DISTINCT FROM nil
                AND p_nonce<>nil AND p_ordinal>=0 AND p_finish IS NOT NULL AND octet_length(p_mac)=32
                AND (p_after IS NULL)=(p_after_id IS NULL) AND p_after_id IS DISTINCT FROM nil
                AND (p_after IS NULL OR isfinite(p_after))
                AND p_expires>extract(epoch FROM clock_timestamp())*1000000) IS NOT TRUE THEN
                RAISE EXCEPTION 'Subject export refused.' USING ERRCODE='42501';
            END IF;

            -- Domain and fixed-width fields mirror SubjectExportSigner, including the full xid8.
            SELECT audit_export_crypto.hmac(
                convert_to('learnstack.audit.subject-export.v1','UTF8') || int4send(1)
                || CASE WHEN p_org IS NULL THEN decode('01','hex') ELSE decode('02','hex') END
                || uuid_send(p_job) || uuid_send(p_attempt) || uuid_send(p_request) || uuid_send(p_tenant)
                || uuid_send(COALESCE(p_org,nil)) || int4send(pg_backend_pid()) || xid8send(pg_current_xact_id())
                || uuid_send(p_nonce) || int4send(p_ordinal)
                || int8send(COALESCE((extract(epoch FROM p_after)*1000000)::bigint,0))
                || uuid_send(COALESCE(p_after_id,nil)) || int8send(p_expires) || boolsend(p_finish),
                k.key_bytes,'sha256') INTO expected
            FROM audit_export_private.signing_keys k WHERE k.key_version=1;
            FOR i IN 0..31 LOOP
                different := different | (get_byte(expected,i) # get_byte(p_mac,i));
            END LOOP;
            IF different IS DISTINCT FROM 0 THEN
                RAISE EXCEPTION 'Subject export refused.' USING ERRCODE='42501';
            END IF;
            IF public.fn_jobs_verify_subject_export_attempt(p_job,p_attempt,p_request,p_tenant,p_org,p_expires) IS NOT TRUE THEN
                RAISE EXCEPTION 'Subject export refused.' USING ERRCODE='42501';
            END IF;
            SELECT * INTO STRICT v FROM public.fn_identity_verify_subject_export_request(p_request,p_tenant,p_org);

            IF p_ordinal=0 THEN
                IF p_finish OR p_after IS NOT NULL OR to_regclass('pg_temp.ls_audit_export_sequence') IS NOT NULL THEN
                    RAISE EXCEPTION 'Subject export refused.' USING ERRCODE='42501';
                END IF;
                CREATE TEMP TABLE pg_temp.ls_audit_export_sequence (
                    pid integer PRIMARY KEY, xid xid8 NOT NULL, job uuid NOT NULL, attempt uuid NOT NULL,
                    request uuid NOT NULL, tenant uuid NOT NULL, org uuid, nonce uuid NOT NULL, person uuid NOT NULL,
                    binding text NOT NULL, authority uuid NOT NULL, members text[] NOT NULL, capped boolean NOT NULL,
                    ordinal integer NOT NULL DEFAULT 0, last_at timestamptz, last_id uuid,
                    seen bigint NOT NULL DEFAULT 0, exhausted boolean NOT NULL DEFAULT false,
                    active boolean NOT NULL DEFAULT false) ON COMMIT DROP;
                REVOKE ALL ON pg_temp.ls_audit_export_sequence FROM PUBLIC;
                INSERT INTO pg_temp.ls_audit_export_sequence
                    (pid,xid,job,attempt,request,tenant,org,nonce,person,binding,authority,members,capped)
                VALUES (pg_backend_pid(),pg_current_xact_id(),p_job,p_attempt,p_request,p_tenant,p_org,p_nonce,
                    v.subject,v.subject_key,v.authority_id,v.membership_ids,v.over_bound);
            ELSIF NOT EXISTS (SELECT FROM pg_class WHERE relnamespace=pg_my_temp_schema()
                AND relname='ls_audit_export_sequence' AND relkind='r' AND relpersistence='t'
                AND relowner=current_user::regrole) THEN
                RAISE EXCEPTION 'Subject export refused.' USING ERRCODE='42501';
            END IF;
            UPDATE pg_temp.ls_audit_export_sequence q SET active=true,ordinal=p_ordinal+1
            WHERE q.pid=pg_backend_pid() AND q.xid=pg_current_xact_id() AND NOT q.active
                AND q.job=p_job AND q.attempt=p_attempt AND q.request=p_request AND q.tenant=p_tenant
                AND q.org IS NOT DISTINCT FROM p_org AND q.nonce=p_nonce AND q.person=v.subject
                AND q.binding=v.subject_key AND q.authority=v.authority_id AND q.members=v.membership_ids
                AND q.capped=v.over_bound AND q.ordinal=p_ordinal AND (NOT q.exhausted OR p_finish)
                AND q.last_at IS NOT DISTINCT FROM p_after AND q.last_id IS NOT DISTINCT FROM p_after_id
            RETURNING q.* INTO s;
            IF NOT FOUND THEN
                RAISE EXCEPTION 'Subject export refused.' USING ERRCODE='42501';
            END IF;

            over_bound:=s.capped;
            is_sentinel:=false;
            is_own_membership:=false;
            IF p_finish THEN
                -- A short page already established the exact count. Only a cap on a full page needs a tail count.
                IF NOT s.capped THEN
                    total_count:=s.seen;
                    IF NOT s.exhausted THEN
                        SELECT s.seen+sum(tail.n) INTO total_count FROM (
                            {{Tail}}
                        ) tail;
                    END IF;
                END IF;
                DELETE FROM pg_temp.ls_audit_export_sequence;
                RETURN NEXT;
                RETURN;
            END IF;
            IF s.capped THEN
                UPDATE pg_temp.ls_audit_export_sequence SET active=false,exhausted=true;
                RETURN NEXT;
                RETURN;
            END IF;

            FOR r IN
                WITH selected AS MATERIALIZED (
                    SELECT * FROM (
                        {{Candidates}}
                    ) candidates ORDER BY "timestamp" DESC,id DESC LIMIT 200
                )
                SELECT a.id,a."timestamp",a.module,a.operation,a.outcome,a.entity_type,
                       a.tenant_id<>p_tenant AS sentinel,
                       COALESCE(a.entity_type='Membership' AND lower(a.entity_id)=ANY(v.membership_ids),false) AS own,
                       CASE WHEN a.tenant_id=p_tenant AND a.entity_type='Membership'
                           AND lower(a.entity_id)=ANY(v.membership_ids) THEN a.entity_id END AS entity,
                       CASE WHEN a.tenant_id=p_tenant AND a.actor_user_id IS NOT NULL THEN
                           CASE WHEN a.actor_user_id IN (v.subject,'00000000-0000-7000-8000-000000000001'::uuid)
                               THEN a.actor_user_id ELSE nil END END AS who,
                       CASE WHEN a.tenant_id=p_tenant AND a.actor_user_id=v.subject THEN host(a.ip_address) END AS ip,
                       CASE WHEN a.tenant_id=p_tenant AND a.actor_user_id=v.subject THEN a.user_agent END AS ua,
                       CASE WHEN disclosure.payload THEN a.before_state END AS prev,
                       CASE WHEN disclosure.payload THEN a.after_state END AS curr,
                       CASE WHEN disclosure.payload THEN a.changes END AS changes
                FROM selected k JOIN public.audit_log a ON a.id=k.id AND a."timestamp"=k."timestamp"
                CROSS JOIN LATERAL (SELECT a.tenant_id=p_tenant AND
                    ((a.entity_type='Membership' AND lower(a.entity_id)=ANY(v.membership_ids))
                      OR (a.entity_type='MembershipFieldConsent' AND a.actor_user_id=v.subject)) AS payload) disclosure
                ORDER BY a."timestamp" DESC,a.id DESC
            LOOP
                row_id:=r.id; at_time:=r."timestamp"; module_name:=r.module; operation_name:=r.operation;
                result_code:=r.outcome; entity_kind:=r.entity_type; entity_key:=r.entity; actor:=r.who;
                address:=r.ip; agent:=r.ua; old_state:=r.prev; new_state:=r.curr; delta:=r.changes;
                is_sentinel:=r.sentinel; is_own_membership:=r.own;
                fetched:=fetched+1;
                RETURN NEXT;
            END LOOP;
            -- PL/pgSQL materializes RETURN NEXT. Close the read window before giving the caller any row.
            UPDATE pg_temp.ls_audit_export_sequence q SET active=false,seen=q.seen+fetched,
                exhausted=fetched<200,last_at=COALESCE(at_time,p_after),last_id=COALESCE(row_id,p_after_id);
        END $page$;
        REVOKE ALL ON FUNCTION audit_export_private.read_page(uuid,uuid,uuid,uuid,uuid,uuid,integer,timestamptz,uuid,bigint,boolean,bytea)
            FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION audit_export_private.read_page(uuid,uuid,uuid,uuid,uuid,uuid,integer,timestamptz,uuid,bigint,boolean,bytea)
            TO learnstack_audit_export;
        """;
}
