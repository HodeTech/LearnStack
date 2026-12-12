using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations;

/// <summary>Preserves the same-transaction role witness across xid epochs.</summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261212080110_use_direct_transaction_id_cast")]
public sealed class use_direct_transaction_id_cast : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DO $migration$
            DECLARE
                guard regprocedure;
                definition text;
                previous constant text := 'pg_current_xact_id()::text::xid';
                current_cast constant text := 'pg_current_xact_id()::xid';
            BEGIN
                FOREACH guard IN ARRAY ARRAY[
                    'public.fn_identity_complete_graph_guard()'::regprocedure,
                    'public.fn_identity_contextual_mutation_guard()'::regprocedure
                ] LOOP
                    definition := pg_get_functiondef(guard);
                    IF cardinality(string_to_array(definition, previous)) = 2 THEN
                        EXECUTE replace(definition, previous, current_cast);
                    ELSIF strpos(definition, current_cast) = 0 OR strpos(definition, previous) > 0 THEN
                        RAISE EXCEPTION 'The installed Identity transaction witness differs from its expected definition.';
                    END IF;
                END LOOP;
            END
            $migration$;
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Identity transaction witnesses require a reviewed forward migration.");
}
