using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class block_readmitted_administrator_erasure : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_data_subject_requests_outcome",
                table: "data_subject_requests");

            migrationBuilder.AddCheckConstraint(
                name: "ck_data_subject_requests_outcome",
                table: "data_subject_requests",
                sql: "((status = 'completed') = (completed_at IS NOT NULL)\n    AND (completed_at IS NULL OR (isfinite(completed_at) AND completed_at >= created_at))\n    AND ((status = 'failed' AND failure_reason IN ('export_too_large','execution_failed')\n            AND (failure_reason <> 'export_too_large' OR kind = 'export'))\n        OR (status <> 'failed' AND failure_reason IS NULL))\n    AND (last_refusal IS NULL OR last_refusal IN ('blocked_window','blocked_hold','blocked_last_administrator')\n        OR (last_refusal = 'blocked_membership_current' AND status = 'blocked'\n            AND kind = 'erasure' AND origin = 'administrator'))\n    AND (status <> 'blocked' OR last_refusal IN ('blocked_hold','blocked_last_administrator','blocked_membership_current'))) IS TRUE");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The previous constraint refuses rollback once a receipt uses the new code.
            migrationBuilder.DropCheckConstraint(
                name: "ck_data_subject_requests_outcome",
                table: "data_subject_requests");

            migrationBuilder.AddCheckConstraint(
                name: "ck_data_subject_requests_outcome",
                table: "data_subject_requests",
                sql: "((status = 'completed') = (completed_at IS NOT NULL)\n    AND (completed_at IS NULL OR (isfinite(completed_at) AND completed_at >= created_at))\n    AND ((status = 'failed' AND failure_reason IN ('export_too_large','execution_failed')\n            AND (failure_reason <> 'export_too_large' OR kind = 'export'))\n        OR (status <> 'failed' AND failure_reason IS NULL))\n    AND (last_refusal IS NULL OR last_refusal IN ('blocked_window','blocked_hold','blocked_last_administrator'))\n    AND (status <> 'blocked' OR last_refusal IN ('blocked_hold','blocked_last_administrator'))) IS TRUE");
        }
    }
}
