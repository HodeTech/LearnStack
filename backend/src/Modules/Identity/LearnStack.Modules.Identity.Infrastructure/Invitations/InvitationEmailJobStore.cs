using LearnStack.Application.Messaging;
using LearnStack.Modules.Identity.Application.Invitations;
using LearnStack.Modules.Identity.Domain;
using LearnStack.Modules.Identity.Infrastructure.Persistence;
using LearnStack.SharedKernel.Errors;
using LearnStack.SharedKernel.Jobs;
using LearnStack.SharedKernel.Persistence;
using LearnStack.SharedKernel.Tenancy;
using NpgsqlTypes;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LearnStack.Modules.Identity.Infrastructure.Invitations;

public sealed class InvitationEmailJobStore(IdentityDbContext db, IUnitOfWork unit, ProducerExecution producer, ITenantContext tenant) : IInvitationEmailJobStore
{
    private Invitation? _loaded;
    BackgroundJobId IInvitationEmailJobStore.RequireCurrentJob() => RequireCurrentJob();

    private BackgroundJobId RequireCurrentJob(bool prepareOnly = false)
    {
        var origin = producer.CaptureJobOrigin(unit);
        var prepare = tenant.OrganizationId is null ? typeof(PrepareTenantInvitationEmailCommand) : typeof(PrepareOrganizationInvitationEmailCommand);
        var finalize = tenant.OrganizationId is null ? typeof(FinalizeTenantInvitationEmailCommand) : typeof(FinalizeOrganizationInvitationEmailCommand);
        if (origin.ParentJobId is not { } job || origin.OperationType != prepare && (prepareOnly || origin.OperationType != finalize))
            throw new InvalidOperationException("Invitation email job owner refused.");
        producer.RequireJobOrigin(origin, unit);
        return job;
    }
    public Task<DateTimeOffset> DatabaseNowAsync(CancellationToken cancellationToken)
    {
        _ = RequireCurrentJob();
        return InvitationDatabaseTime.ReadAsync(unit, cancellationToken);
    }
    public async Task<Invitation?> FindLockedAsync(InvitationId invitationId, CancellationToken cancellationToken)
    {
        _ = RequireCurrentJob();
        _loaded = null;
        await using var command = new NpgsqlCommand("SELECT id FROM public.invitations WHERE id=@id AND tenant_id=@tenant AND organization_id IS NOT DISTINCT FROM @organization FOR UPDATE",
            (NpgsqlConnection)unit.Connection, (NpgsqlTransaction)unit.Transaction!)
        { CommandTimeout = 5 };
        command.Parameters.AddWithValue("id", invitationId.Value);
        command.Parameters.AddWithValue("tenant", tenant.TenantId.Value);
        command.Parameters.AddWithValue("organization", NpgsqlDbType.Uuid, (object?)tenant.OrganizationId?.Value ?? DBNull.Value);
        try
        {
            if (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is null) return null;
            _loaded = await db.Invitations.SingleOrDefaultAsync(invitation => invitation.Id == invitationId && invitation.TenantId == tenant.TenantId
                && invitation.OrganizationId == tenant.OrganizationId, cancellationToken).ConfigureAwait(false);
            return _loaded;
        }
        catch (Exception failure) when (failure is NpgsqlException or TimeoutException
            or InvalidOperationException { InnerException: NpgsqlException { IsTransient: true } or TimeoutException })
        {
            unit.MarkRollbackOnly();
            cancellationToken.ThrowIfCancellationRequested();
            throw new InfrastructureException("Invitation email storage unavailable.");
        }
    }

    public async Task<bool> IsPrepareAllowedAsync(Invitation invitation, CancellationToken cancellationToken)
    {
        var job = RequireCurrentJob(prepareOnly: true);
        if (!ReferenceEquals(invitation, _loaded) || invitation.TenantId != tenant.TenantId || invitation.OrganizationId != tenant.OrganizationId
            || invitation.CurrentDeliveryJobId != job || db.Entry(invitation).State != EntityState.Unchanged)
            throw new InvalidOperationException("Invitation preparation requires its current locked offer.");

        // CASE samples database time only after positive eligibility, including any waits.
        // An unknown observation stays NULL for retry, even when the offer has expired.
        await using var command = new NpgsqlCommand("""
            SELECT CASE public.fn_identity_invitation_prepare_allowed(@invitation, @generation, @job)
                WHEN true THEN clock_timestamp() < @expires
                WHEN false THEN false
            END
            """,
            (NpgsqlConnection)unit.Connection, (NpgsqlTransaction)unit.Transaction!)
        { CommandTimeout = 5 };
        command.Parameters.AddWithValue("invitation", invitation.Id.Value);
        command.Parameters.AddWithValue("generation", invitation.GenerationId.Value);
        command.Parameters.AddWithValue("job", job.Value);
        command.Parameters.AddWithValue("expires", invitation.ExpiresAt);
        try
        {
            if (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is bool allowed)
                return allowed;
        }
        catch (NpgsqlException)
        {
            unit.MarkRollbackOnly();
            cancellationToken.ThrowIfCancellationRequested();
            throw new InfrastructureException("Invitation email storage unavailable.");
        }

        unit.MarkRollbackOnly();
        throw new InfrastructureException("Invitation preparation eligibility unavailable.");
    }

    public Task AddAsync(Invitation aggregate, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("Invitation email jobs cannot create offers.");

    public async Task UpdateAsync(Invitation aggregate, CancellationToken cancellationToken = default)
    {
        _ = RequireCurrentJob();
        if (!ReferenceEquals(aggregate, _loaded) || aggregate.TenantId != tenant.TenantId || aggregate.OrganizationId != tenant.OrganizationId
            || db.Entry(aggregate).State == EntityState.Detached)
            throw new InvalidOperationException("Invitation email update requires its exact loaded root.");
        // Stale-generation results remain a tracked no-op; never mark the whole root modified.
        try { await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false); }
        catch (DbUpdateException) { unit.MarkRollbackOnly(); throw new InvalidOperationException("Invitation email storage unavailable."); }
    }
}
