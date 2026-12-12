using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class admit_export_hold_refusal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_data_subject_requests_outcome",
                table: "data_subject_requests");

            migrationBuilder.DropCheckConstraint(
                name: "ck_data_subject_requests_status",
                table: "data_subject_requests");

            migrationBuilder.AddCheckConstraint(
                name: "ck_data_subject_requests_outcome",
                table: "data_subject_requests",
                sql: "((status = 'completed') = (completed_at IS NOT NULL)\n    AND (completed_at IS NULL OR (isfinite(completed_at) AND completed_at >= created_at))\n    AND ((status = 'failed' AND failure_reason IN ('export_too_large','execution_failed')\n            AND (failure_reason <> 'export_too_large' OR kind = 'export'))\n        OR (status <> 'failed' AND failure_reason IS NULL))\n    AND (last_refusal IS NULL OR last_refusal IN ('blocked_window','blocked_hold','blocked_last_administrator')\n        OR (last_refusal = 'blocked_membership_current' AND status = 'blocked'\n            AND kind = 'erasure' AND origin = 'administrator'))\n    AND (status <> 'blocked' OR last_refusal IN ('blocked_hold','blocked_last_administrator','blocked_membership_current'))\n    AND (kind <> 'export' OR status <> 'blocked' OR last_refusal = 'blocked_hold')) IS TRUE");

            migrationBuilder.AddCheckConstraint(
                name: "ck_data_subject_requests_status",
                table: "data_subject_requests",
                sql: "((kind = 'export' AND status IN ('requested','fulfilling','completed','blocked','failed','cancelled'))\nOR (kind = 'erasure' AND status IN ('scheduled','fulfilling','awaiting_privileged_step','completed','blocked','failed','cancelled'))\nOR (kind = 'closure' AND status IN ('scheduled','fulfilling','completed','cancelled'))) IS TRUE");

            migrationBuilder.Sql("""
                DO $migration$
                DECLARE
                    definition text;
                    old_arrow constant text := $arrow$(OLD.status = 'fulfilling' AND NEW.status IN ('completed','failed'))))$arrow$;
                    new_arrow constant text := $arrow$(OLD.status = 'fulfilling' AND NEW.status IN ('completed','failed','blocked'))))$arrow$;
                BEGIN
                    definition := pg_get_functiondef('public.fn_identity_data_request_guard()'::regprocedure);
                    IF cardinality(string_to_array(definition, old_arrow)) <> 2 THEN
                        RAISE EXCEPTION 'The installed export guard differs from the expected transition.';
                    END IF;
                    EXECUTE replace(definition, old_arrow, new_arrow);
                END $migration$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new NotSupportedException("Blocked export receipts require a reviewed forward migration.");
    }
}
