using LearnStack.Infrastructure.Audit;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations;

/// <summary>ADR-0109. Bind the Audit projection to a verified subject on the export attempt's transaction.</summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261212110200_bind_subject_export_projection")]
public sealed class bind_subject_export_projection : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        SubjectExportRequestDdl.Install(migrationBuilder);
        SubjectExportInstaller.Install(migrationBuilder);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("The subject export projection requires a reviewed forward migration.");
}
