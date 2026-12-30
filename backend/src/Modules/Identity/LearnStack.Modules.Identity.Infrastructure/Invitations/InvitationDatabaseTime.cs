using LearnStack.Modules.Identity.Infrastructure.Persistence;
using LearnStack.SharedKernel.Persistence;
using Npgsql;

namespace LearnStack.Modules.Identity.Infrastructure.Invitations;

/// <summary>Sample one clock for offer transitions and expiry after the store has admitted the current owner.</summary>
internal static class InvitationDatabaseTime
{
    internal static async Task<DateTimeOffset> ReadAsync(IUnitOfWork unit, CancellationToken cancellationToken)
    {
        try
        {
            await using var command = new NpgsqlCommand("SELECT clock_timestamp()", (NpgsqlConnection)unit.Connection,
                (NpgsqlTransaction)unit.Transaction!)
            { CommandTimeout = 5 };
            return new DateTimeOffset((DateTime)(await command.ExecuteScalarAsync(cancellationToken))!);
        }
        catch (Exception failure) when (failure is NpgsqlException or TimeoutException)
        {
            unit.MarkRollbackOnly();
            cancellationToken.ThrowIfCancellationRequested();
            throw new IdentityStorageProviderException();
        }
    }
}
