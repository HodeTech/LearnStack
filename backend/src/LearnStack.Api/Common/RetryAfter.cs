using System.Globalization;
using Microsoft.AspNetCore.Http;

namespace LearnStack.Api.Common;

/// <summary>
/// The <c>Retry-After</c> every 503 carries, set on both Problem Details paths.
/// </summary>
/// <remarks>
/// <para>
/// Preserve an operation-specific delay. The Problem Details writers use the same
/// default when a 503 has no explicit retry guidance.
/// </para>
/// <para>
/// The fallback is thirty seconds: the provider circuit breaker's default break duration
/// (<c>ResilienceOptions.CircuitBreaker.BreakDurationSeconds</c>), so a client that honours
/// the header does not return while the breaker that refused it is still open. It is a hint
/// about when a retry is worth making, not a promise the dependency is back by then.
/// </para>
/// </remarks>
internal static class RetryAfter
{
    public const int ServiceUnavailableSeconds = 30;

    public static void Apply(HttpResponse response, int? status)
    {
        ArgumentNullException.ThrowIfNull(response);

        if (status == StatusCodes.Status503ServiceUnavailable
            && string.IsNullOrEmpty(response.Headers.RetryAfter))
        {
            response.Headers.RetryAfter = ServiceUnavailableSeconds.ToString(CultureInfo.InvariantCulture);
        }
    }
}
