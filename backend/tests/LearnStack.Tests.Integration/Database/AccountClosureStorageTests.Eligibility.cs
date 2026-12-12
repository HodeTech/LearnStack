using System.Data;
using FluentAssertions;
using Npgsql;
using Xunit;
using static LearnStack.Tests.Integration.Database.DataRequestSchemaSeed;
using static LearnStack.Tests.Integration.Database.IdentityMembershipFixture;

namespace LearnStack.Tests.Integration.Database;

public sealed partial class AccountClosureStorageTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Closure_job_projections_require_the_current_scoped_row_and_plain_job_transaction(bool branch)
    {
        await using var database = await DataExportTestKit.CreateSeededDatabaseAsync(schema.Postgres);
        await using var app = await DataExportTestKit.OpenAppAsync(database.AppConnectionString);
        var tenant = SchemaFixture.TenantA;
        Guid? organization = branch ? SchemaFixture.OrgA1 : null;
        var invitation = Guid.CreateVersion7();
        var generation = Guid.CreateVersion7();
        var job = Guid.CreateVersion7();
        var request = Guid.CreateVersion7();
        var wrongKind = Guid.CreateVersion7();
        var membership = branch ? BranchMembershipA1 : LearnerMembershipA;
        await using (var setup = await app.BeginTransactionAsync())
        {
            await FenceAsync(app, setup, tenant, organization, PersonA);
            await InvitationSchemaSeed.InsertAsync(app, setup, invitation, tenant, organization, generation: generation, job: job);
            await InsertRequestAsync(app, setup, request, tenant, organization, PersonA, [membership]);
            await InsertRequestAsync(app, setup, wrongKind, tenant, organization, PersonA, [membership], "closure");
            await setup.CommitAsync();
        }

        await using (var tx = await app.BeginTransactionAsync())
        {
            await ScopeAsync(app, tx, tenant, organization);
            await CheckAsync(tx, true);
            await CheckAsync(tx, null, offer: Guid.CreateVersion7(), export: Guid.CreateVersion7());
            await CheckAsync(tx, null, revision: Guid.CreateVersion7(), export: wrongKind);
            await CheckAsync(tx, null, delivery: Guid.CreateVersion7(), export: wrongKind);
            await ScopeAsync(app, tx, tenant, branch ? null : SchemaFixture.OrgA1);
            await CheckAsync(tx, null);
            await ScopeAsync(app, tx, tenant, SchemaFixture.OrgA2);
            await CheckAsync(tx, null);
            await ScopeAsync(app, tx, SchemaFixture.TenantB, organization);
            await CheckAsync(tx, null);
            await ScopeAsync(app, tx, tenant, organization);
            foreach (var (name, value) in new[]
            {
                ("app.scope", "tenant"), ("app.identity_authority_id", Guid.CreateVersion7().ToString("D")),
                ("app.identity_subject_key", new string('a', 64)),
            })
            {
                await ExecuteAsync(app, tx, "SELECT set_config(@name,@value,true)", ("name", name), ("value", value));
                await CheckAsync(tx, null);
                await ExecuteAsync(app, tx, "SELECT set_config(@name,'',true)", ("name", name));
            }
            await CheckAsync(tx, true);
        }

        await using (var readOnly = await app.BeginTransactionAsync())
        {
            await ExecuteAsync(app, readOnly, "SET TRANSACTION READ ONLY");
            await ScopeAsync(app, readOnly, tenant, organization);
            await CheckAsync(readOnly, null);
        }
        await using var snapshot = await app.BeginTransactionAsync(IsolationLevel.RepeatableRead);
        await ScopeAsync(app, snapshot, tenant, organization);
        await CheckAsync(snapshot, null);

        async Task CheckAsync(NpgsqlTransaction transaction, bool? expected, Guid? offer = null,
            Guid? revision = null, Guid? delivery = null, Guid? export = null)
        {
            await using var command = new NpgsqlCommand("""
                SELECT public.fn_identity_invitation_prepare_allowed(@offer,@revision,@delivery),
                       public.fn_identity_export_publish_allowed(@export)
                """, app, transaction);
            command.Parameters.AddWithValue("offer", offer ?? invitation);
            command.Parameters.AddWithValue("revision", revision ?? generation);
            command.Parameters.AddWithValue("delivery", delivery ?? job);
            command.Parameters.AddWithValue("export", export ?? request);
            await using var row = await command.ExecuteReaderAsync();
            (await row.ReadAsync()).Should().BeTrue();
            for (var index = 0; index < 2; index++)
            {
                bool? allowed = row.IsDBNull(index) ? null : row.GetBoolean(index);
                allowed.Should().Be(expected, "only a known inactive User can yield false");
            }
        }
    }
}
