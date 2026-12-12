using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations;

/// <summary>Requires an admitted account closure alongside the platform role and its transaction fences.</summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261212080200_require_account_closure_witness")]
public sealed class require_account_closure_witness : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DO $migration$
            DECLARE
                definition text;
                stamp constant text := 'NEW.updated_at := GREATEST(clock_timestamp(), COALESCE(OLD.updated_at, OLD.created_at));';
                witness constant text := $witness$
                    IF NOT EXISTS (
                        SELECT 1 FROM public.data_subject_requests AS closure
                        WHERE closure.subject_user_id = OLD.id AND closure.kind = 'closure'
                        AND ((OLD.status = 'Active' AND closure.status = 'scheduled' AND closure.execute_at <= clock_timestamp())
                             OR (OLD.status = 'Closing' AND closure.status = 'fulfilling'))
                    ) THEN
                        RAISE EXCEPTION 'User closure request witness refused.' USING ERRCODE='23514';
                    END IF;
                $witness$;
            BEGIN
                definition := pg_get_functiondef('public.fn_identity_user_immutable()'::regprocedure);
                IF cardinality(string_to_array(definition, stamp)) <> 2 THEN
                    RAISE EXCEPTION 'The installed User closure guard differs from its expected definition.';
                END IF;
                EXECUTE replace(definition, stamp, witness || stamp);
            END $migration$;
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("User closure witnesses require a reviewed forward migration.");
}
