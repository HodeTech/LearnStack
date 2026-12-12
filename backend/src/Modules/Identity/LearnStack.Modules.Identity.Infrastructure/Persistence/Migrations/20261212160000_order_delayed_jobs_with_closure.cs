using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations;

/// <summary>ADR-0111. Order invitation preparation and export publication with closure Begin.</summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261212160000_order_delayed_jobs_with_closure")]
public sealed class order_delayed_jobs_with_closure : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => ClosureJobEligibilityDdl.Install(migrationBuilder);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Closure job eligibility requires a reviewed forward migration.");
}
