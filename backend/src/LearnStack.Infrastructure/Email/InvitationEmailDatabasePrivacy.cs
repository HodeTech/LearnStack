using LearnStack.Infrastructure.Messaging;
using LearnStack.SharedKernel.Errors;
using LearnStack.SharedKernel.Persistence;
using Npgsql;

namespace LearnStack.Infrastructure.Email;

/// <summary>Check actual server settings, including row DETAIL and sampled statements, before binding sensitive values.</summary>
public sealed class InvitationEmailDatabasePrivacy(IUnitOfWork unit)
{
    /// <summary>Existing invitation and pre-context callers treat every failure as a fixed refusal.</summary>
    public Task RequireAsync(CancellationToken cancellationToken = default) =>
        RequireCoreAsync(classifyTransientFaults: false, cancellationToken);

    /// <summary>The export runtime distinguishes caller cancellation and retryable I/O from unqualified settings.</summary>
    public Task RequireForSubjectExportAsync(CancellationToken cancellationToken) =>
        RequireCoreAsync(classifyTransientFaults: true, cancellationToken);

    private async Task RequireCoreAsync(bool classifyTransientFaults, CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            if (classifyTransientFaults) cancellationToken.ThrowIfCancellationRequested();
            await using var command = new NpgsqlCommand(QualificationSql, (NpgsqlConnection)unit.Connection,
                (NpgsqlTransaction?)unit.Transaction)
            { CommandTimeout = 5 };
            var qualified = await command.ExecuteScalarAsync(budget.Token).ConfigureAwait(false);
            if (classifyTransientFaults) cancellationToken.ThrowIfCancellationRequested();
            if (qualified is true) return;
        }
        catch (Exception failure)
        {
            unit.MarkRollbackOnly();
            if (classifyTransientFaults)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (OperatorRecoveryFaults.IsTransientDatabaseFault(failure, cancellationToken))
                    throw new InfrastructureException("Audit export database privacy check unavailable.");
            }
            throw Refused();
        }

        unit.MarkRollbackOnly();
        throw Refused();

        InvalidOperationException Refused() => new(classifyTransientFaults
            ? "Audit export database privacy qualification refused."
            : "Invitation database privacy qualification refused.");
    }

    /// <summary>Shared with the migration owner before binding secret bytes.</summary>
    public const string QualificationSql = """
        SELECT current_setting('log_error_verbosity')='terse'
          AND current_setting('log_min_error_statement')='panic'
          AND current_setting('log_statement')='none'
          AND current_setting('log_min_duration_statement')='-1'
          AND current_setting('log_min_duration_sample')='-1'
          AND current_setting('log_transaction_sample_rate')::numeric=0
          AND current_setting('log_parameter_max_length')='0'
          AND current_setting('log_parameter_max_length_on_error')='0'
        """;
}
