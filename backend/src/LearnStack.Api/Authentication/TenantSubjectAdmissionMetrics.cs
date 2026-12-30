using System.Diagnostics.Metrics;

namespace LearnStack.Api.Authentication;

/// <summary>Closed, identity-free admission and sticky cleanup-fault signals.</summary>
internal sealed class TenantSubjectAdmissionMetrics : IDisposable
{
    internal const string MeterName = "LearnStack.Api";
    internal const string RejectedCounterName = "learnstack_tenant_subject_admission_rejected_total";
    internal const string CleanupFailedCounterName = "learnstack_tenant_subject_cleanup_failed_total";
    private readonly Meter? _owned;
    private readonly Counter<long> _rejected;
    private readonly Counter<long> _cleanupFailed;

    // The host owns factory meters. Standalone test limiters own their meter.
    internal TenantSubjectAdmissionMetrics(IMeterFactory? factory)
    {
        var meter = factory?.Create(MeterName);
        if (meter is null)
        {
            _owned = new Meter(MeterName);
            meter = _owned;
        }
        _rejected = meter.CreateCounter<long>(RejectedCounterName);
        _cleanupFailed = meter.CreateCounter<long>(CleanupFailedCounterName);
    }

    public void Dispose() => _owned?.Dispose();

    internal void RecordRejected(SubjectAdmissionOutcome outcome)
    {
        var reason = outcome switch
        {
            SubjectAdmissionOutcome.QuotaExhausted => "quota",
            SubjectAdmissionOutcome.RegistryCapacity => "registry_capacity",
            SubjectAdmissionOutcome.RegistryFault => "registry_fault",
            _ => throw new ArgumentOutOfRangeException(nameof(outcome)),
        };
        _rejected.Add(1, new KeyValuePair<string, object?>("reason", reason));
    }

    internal void RecordCleanupFailure() => _cleanupFailed.Add(1);
}
