using LearnStack.Modules.Tenancy.Application.Contracts.DataRequests;
using LearnStack.SharedKernel.Domain;
using LearnStack.SharedKernel.Identity;
using LearnStack.SharedKernel.Permissions;
using LearnStack.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace LearnStack.Modules.Tenancy.Infrastructure.Persistence;

/// <summary>Projects the witnessed organization's display name alone, on the announced owner (ADR-0110).</summary>
public sealed class RetainedOrganizationLabelReader(TenancyDbContext db, ITenantContext context) : IRetainedOrganizationLabelReader
{
    public async Task<string?> ReadAsync(OwnDataRequestScopeWitness witness, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(witness);
        if (!witness.IsActive || witness.Purpose != OwnDataRequestPurpose.ScopeLabel
            || witness.Invocation.EntryKind != OperationEntryKind.Application || !ReferenceEquals(witness.Invocation.Context, context)
            || witness.Group is not { OrganizationId: { } organization } group
            || context.TenantId != group.TenantId || context.OrganizationId != organization || context.UserId != witness.Actor)
            throw new InvalidOperationException("An active retained organization label witness is required.");

        using var scope = TenancyAdministrationStorageScope.Enter(db);
        var name = await TenancyAdministrationStorageBoundary.ReadAsync(() => db.Organizations.AsNoTracking()
            .Where(row => row.TenantId == group.TenantId && row.Id == organization)
            .Select(row => row.DisplayName).SingleOrDefaultAsync(cancellationToken));
        return string.IsNullOrWhiteSpace(name) || name.Length > MappedLength.DisplayName ? null : name;
    }
}
