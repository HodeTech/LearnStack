using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LearnStack.Modules.Audit.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// ADR-0109. PostgreSQL cannot push JSON extraction through FORCE RLS. The stored derivative
    /// supports an equality seek on existing and new creation evidence. Adding it rewrites audit_log
    /// once. Schedule the migration with enough space for the rewrite and indexes.
    /// </summary>
    public partial class index_subject_export_projection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "identity_creation_subject_key",
                table: "audit_log",
                type: "text",
                nullable: true,
                computedColumnSql: "CASE WHEN tenant_id = '00000000-0000-7000-8000-000000000002'::uuid AND operation = 'identity.user.create' THEN metadata ->> 'identity_subject_key' END",
                stored: true);

            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION public.fn_audit_log_append_only()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                BEGIN
                    IF current_user <> 'learnstack_platform' THEN
                        RAISE EXCEPTION 'audit_log is append-only (attempted % as %)', TG_OP, current_user
                            USING ERRCODE = 'insufficient_privilege';
                    END IF;

                    IF TG_OP = 'DELETE' THEN
                        RETURN OLD;   -- allow the purge; returning NULL here would cancel it
                    END IF;

                    -- BEFORE UPDATE sees all generated NEW fields as null. Compare every writable
                    -- source of the derived key (metadata, tenant and operation) as before. Only the
                    -- same six columns can be redacted. No role receives a new write permission.
                    IF (to_jsonb(NEW) - 'actor_email' - 'ip_address' - 'user_agent'
                                      - 'before_state' - 'after_state' - 'changes' - 'identity_creation_subject_key')
                       IS DISTINCT FROM
                       (to_jsonb(OLD) - 'actor_email' - 'ip_address' - 'user_agent'
                                      - 'before_state' - 'after_state' - 'changes' - 'identity_creation_subject_key')
                    THEN
                        RAISE EXCEPTION 'audit_log UPDATE may only redact actor_email, ip_address, user_agent, before_state, after_state, changes'
                            USING ERRCODE = 'insufficient_privilege';
                    END IF;

                    RETURN NEW;
                END;
                $$;
                """);

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_subject_actor",
                table: "audit_log",
                columns: new[] { "tenant_id", "actor_user_id", "timestamp", "id" },
                descending: new[] { false, false, true, true },
                filter: "actor_user_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_subject_creation",
                table: "audit_log",
                columns: new[] { "identity_creation_subject_key", "timestamp", "id" },
                descending: new[] { false, true, true },
                filter: "identity_creation_subject_key IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $guard$
                BEGIN
                    IF to_regprocedure('audit_export_private.read_page(uuid,uuid,uuid,uuid,uuid,uuid,integer,timestamptz,uuid,bigint,boolean,bytea)') IS NOT NULL THEN
                        RAISE EXCEPTION 'The installed subject export projection requires its Audit indexes and derived key.';
                    END IF;
                END $guard$;
                CREATE OR REPLACE FUNCTION public.fn_audit_log_append_only()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                BEGIN
                    IF current_user <> 'learnstack_platform' THEN
                        RAISE EXCEPTION 'audit_log is append-only (attempted % as %)', TG_OP, current_user
                            USING ERRCODE = 'insufficient_privilege';
                    END IF;

                    IF TG_OP = 'DELETE' THEN
                        RETURN OLD;   -- allow the purge; returning NULL here would cancel it
                    END IF;

                    -- UPDATE: every column except the six redactable ones must be
                    -- unchanged. Expressed as a jsonb difference rather than a column
                    -- list so the guard survives every future column addition without an
                    -- edit here.
                    IF (to_jsonb(NEW) - 'actor_email' - 'ip_address' - 'user_agent'
                                      - 'before_state' - 'after_state' - 'changes')
                       IS DISTINCT FROM
                       (to_jsonb(OLD) - 'actor_email' - 'ip_address' - 'user_agent'
                                      - 'before_state' - 'after_state' - 'changes')
                    THEN
                        RAISE EXCEPTION 'audit_log UPDATE may only redact actor_email, ip_address, user_agent, before_state, after_state, changes'
                            USING ERRCODE = 'insufficient_privilege';
                    END IF;

                    RETURN NEW;
                END;
                $$;
                """);

            migrationBuilder.DropIndex(
                name: "ix_audit_log_subject_actor",
                table: "audit_log");

            migrationBuilder.DropIndex(
                name: "ix_audit_log_subject_creation",
                table: "audit_log");

            migrationBuilder.DropColumn(
                name: "identity_creation_subject_key",
                table: "audit_log");
        }
    }
}
