using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations;

/// <summary>Matches the export writer's fixed elapsed lifetime across time-zone transitions.</summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261212004700_use_elapsed_time_for_export_expiry")]
public sealed class use_elapsed_time_for_export_expiry : Migration
{
    internal const string Constraint = "(isfinite(created_at) AND expires_at = created_at + interval '168 hours' "
        + "AND (updated_at IS NULL OR (isfinite(updated_at) AND updated_at >= created_at))) IS TRUE";

    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql($"""
            ALTER TABLE public.data_export_artifacts DROP CONSTRAINT ck_data_export_artifacts_times,
                ADD CONSTRAINT ck_data_export_artifacts_times CHECK ({Constraint});
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Export expiry requires a reviewed forward migration.");
}
