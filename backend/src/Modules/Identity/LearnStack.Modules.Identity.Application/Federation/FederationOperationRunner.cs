using System.Collections.Immutable;
using LearnStack.Modules.Identity.Application.Contracts.Federation;
using LearnStack.SharedKernel.Entitlements;
using LearnStack.SharedKernel.Errors;
using LearnStack.SharedKernel.Identifiers;
using LearnStack.SharedKernel.Identity;
using LearnStack.SharedKernel.Localization;
using LearnStack.SharedKernel.Results;
using LearnStack.SharedKernel.Tenancy;
using LearnStack.SharedKernel.Time;
using MediatR;
using Microsoft.Extensions.Logging;

namespace LearnStack.Modules.Identity.Application.Federation;

/// <summary>
/// ADR-0099 § Intent-first operations budgets: unmeasured, judged limits inside the 10-second native deadline.
/// Egress covers discovery then JWKS (3 s), each database step 1 s, every provider call of one operation 2.5 s,
/// and Complete 1.5 s on a token detached from the request so a client abort still settles.
/// </summary>
public sealed record FederationOperationBudgets(TimeSpan Egress, TimeSpan DatabaseStep, TimeSpan Provider, TimeSpan Complete)
{
    public static FederationOperationBudgets Default { get; } =
        new(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2.5), TimeSpan.FromSeconds(1.5));
}

/// <summary>
/// Configure input as the administrator supplied it: a discovery or metadata URL, or manual endpoints and
/// identifiers with at most two PEM certificates. The secret lives only here, in memory, for one provider write.
/// </summary>
public sealed record FederationConfigureInput(FederationBrokerProtocol Protocol, string? DisplayName, FederationSource Source,
    Uri? DocumentUrl, string? IssuerOrEntityId, Uri? AuthorizationEndpoint, Uri? TokenEndpoint, Uri? JwksEndpoint,
    Uri? UserInfoEndpoint, Uri? SingleSignOnEndpoint, ImmutableArray<string> SigningCertificates, string? ClientId,
    FederationClientAuthentication ClientAuthentication, FederationClientSecret? Secret)
{
    public override string ToString() => nameof(FederationConfigureInput);
}

/// <summary>One operation's settled receipt; the test attempt identifier is set only for an applied test start.</summary>
public sealed record FederationRun(FederationOperationReceipt Receipt, Guid? TestAttemptId = null)
{
    public override string ToString() => nameof(FederationRun);
}

public enum FederationProviderObservation { NotRead = 1, Matches = 2, Drift = 3, Unavailable = 4 }

public sealed record FederationConnectionDetail(FederationConnectionView? Connection, FederationProviderObservation Provider);

/// <summary>Tenant ownership, entitlement and expiry decisions for a federation operation.</summary>
public sealed class FederationOperationPolicy(IFeatureFlags features, ITenantContext context, IClock clock)
{
    internal Task<bool> EntitledAsync(FederationBrokerProtocol protocol, CancellationToken cancellationToken) =>
        features.IsEnabledAsync(protocol == FederationBrokerProtocol.Oidc ? FeatureKeys.SsoOidc : FeatureKeys.SsoSaml, cancellationToken);

    internal FederationBrokerOwner Owner(Guid connectionId, string alias) => new(context.TenantId, connectionId, alias);

    internal bool RequiresReconciliation(FederationConnectionView view, string? observed)
    {
        var expired = view.Status is FederationConnectionStatus.TestOpen or FederationConnectionStatus.TestPassed
            && view.TestExpiresAt is { } expires && clock.UtcNow >= expires;
        // The same rule as the handler's IsNewDrift: only a Draft connection can already have recorded this state.
        var newDrift = observed is not null && !string.Equals(observed, view.DesiredDigest, StringComparison.Ordinal)
            && (view.Status != FederationConnectionStatus.Draft || !string.Equals(observed, view.LastProviderDigest, StringComparison.Ordinal));
        return expired || newDrift;
    }
}

/// <summary>
/// The one Identity application service around federation provider I/O. It is not a MediatR handler: it sends
/// top-level requests through <see cref="ISender"/>, each in its own frame and transaction, and calls the provider
/// and the egress fetcher only between them, when no database transaction is open (ADR-0099). Controllers stay
/// thin and call this service; nothing else holds <see cref="IFederationProvider"/>.
/// </summary>
public sealed partial class FederationOperationRunner(ISender sender, IFederationProvider provider, IFederationEgressFetcher egress,
    FederationOperationPolicy policy, IGuidFactory ids, FederationOperationBudgets budgets,
    ILogger<FederationOperationRunner>? logger = null)
{
    private const int MaximumUrlLength = 2048;

    public async Task<Result<FederationRun>> ConfigureAsync(FederationConfigureInput input, long? expectedVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!Shape(input, creating: expectedVersion is null)) return Fail<FederationRun>(FederationErrors.Validation);
        if (!await policy.EntitledAsync(input.Protocol, cancellationToken)) return Fail<FederationRun>(FederationErrors.Disabled);
        var resolved = await ResolveAsync(input, cancellationToken);
        if (resolved.IsFailure) return Result<FederationRun>.Fail(resolved.Error);
        var configuration = resolved.Value;
        var begun = await StepAsync(new BeginConfigureFederationCommand(expectedVersion, input.Protocol, input.DisplayName, input.Source,
            configuration is FederationOidcConfiguration oidc ? oidc.Issuer : ((FederationSamlConfiguration)configuration).EntityId,
            (configuration as FederationOidcConfiguration)?.ClientId, FederationDigest.Configuration(configuration), input.Secret is not null),
            cancellationToken);
        return begun.IsFailure ? Result<FederationRun>.Fail(begun.Error)
            : await ProviderThenCompleteAsync(begun.Value, configuration, input.Secret, cancellationToken);
    }

    public async Task<Result<FederationRun>> RotateSecretAsync(long expectedVersion, FederationClientSecret secret, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(secret);
        var begun = await StepAsync(new BeginRotateFederationSecretCommand(expectedVersion), cancellationToken);
        return begun.IsFailure ? Result<FederationRun>.Fail(begun.Error) : await ProviderThenCompleteAsync(begun.Value, null, secret, cancellationToken);
    }

    public Task<Result<FederationRun>> RenameAsync(long expectedVersion, string displayName, CancellationToken cancellationToken) =>
        BeginThenWriteAsync(new BeginRenameFederationCommand(expectedVersion, displayName), cancellationToken);

    /// <summary>The Begin refuses an unentitled protocol before anything is pending; the egress guard runs before the enabling write.</summary>
    public Task<Result<FederationRun>> StartTestAsync(long expectedVersion, CancellationToken cancellationToken) =>
        BeginThenWriteAsync(new BeginFederationTestStartCommand(expectedVersion), cancellationToken);

    public Task<Result<FederationRun>> DisableAsync(long expectedVersion, CancellationToken cancellationToken) =>
        BeginThenWriteAsync(new BeginDisableFederationCommand(expectedVersion), cancellationToken);

    public Task<Result<FederationRun>> DeleteAsync(long expectedVersion, CancellationToken cancellationToken) =>
        BeginThenWriteAsync(new BeginDeleteFederationCommand(expectedVersion), cancellationToken);

    public async Task<Result<FederationRun>> EnableAsync(long expectedVersion, CancellationToken cancellationToken)
    {
        var enabled = await StepAsync(new EnableFederationCommand(expectedVersion), cancellationToken);
        return enabled.IsFailure ? Result<FederationRun>.Fail(enabled.Error) : Result.Ok(new FederationRun(enabled.Value));
    }

    /// <summary>
    /// Any current administrator settles a pending operation by readback. Configure completes only when the nonsecret
    /// readback equals the stored desired digest; an interrupted Rotate cannot be verified and asks for a resubmit, and so
    /// does a test start, which cannot be resumed into an open test.
    /// </summary>
    public async Task<Result<FederationRun>> ResumeAsync(long expectedVersion, CancellationToken cancellationToken)
    {
        var resumed = await StepAsync(new ResumeFederationOperationCommand(expectedVersion), cancellationToken);
        if (resumed.IsFailure) return Result<FederationRun>.Fail(resumed.Error);
        var pending = resumed.Value;
        string? observed;
        try
        {
            using var budget = Budget(budgets.Provider, cancellationToken);
            var owner = policy.Owner(pending.ConnectionId, pending.Alias);
            observed = FederationDigest.Readback(owner, await provider.ReadAsync(owner, budget.Token));
        }
        catch (Exception failure)
        {
            return await CompleteUncertainAsync(pending, failure);
        }
        if (observed is null) return await CompleteAsync(pending, FederationApplyOutcome.Uncertain, null, null, null);
        var matches = string.Equals(observed, pending.DesiredDigest, StringComparison.Ordinal);
        return pending.Kind switch
        {
            FederationPendingKind.RotateSecret => await CompleteAsync(pending, FederationApplyOutcome.Failed, observed, null,
                FederationFailureReason.ResubmitRequired),
            FederationPendingKind.Configure when !matches => await CompleteAsync(pending, FederationApplyOutcome.Failed, observed, null,
                FederationFailureReason.ResubmitRequired),
            _ when !matches => await CompleteAsync(pending, FederationApplyOutcome.Failed, observed, null, FederationFailureReason.Drift),
            // The test attempt belongs only to the server-side owner that started the test (ADR-0099 Amendment 6), and a
            // browser-driven Resume is not that owner. A lost start therefore settles as a failure: the connection stays in
            // Draft, the administrator starts again, and the next readback disables a broker found enabled.
            FederationPendingKind.TestStart => await CompleteAsync(pending, FederationApplyOutcome.Failed, observed, null,
                FederationFailureReason.ResubmitRequired),
            _ => await CompleteAsync(pending, FederationApplyOutcome.Applied, observed, null, null),
        };
    }

    /// <summary>
    /// Activate's state transition makes no provider write: its readback and egress check run before its state transaction.
    /// An expired window or new drift found there begins the corrective disabling write, applied before this returns
    /// (ADR-0099 Amendment 4).
    /// </summary>
    public async Task<Result<FederationRun>> ActivateAsync(long expectedVersion, CancellationToken cancellationToken)
    {
        var observation = await ObserveAsync(expectedVersion, cancellationToken);
        if (observation.IsFailure) return Result<FederationRun>.Fail(observation.Error);
        var (view, readback, observed) = observation.Value;
        if (!await policy.EntitledAsync(view.Protocol, cancellationToken)) return Fail<FederationRun>(FederationErrors.Disabled);
        if (observed is null) return Fail<FederationRun>(FederationErrors.Unavailable);
        if (string.Equals(observed, view.DesiredDigest, StringComparison.Ordinal))
        {
            var admitted = await AdmitEndpointsAsync(readback.State!.Configuration, cancellationToken);
            if (admitted is not null) return Fail<FederationRun>(admitted == FederationEgressStatus.Refused
                ? FederationErrors.BusinessRule : FederationErrors.Unavailable);
        }
        return await SettleCorrectiveAsync(await StepAsync(new ActivateFederationCommand(expectedVersion, observed), cancellationToken),
            cancellationToken);
    }

    /// <summary>
    /// The test result, reported by the BFF's server-side federation_test callback for the attempt it holds; the HTTP route
    /// admits only a token carrying the federation.test_record scope (ADR-0099 Amendment 6). The readback precedes the
    /// record; a failure begins the corrective disabling write.
    /// </summary>
    public async Task<Result<FederationRun>> RecordTestResultAsync(long expectedVersion, Guid attempt, bool passed, CancellationToken cancellationToken)
    {
        var observation = await ObserveAsync(expectedVersion, cancellationToken);
        if (observation.IsFailure) return Result<FederationRun>.Fail(observation.Error);
        return await SettleCorrectiveAsync(await StepAsync(new RecordFederationTestResultCommand(expectedVersion, attempt, passed,
            observation.Value.Observed), cancellationToken), cancellationToken);
    }

    /// <summary>
    /// The Studio detail load: one database read, at most one provider readback under the request deadline, and, when the
    /// readback shows an expired window, new drift or a writable broker left enabled while the connection admits none,
    /// a recorded reconcile whose corrective disabling write is applied before the reread (ADR-0099 § Provider writes:
    /// "disabled at the next operation or readback"). A pending operation is not read through; a readback that holds the
    /// connection's state writes nothing.
    /// </summary>
    public async Task<Result<FederationConnectionDetail>> ReadAsync(CancellationToken cancellationToken)
    {
        var read = await StepAsync(new GetFederationConnectionQuery(), cancellationToken);
        if (read.IsFailure) return Result<FederationConnectionDetail>.Fail(read.Error);
        // ADR-0099 § Lifecycle: an entitlement lapse refuses sessions and hides the option at once, and the provider broker is
        // disabled by the next operation or readback. This is that readback: the ordinary Disable, with its own MUST audit row,
        // attributed to the administrator whose read found the lapse. Only an Active connection is disabled: a Draft or Disabled
        // one advertises nothing, and a test window ends on its own.
        if (read.Value.Connection is { Pending: null, Status: FederationConnectionStatus.Active } lapsed
            && !await policy.EntitledAsync(lapsed.Protocol, cancellationToken))
        {
            var result = await BeginThenWriteAsync(new BeginDisableFederationCommand(lapsed.Version), cancellationToken);
            ReportCorrection(lapsed.ConnectionId, result);
            read = await StepAsync(new GetFederationConnectionQuery(), cancellationToken);
            if (read.IsFailure) return Result<FederationConnectionDetail>.Fail(read.Error);
        }
        if (read.Value.Connection is not { Pending: null } view)
            return Result.Ok(new FederationConnectionDetail(read.Value.Connection, FederationProviderObservation.NotRead));
        var owner = policy.Owner(view.ConnectionId, view.Alias);
        var readback = await ReadProviderAsync(owner, cancellationToken);
        var observed = FederationDigest.Readback(owner, readback);
        // A refused Configure can leave a different configuration enabled. Only the enabled flag may change.
        var held = RewritableConfiguration(owner, readback, view.Protocol);
        var strayEnabled = view.Status is FederationConnectionStatus.Draft or FederationConnectionStatus.Disabled
            && readback.State is { Enabled: true } && held is not null;
        if (!strayEnabled && !policy.RequiresReconciliation(view, observed))
            return Result.Ok(new FederationConnectionDetail(view, CompareSavedConfiguration(view, observed)));

        var reconciled = await StepAsync(new ReconcileFederationConnectionCommand(view.Version, observed, held), cancellationToken);
        if (reconciled.IsFailure)
        {
            if (logger is not null) CorrectionFailed(logger, view.ConnectionId, "Refused");
            return Result.Ok(new FederationConnectionDetail(view, FederationProviderObservation.Unavailable));
        }
        var receipt = reconciled.Value;
        if (receipt.Corrective is { } corrective)
        {
            var correction = await ApplyAndObserveAsync(corrective, null, null, cancellationToken);
            ReportCorrection(view.ConnectionId, correction.Run);
            receipt = correction.Run.Value?.Receipt;
            observed = correction.Observed;
        }
        var reread = await StepAsync(new GetFederationConnectionQuery(), cancellationToken);
        if (reread.IsFailure) return Result<FederationConnectionDetail>.Fail(reread.Error);
        var current = reread.Value.Connection;
        var driftRecorded = reconciled.Value.Outcome == FederationResultKind.Drift;
        return Result.Ok(new FederationConnectionDetail(current, AfterReconciliation(current, receipt, observed, driftRecorded)));
    }

    // Never attach an observation to a different revision, or reuse the match that triggered expiry.
    private static FederationProviderObservation AfterReconciliation(FederationConnectionView? current, FederationOperationReceipt? receipt,
        string? observed, bool driftRecorded)
    {
        if (current is null) return FederationProviderObservation.NotRead;
        if (current.Pending is not null || receipt is null || receipt.ConnectionId != current.ConnectionId || receipt.Version != current.Version
            || receipt.Outcome is FederationResultKind.Superseded or FederationResultKind.Pending or FederationResultKind.Uncertain)
            return FederationProviderObservation.Unavailable;
        // ADR-0099: the owner sees newly recorded drift even if this load also corrected it.
        if (driftRecorded && observed is not null) return FederationProviderObservation.Drift;
        return CompareSavedConfiguration(current, observed);
    }

    private static FederationProviderObservation CompareSavedConfiguration(FederationConnectionView view, string? observed)
    {
        if (observed is null) return FederationProviderObservation.Unavailable;
        // A corrective disable targets the configuration the provider holds. Its
        // desired digest can therefore differ from the one saved by the tenant.
        var expected = FederationDigest.Desired(view.Alias, view.Protocol, view.ConfigurationDigest,
            view.DisplayName, FederationMapping.ProviderEnabled(view.Status));
        return string.Equals(observed, expected, StringComparison.Ordinal)
            ? FederationProviderObservation.Matches : FederationProviderObservation.Drift;
    }

    private void ReportCorrection(Guid connectionId, Result<FederationRun> result)
    {
        if (logger is null) return;
        if (result.IsFailure) CorrectionFailed(logger, connectionId, "Refused");
        else if (result.Value.Receipt.Outcome != FederationResultKind.Applied)
            CorrectionFailed(logger, connectionId, result.Value.Receipt.Outcome.ToString());
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Federation correction for {ConnectionId} returned {Outcome}.")]
    private static partial void CorrectionFailed(ILogger logger, Guid connectionId, string outcome);

    private async Task<Result<FederationRun>> BeginThenWriteAsync(IRequest<Result<FederationPendingOperation>> begin, CancellationToken cancellationToken)
    {
        var begun = await StepAsync(begin, cancellationToken);
        return begun.IsFailure ? Result<FederationRun>.Fail(begun.Error) : await ProviderThenCompleteAsync(begun.Value, null, null, cancellationToken);
    }

    private async Task<Result<FederationRun>> ProviderThenCompleteAsync(FederationPendingOperation pending, FederationBrokerConfiguration? configuration,
        FederationClientSecret? secret, CancellationToken cancellationToken) =>
        (await ApplyAndObserveAsync(pending, configuration, secret, cancellationToken)).Run;

    /// <summary>
    /// Apply and verify within the same provider budget. Carry the final observation only as far as the
    /// detail response. A definitive refusal preserves the pre-write state but confirms no new provider digest.
    /// </summary>
    private async Task<(Result<FederationRun> Run, string? Observed)> ApplyAndObserveAsync(FederationPendingOperation pending,
        FederationBrokerConfiguration? configuration, FederationClientSecret? secret, CancellationToken cancellationToken)
    {
        FederationApplyOutcome outcome;
        string? observed;
        FederationFailureReason? reason;
        Guid? attempt;
        try
        {
            using var budget = Budget(budgets.Provider, cancellationToken);
            (outcome, observed, reason) = await ProviderAsync(pending, policy.Owner(pending.ConnectionId, pending.Alias), configuration, secret, budget.Token, cancellationToken);
            attempt = outcome == FederationApplyOutcome.Applied && pending.Kind == FederationPendingKind.TestStart ? ids.NewUuidV7() : null;
        }
        catch (Exception failure)
        {
            return (await CompleteUncertainAsync(pending, failure), null);
        }
        var confirmed = reason == FederationFailureReason.ProviderRefused ? null : observed;
        return (await CompleteAsync(pending, outcome, confirmed, attempt, reason), observed);
    }

    private async Task<(FederationApplyOutcome, string?, FederationFailureReason?)> ProviderAsync(FederationPendingOperation pending,
        FederationBrokerOwner owner, FederationBrokerConfiguration? configuration, FederationClientSecret? secret, CancellationToken budget,
        CancellationToken request)
    {
        if (pending.Kind == FederationPendingKind.Delete)
            return await SettleAsync(await provider.DeleteAsync(owner, budget), pending, owner, budget);
        string? before = null;
        if (configuration is null)
        {
            var current = await provider.ReadAsync(owner, budget);
            before = FederationDigest.Readback(owner, current);
            // A full-state rewrite requires the owned configuration the Begin recorded.
            var held = RewritableConfiguration(owner, current, pending.Protocol);
            if (held is null || current.State is null || !string.Equals(held, pending.ConfigurationDigest, StringComparison.Ordinal))
                return RefusedRewrite(current.Status, before);
            configuration = current.State.Configuration;
        }
        if (pending.Kind == FederationPendingKind.TestStart)
        {
            var admitted = await AdmitEndpointsAsync(configuration, request);
            if (admitted is not null) return (FederationApplyOutcome.Failed, null, admitted == FederationEgressStatus.Refused
                ? FederationFailureReason.EgressRefused : FederationFailureReason.EgressUnavailable);
        }
        var enabled = pending.Kind == FederationPendingKind.TestStart || pending.Kind == FederationPendingKind.Rename && pending.Enabled;
        var state = new FederationBrokerState(owner, pending.DisplayName, enabled, configuration);
        // The write is exactly the state the Begin committed to; anything else is refused before the provider sees it.
        if (!string.Equals(FederationDigest.Desired(state), pending.DesiredDigest, StringComparison.Ordinal))
            return (FederationApplyOutcome.Failed, null, FederationFailureReason.Drift);
        var written = await provider.ApplyAsync(new FederationBrokerWrite(state, secret), budget);
        return await SettleAsync(written, pending, owner, budget, before);
    }

    private static (FederationApplyOutcome, string?, FederationFailureReason?) RefusedRewrite(FederationReadbackStatus status,
        string? observed) => status switch
        {
            FederationReadbackStatus.Unavailable => (FederationApplyOutcome.Failed, null, FederationFailureReason.ProviderUnavailable),
            FederationReadbackStatus.Foreign => (FederationApplyOutcome.Failed, null, FederationFailureReason.OwnerMismatch),
            _ => (FederationApplyOutcome.Failed, observed, FederationFailureReason.Drift),
        };

    private async Task<(FederationApplyOutcome, string?, FederationFailureReason?)> SettleAsync(FederationProviderResult written,
        FederationPendingOperation pending, FederationBrokerOwner owner, CancellationToken budget, string? before = null)
    {
        switch (written.Status)
        {
            case FederationProviderStatus.Refused: return (FederationApplyOutcome.Failed, before, FederationFailureReason.ProviderRefused);
            case FederationProviderStatus.Foreign: return (FederationApplyOutcome.Failed, null, FederationFailureReason.OwnerMismatch);
            case FederationProviderStatus.Applied: break;
            default: return (FederationApplyOutcome.Uncertain, null, null);
        }
        // Applied means the readback equalled the desired digest; anything else is drift, not success.
        var observed = FederationDigest.Readback(owner, await provider.ReadAsync(owner, budget));
        if (observed is null) return (FederationApplyOutcome.Uncertain, null, null);
        return string.Equals(observed, pending.DesiredDigest, StringComparison.Ordinal)
            ? (FederationApplyOutcome.Applied, observed, null)
            : (FederationApplyOutcome.Failed, observed, FederationFailureReason.Drift);
    }

    /// <summary>Complete on a detached token: a client abort still settles. A refused Complete leaves the operation pending.</summary>
    private async Task<Result<FederationRun>> CompleteAsync(FederationPendingOperation pending, FederationApplyOutcome outcome, string? observed,
        Guid? attempt, FederationFailureReason? reason)
    {
        using var detached = new CancellationTokenSource(budgets.Complete);
        Result<FederationOperationReceipt> completed;
        try
        {
            completed = await sender.Send(new CompleteFederationOperationCommand(pending.ConnectionId, pending.OperationId, outcome, observed,
                attempt, outcome == FederationApplyOutcome.Failed ? reason : null), detached.Token);
        }
        catch (OperationCanceledException)
        {
            completed = Fail<FederationOperationReceipt>(FederationErrors.Unavailable);
        }
        if (completed.IsFailure)
            return Result.Ok(new FederationRun(new FederationOperationReceipt(pending.ConnectionId, pending.Version, FederationResultKind.Pending)));
        return Result.Ok(new FederationRun(completed.Value, completed.Value.Outcome == FederationResultKind.Applied ? attempt : null));
    }

    private async Task<Result<(FederationConnectionView View, FederationBrokerReadback Readback, string? Observed)>> ObserveAsync(
        long expectedVersion, CancellationToken cancellationToken)
    {
        var read = await StepAsync(new GetFederationConnectionQuery(), cancellationToken);
        if (read.IsFailure) return Result<(FederationConnectionView, FederationBrokerReadback, string?)>.Fail(read.Error);
        if (read.Value.Connection is not { } view) return Fail<(FederationConnectionView, FederationBrokerReadback, string?)>("lockey_not_found");
        if (view.Version != expectedVersion) return Fail<(FederationConnectionView, FederationBrokerReadback, string?)>(FederationErrors.Concurrency);
        var owner = policy.Owner(view.ConnectionId, view.Alias);
        var readback = await ReadProviderAsync(owner, cancellationToken);
        return Result.Ok((view, readback, FederationDigest.Readback(owner, readback)));
    }

    /// <summary>One readback under the provider budget; an overrun or a provider fault is unavailable, a client abort propagates.</summary>
    private async Task<FederationBrokerReadback> ReadProviderAsync(FederationBrokerOwner owner, CancellationToken cancellationToken)
    {
        using var budget = Budget(budgets.Provider, cancellationToken);
        try { return await provider.ReadAsync(owner, budget.Token); }
        catch (Exception failure) when (IsProviderFault(failure) && !cancellationToken.IsCancellationRequested)
        {
            return FederationBrokerReadback.Unavailable;
        }
    }

    /// <summary>
    /// A failed or expired test, or a detail-load readback, began a corrective disabling write in its own transaction:
    /// apply and complete it, and report the step's outcome with the settled version.
    /// </summary>
    private async Task<Result<FederationRun>> SettleCorrectiveAsync(Result<FederationOperationReceipt> step, CancellationToken cancellationToken)
    {
        if (step.IsFailure) return Result<FederationRun>.Fail(step.Error);
        var receipt = step.Value;
        if (receipt.Corrective is not { } corrective) return Result.Ok(new FederationRun(receipt));
        var written = await ProviderThenCompleteAsync(corrective, null, null, cancellationToken);
        if (written.IsFailure) return Result<FederationRun>.Fail(written.Error);
        return Result.Ok(new FederationRun(receipt with { Version = written.Value.Receipt.Version, Corrective = null }));
    }

    /// <summary>
    /// The configuration digest of an owned, mapper-free, conforming broker of this protocol, which a full-state rewrite
    /// starts from; null for any other readback. It need not equal the connection's configuration.
    /// </summary>
    private static string? RewritableConfiguration(FederationBrokerOwner owner, FederationBrokerReadback readback, FederationBrokerProtocol protocol) =>
        readback.Status == FederationReadbackStatus.Present && readback.State is { } state && state.Owner == owner
        && readback.MapperCount == 0 && readback.ProfileConforms && state.Protocol == protocol
            ? FederationDigest.Configuration(state.Configuration) : null;

    // ADR-0099 Amendment 9 §7. After a committed Begin or Resume even an unexpected fault
    // needs a detached Complete and its own MUST row. Never retry Complete inside the catch.
    private async Task<Result<FederationRun>> CompleteUncertainAsync(FederationPendingOperation pending, Exception failure)
    {
        var run = await CompleteAsync(pending, FederationApplyOutcome.Uncertain, null, null, null);
        if (logger is not null && !IsProviderFault(failure)) UnexpectedFault(logger, pending.ConnectionId);
        return run;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Unexpected federation operation failure for {ConnectionId}.")]
    private static partial void UnexpectedFault(ILogger logger, Guid connectionId);

    // Before Begin, only known transport and boundary failures translate to unavailable.
    private static bool IsProviderFault(Exception failure) =>
        failure is ProviderException or InfrastructureException or HttpRequestException or IOException
            or TimeoutException or OperationCanceledException;

    /// <summary>The address-class guard over every endpoint the provider will contact; null when all are admitted.</summary>
    private async Task<FederationEgressStatus?> AdmitEndpointsAsync(FederationBrokerConfiguration configuration, CancellationToken cancellationToken)
    {
        using var budget = Budget(budgets.Egress, cancellationToken);
        try
        {
            foreach (var endpoint in configuration.Endpoints)
            {
                var admitted = await egress.CheckEndpointAsync(endpoint, budget.Token);
                if (admitted.Status != FederationEgressStatus.Admitted) return admitted.Status;
            }
            return null;
        }
        catch (Exception failure) when (IsProviderFault(failure) && !cancellationToken.IsCancellationRequested)
        {
            return FederationEgressStatus.Unavailable;
        }
    }

    /// <summary>Configure's egress: discovery then JWKS, or metadata, or manual endpoints, all inside one 3-second budget.</summary>
    private async Task<Result<FederationBrokerConfiguration>> ResolveAsync(FederationConfigureInput input, CancellationToken cancellationToken)
    {
        using var budget = Budget(budgets.Egress, cancellationToken);
        try
        {
            var resolved = input.Protocol == FederationBrokerProtocol.Oidc
                ? await ResolveOidcAsync(input, budget.Token)
                : await ResolveSamlAsync(input, budget.Token);
            if (resolved.IsFailure) return resolved;
            var configuration = resolved.Value;
            foreach (var endpoint in configuration.Endpoints.Where(endpoint => configuration is not FederationOidcConfiguration oidc
                || endpoint != oidc.JwksEndpoint))
            {
                var admitted = await egress.CheckEndpointAsync(endpoint, budget.Token);
                if (admitted.Status != FederationEgressStatus.Admitted) return Egress<FederationBrokerConfiguration>(admitted.Status);
            }
            return Result.Ok(configuration);
        }
        catch (Exception failure) when (IsProviderFault(failure) && !cancellationToken.IsCancellationRequested)
        {
            return Fail<FederationBrokerConfiguration>(FederationErrors.Unavailable);
        }
    }

    private async Task<Result<FederationBrokerConfiguration>> ResolveOidcAsync(
        FederationConfigureInput input, CancellationToken cancellationToken)
    {
        string issuer;
        Uri authorization, token, jwks;
        Uri? userInfo;
        if (input.Source == FederationSource.DiscoveryUrl)
        {
            var discovery = await egress.FetchOidcDiscoveryAsync(input.DocumentUrl!, cancellationToken);
            if (discovery.Status != FederationEgressStatus.Admitted) return Egress<FederationBrokerConfiguration>(discovery.Status);
            (issuer, authorization, token, jwks, userInfo) = (discovery.Value!.Issuer, discovery.Value.AuthorizationEndpoint,
                discovery.Value.TokenEndpoint, discovery.Value.JwksEndpoint, discovery.Value.UserInfoEndpoint);
            if (!Issuer(issuer) || !Https(authorization) || !Https(token) || !Https(jwks) || userInfo is not null && !Https(userInfo))
                return Fail<FederationBrokerConfiguration>(FederationErrors.Validation);
        }
        else (issuer, authorization, token, jwks, userInfo) = (input.IssuerOrEntityId!, input.AuthorizationEndpoint!, input.TokenEndpoint!,
            input.JwksEndpoint!, input.UserInfoEndpoint);
        var keys = await egress.FetchJwksAsync(jwks, cancellationToken);
        if (keys.Status != FederationEgressStatus.Admitted) return Egress<FederationBrokerConfiguration>(keys.Status);
        if (keys.Value!.SigningKeyCount < 1) return Fail<FederationBrokerConfiguration>(FederationErrors.Validation);
        return Result.Ok<FederationBrokerConfiguration>(new FederationOidcConfiguration(issuer, input.ClientId!, input.ClientAuthentication, authorization, token, jwks, userInfo));
    }

    private async Task<Result<FederationBrokerConfiguration>> ResolveSamlAsync(
        FederationConfigureInput input, CancellationToken cancellationToken)
    {
        string entity;
        Uri singleSignOn;
        ImmutableArray<string> certificates;
        if (input.Source == FederationSource.MetadataUrl)
        {
            var metadata = await egress.FetchSamlMetadataAsync(input.DocumentUrl!, cancellationToken);
            if (metadata.Status != FederationEgressStatus.Admitted) return Egress<FederationBrokerConfiguration>(metadata.Status);
            (entity, singleSignOn, certificates) = (metadata.Value!.EntityId, metadata.Value.SingleSignOnEndpoint, metadata.Value.SigningCertificates);
            if (!VisibleAscii(entity) || !Https(singleSignOn) || !Certificates(certificates))
                return Fail<FederationBrokerConfiguration>(FederationErrors.Validation);
        }
        else (entity, singleSignOn, certificates) = (input.IssuerOrEntityId!, input.SingleSignOnEndpoint!, input.SigningCertificates);
        return Result.Ok<FederationBrokerConfiguration>(new FederationSamlConfiguration(entity, singleSignOn, certificates));
    }

    private static bool Shape(FederationConfigureInput input, bool creating)
    {
        if (!Enum.IsDefined(input.Protocol) || !Enum.IsDefined(input.Source) || !Enum.IsDefined(input.ClientAuthentication)
            || input.SigningCertificates.IsDefault || creating && input.DisplayName is null)
            return false;
        var document = input.Source != FederationSource.Manual;
        if (document != (input.DocumentUrl is not null) || input.DocumentUrl is { } url && !Https(url)) return false;
        return input.Protocol == FederationBrokerProtocol.Oidc
            ? OidcShape(input, creating, document) : SamlShape(input, document);
    }

    private static bool OidcShape(FederationConfigureInput input, bool creating, bool document)
    {
        if (input.Source == FederationSource.MetadataUrl || !VisibleAscii(input.ClientId, 255) || input.SingleSignOnEndpoint is not null
            || !input.SigningCertificates.IsEmpty || creating && input.Secret is null)
            return false;
        return document
            ? input.IssuerOrEntityId is null && input.AuthorizationEndpoint is null && input.TokenEndpoint is null
                && input.JwksEndpoint is null && input.UserInfoEndpoint is null
            : Issuer(input.IssuerOrEntityId) && Https(input.AuthorizationEndpoint) && Https(input.TokenEndpoint)
                && Https(input.JwksEndpoint) && (input.UserInfoEndpoint is null || Https(input.UserInfoEndpoint));
    }

    private static bool SamlShape(FederationConfigureInput input, bool document)
    {
        if (input.Source == FederationSource.DiscoveryUrl || input.ClientId is not null || input.Secret is not null
            || input.AuthorizationEndpoint is not null || input.TokenEndpoint is not null || input.JwksEndpoint is not null
            || input.UserInfoEndpoint is not null)
            return false;
        return document
            ? input.IssuerOrEntityId is null && input.SingleSignOnEndpoint is null && input.SigningCertificates.IsEmpty
            : VisibleAscii(input.IssuerOrEntityId) && Https(input.SingleSignOnEndpoint) && Certificates(input.SigningCertificates);
    }

    private static bool Certificates(ImmutableArray<string> certificates) => !certificates.IsDefault
        && certificates.Length is >= 1 and <= FederationCertificates.MaximumCount
        && certificates.All(certificate => FederationCertificates.Fingerprint(certificate) is not null)
        && certificates.Select(FederationCertificates.Fingerprint).Distinct(StringComparer.Ordinal).Count() == certificates.Length;

    /// <summary>An OIDC issuer has no query, fragment or userinfo; the aggregate and the storage CHECK refuse the same.</summary>
    private static bool Issuer(string? value) => VisibleAscii(value) && Uri.TryCreate(value, UriKind.Absolute, out var issuer)
        && issuer.Scheme == Uri.UriSchemeHttps && issuer.UserInfo.Length == 0 && value.IndexOfAny(['?', '#']) < 0;

    private static bool Https(Uri? value) => value is { IsAbsoluteUri: true } uri && uri.Scheme == Uri.UriSchemeHttps
        && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 && uri.OriginalString.Length <= MaximumUrlLength;

    private static bool VisibleAscii(string? value, int maximum = MaximumUrlLength) => value is { Length: > 0 } text
        && text.Length <= maximum && text.All(character => character is >= '!' and <= '~');

    private async Task<Result<T>> StepAsync<T>(IRequest<Result<T>> request, CancellationToken cancellationToken)
    {
        using var step = Budget(budgets.DatabaseStep, cancellationToken);
        try { return await sender.Send(request, step.Token); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Fail<T>(FederationErrors.Unavailable);
        }
    }

    private static CancellationTokenSource Budget(TimeSpan limit, CancellationToken cancellationToken)
    {
        var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(limit);
        return budget;
    }

    private static Result<T> Egress<T>(FederationEgressStatus status) =>
        Fail<T>(status == FederationEgressStatus.Refused ? FederationErrors.Validation : FederationErrors.Unavailable);

    private static Result<T> Fail<T>(string key) => Result<T>.Fail(new Error(LocalizedMessage.Of(key)));
}
