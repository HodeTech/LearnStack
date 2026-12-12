using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations;

/// <summary>Requires an admitted account closure alongside the platform role and its transaction fences.</summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261212080200_require_account_closure_witness")]
public sealed class require_account_closure_witness : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        AccountClosureStorageDdl.RequireClosureWitness(migrationBuilder);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("User closure witnesses require a reviewed forward migration.");
}
