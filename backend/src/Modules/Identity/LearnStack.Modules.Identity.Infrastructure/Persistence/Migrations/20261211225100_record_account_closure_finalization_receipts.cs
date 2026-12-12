using LearnStack.SharedKernel.DataProtection;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations;

/// <summary>Stores one immutable platform receipt for every closure completed by a Finalize.</summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261211225100_record_account_closure_finalization_receipts")]
public sealed class record_account_closure_finalization_receipts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql($$"""
            CREATE TABLE public.account_closure_finalization_receipts (
                closure_request_id uuid PRIMARY KEY REFERENCES public.data_subject_requests(id),
                finalized_request_id uuid NOT NULL REFERENCES public.account_closure_finalization_receipts(closure_request_id),
                unserved_groups jsonb,
                CONSTRAINT ck_closure_finalization_groups CHECK (
                    CASE WHEN closure_request_id <> finalized_request_id THEN unserved_groups IS NULL
                         WHEN jsonb_typeof(unserved_groups) = 'array'
                         THEN jsonb_array_length(unserved_groups) <= {{ClosureLimits.MaximumParticipantGroups}}
                         ELSE false END)
            );
            CREATE INDEX ix_closure_finalization_receipts_finalized_request_id
                ON public.account_closure_finalization_receipts(finalized_request_id);
            ALTER TABLE public.account_closure_finalization_receipts OWNER TO learnstack_migration;
            REVOKE ALL ON public.account_closure_finalization_receipts FROM PUBLIC, learnstack_app, learnstack_outbox_admin;
            GRANT SELECT, INSERT ON public.account_closure_finalization_receipts TO learnstack_platform;
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Account closure finalization receipts require a reviewed forward migration.");
}
