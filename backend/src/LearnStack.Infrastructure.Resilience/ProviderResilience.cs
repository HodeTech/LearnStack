using System.Threading.RateLimiting;
using LearnStack.SharedKernel.Errors;
using LearnStack.SharedKernel.Resilience;
using Polly;
using Polly.CircuitBreaker;
using Polly.RateLimiting;
using Polly.Retry;
using Polly.Timeout;

namespace LearnStack.Infrastructure.Resilience;

/// <summary>
/// Default <see cref="IProviderResilience{TPort}"/> implementation that
/// assembles a Polly v8 <see cref="ResiliencePipeline"/> from the supplied
/// <see cref="ResilienceOptions"/>. Per ADR-0032 § Sub-decision 5 every
/// provider adapter consumes one of these in its constructor and routes
/// outbound calls through <see cref="Pipeline"/>.
/// </summary>
/// <remarks>
/// The pipeline order — retry → circuit breaker → timeout → bulkhead — is
/// the Polly recommended ordering: retries see the underlying failure;
/// the breaker opens against sustained failure ratios; the timeout bounds
/// a single attempt; the bulkhead caps concurrent in-flight calls so a
/// slow upstream cannot starve the host. Retry and the circuit breaker
/// apply when the exception is a non-client <see cref="ProviderException"/>,
/// a transient <see cref="InfrastructureException"/>, or a
/// <see cref="TimeoutRejectedException"/> raised by this pipeline's own
/// timeout strategy (Standards 09 § Retry vs. Don't Retry lists timeouts as
/// retryable). Polly's timeout strategy signals its own elapsed timeout via
/// <see cref="TimeoutRejectedException"/>, not <see cref="OperationCanceledException"/>,
/// so genuine caller-initiated cancellation is never mistaken for a
/// retryable timeout.
/// </remarks>
internal sealed class ProviderResilience<TPort> : IProviderResilience<TPort>
    where TPort : class
{
    public ProviderResilience(string portName, ResilienceOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(portName);
        ArgumentNullException.ThrowIfNull(options);

        // Polly 8.5 validates these inclusive ranges after conversion. Reject out-of-range
        // seconds first so overflow and sub-tick rounding cannot change the failure mode.
        const double MaximumSeconds = 86_400;
        if (options.Retry is not { MaxRetryAttempts: >= 0, DelaySeconds: >= 0 and <= MaximumSeconds }
            || options.Timeout is not { TotalSeconds: >= 0.010 and <= MaximumSeconds }
            || options.CircuitBreaker is not
            {
                FailureRatio: > 0 and <= 1, MinimumThroughput: >= 2,
                SamplingDurationSeconds: >= 0.5 and <= MaximumSeconds, BreakDurationSeconds: >= 0.5 and <= MaximumSeconds
            }
            || options.Bulkhead is { MaxConcurrency: <= 0 } or { QueueLength: < 0 })
            throw new ArgumentException("Provider resilience settings are outside their allowed range.", nameof(options));

        PortName = portName;
        Pipeline = BuildPipeline(options);
    }

    public ResiliencePipeline Pipeline { get; }

    public string PortName { get; }

    private static ResiliencePipeline BuildPipeline(ResilienceOptions options)
    {
        var builder = new ResiliencePipelineBuilder();

        if (options.Retry.Enabled && options.Retry.MaxRetryAttempts > 0)
        {
            builder.AddRetry(new RetryStrategyOptions
            {
                ShouldHandle = new PredicateBuilder()
                    .Handle<InfrastructureException>()
                    .Handle<ProviderException>(static ex => !ex.IsClientError)
                    .Handle<TimeoutRejectedException>(),
                MaxRetryAttempts = options.Retry.MaxRetryAttempts,
                Delay = TimeSpan.FromSeconds(options.Retry.DelaySeconds),
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = options.Retry.UseJitter,
            });
        }

        if (options.CircuitBreaker.Enabled)
        {
            builder.AddCircuitBreaker(new CircuitBreakerStrategyOptions
            {
                ShouldHandle = new PredicateBuilder()
                    .Handle<InfrastructureException>()
                    .Handle<ProviderException>(static ex => !ex.IsClientError)
                    .Handle<TimeoutRejectedException>(),
                FailureRatio = options.CircuitBreaker.FailureRatio,
                SamplingDuration = TimeSpan.FromSeconds(options.CircuitBreaker.SamplingDurationSeconds),
                MinimumThroughput = options.CircuitBreaker.MinimumThroughput,
                BreakDuration = TimeSpan.FromSeconds(options.CircuitBreaker.BreakDurationSeconds),
            });
        }

        if (options.Timeout.Enabled)
        {
            builder.AddTimeout(new TimeoutStrategyOptions
            {
                Timeout = TimeSpan.FromSeconds(options.Timeout.TotalSeconds),
            });
        }

        // Bulkhead — Polly v8 maps "bulkhead" onto the rate-limiter
        // strategy backed by System.Threading.RateLimiting.ConcurrencyLimiter.
        if (options.Bulkhead is { } bulkhead)
        {
            builder.AddRateLimiter(new RateLimiterStrategyOptions
            {
                DefaultRateLimiterOptions = new ConcurrencyLimiterOptions
                {
                    PermitLimit = bulkhead.MaxConcurrency,
                    QueueLimit = bulkhead.QueueLength,
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                },
            });
        }

        return builder.Build();
    }
}
