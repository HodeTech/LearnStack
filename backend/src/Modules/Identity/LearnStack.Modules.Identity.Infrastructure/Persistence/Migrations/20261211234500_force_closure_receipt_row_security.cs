using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations;

/// <summary>Applies default-deny row security to the platform-only closure receipts.</summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261211234500_force_closure_receipt_row_security")]
public sealed class force_closure_receipt_row_security : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            ALTER TABLE public.account_closure_finalization_receipts ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.account_closure_finalization_receipts FORCE ROW LEVEL SECURITY;
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Closure receipt row security requires a reviewed forward migration.");
}
