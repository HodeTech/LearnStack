using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LearnStack.Modules.Tenancy.Infrastructure.Persistence.Migrations;

/// <summary>Preserves the same-transaction default organization witness across xid epochs.</summary>
[DbContext(typeof(TenancyDbContext))]
[Migration("20261212080110_use_direct_transaction_id_cast")]
public sealed class use_direct_transaction_id_cast : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DO $migration$
            DECLARE
                definition text := pg_get_functiondef('public.fn_tenancy_administration_guard()'::regprocedure);
                previous constant text := 'pg_current_xact_id()::text::xid';
                current_cast constant text := 'pg_current_xact_id()::xid';
            BEGIN
                IF cardinality(string_to_array(definition, previous)) = 2 THEN
                    EXECUTE replace(definition, previous, current_cast);
                ELSIF strpos(definition, current_cast) = 0 OR strpos(definition, previous) > 0 THEN
                    RAISE EXCEPTION 'The installed Tenancy transaction witness differs from its expected definition.';
                END IF;
            END
            $migration$;
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Tenancy transaction witnesses require a reviewed forward migration.");
}
