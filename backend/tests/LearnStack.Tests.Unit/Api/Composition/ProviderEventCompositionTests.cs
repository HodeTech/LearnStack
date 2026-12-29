using FluentAssertions;
using LearnStack.Api.Composition;
using LearnStack.Api.Identity;
using LearnStack.Infrastructure.Identity.ProviderEvents;
using LearnStack.SharedKernel.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;

namespace LearnStack.Tests.Unit.Api.Composition;

public sealed class ProviderEventCompositionTests
{
    [Fact]
    public async Task Private_health_exposes_retirement_backlog_and_recovers_only_after_it_drains()
    {
        var services = new ServiceCollection();
        services.AddMetrics();
        await using var provider = services.BuildServiceProvider();
        var health = new ProviderEventMirrorHealth(provider.GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>());
        var now = DateTimeOffset.UtcNow;
        var current = new ProviderEventHealthState(false, false, now, now, []);
        health.Observe(current with { RetirableReceipts = 105, RetirableProblems = 205, OldestRetirementOverdueSeconds = 123 }, true);
        var overdue = await health.CheckHealthAsync(new());
        overdue.Status.Should().Be(HealthStatus.Unhealthy);
        overdue.Data["retirement_receipts_count"].Should().Be(105L);
        overdue.Data["retirement_problems_count"].Should().Be(205L);
        overdue.Data["retirement_overdue_seconds"].Should().Be(123d);
        health.Observe(current, true);
        (await health.CheckHealthAsync(new())).Status.Should().Be(HealthStatus.Healthy);
        health.ProductionFailed();
        health.Observe(current, true);
        (await health.CheckHealthAsync(new())).Status.Should().Be(HealthStatus.Unhealthy,
            "retirement success cannot conceal an unrelated production ownership failure");
    }

    [Fact]
    public async Task Machine_source_is_one_lazy_owned_singleton_and_publication_uses_fresh_scopes()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var connection = new NpgsqlConnectionStringBuilder
        { Host = "192.0.2.1", Database = "owned_not_opened", Username = "learnstack_identity_ingress", Password = Guid.NewGuid().ToString("N") };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["ConnectionStrings:IdentityIngress"] = connection.ConnectionString }).Build();
        services.AddLearnStackProviderEventMirror(configuration);
        services.AddLearnStackProviderEventMirror(configuration);
        services.Single(descriptor => descriptor.ServiceType == typeof(ProviderEventIntakeSource)).Lifetime.Should().Be(ServiceLifetime.Singleton);
        services.Single(descriptor => descriptor.ServiceType == typeof(IIdentityEventProvider)).Lifetime.Should().Be(ServiceLifetime.Singleton);
        services.Single(descriptor => descriptor.ServiceType == typeof(ProviderEventProductionBinding)).Lifetime.Should().Be(ServiceLifetime.Scoped);
        services.Where(descriptor => descriptor.ServiceType == typeof(IHostedService)
            && descriptor.ImplementationType == typeof(ProviderEventMirrorService)).Should().ContainSingle();
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        var source = provider.GetRequiredService<ProviderEventIntakeSource>();
        provider.GetRequiredService<ProviderEventIntakeSource>().Should().BeSameAs(source);
        source.IsQualified.Should().BeFalse("construction creates no connector or authority qualification");
        provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations
            .Where(registration => registration.Name == ProviderEventMirrorHealth.Name).Should().ContainSingle();
    }

    [Theory]
    [InlineData("Retry:Enabled", "true")]
    [InlineData("Retry:MaxRetryAttempts", "1")]
    [InlineData("Timeout:Enabled", "false")]
    [InlineData("Timeout:TotalSeconds", "5.1")]
    [InlineData("CircuitBreaker:Enabled", "false")]
    [InlineData("CircuitBreaker:MinimumThroughput", "101")]
    [InlineData("Bulkhead:MaxConcurrency", "2")]
    [InlineData("Bulkhead:QueueLength", "1")]
    public void Unsafe_mirror_overrides_are_refused_at_startup(string option, string value)
    {
        Action register = () => Register(option, value);
        register.Should().Throw<InvalidOperationException>().WithMessage("*mirror policy*");
    }

    [Theory]
    [InlineData("Timeout:TotalSeconds", "2.5")]
    [InlineData("CircuitBreaker:MinimumThroughput", "5")]
    public void Bounded_mirror_overrides_compose(string option, string value) => Register(option, value);

    [Fact]
    public void The_pipeline_does_not_rebind_settings_after_admission()
    {
        var changing = new ChangingTimeout();
        var configuration = new ConfigurationBuilder().Add(changing).Build();
        new ServiceCollection().AddLearnStackProviderEventMirror(configuration);
        changing.Reads.Should().Be(1);
    }

    private sealed class ChangingTimeout : ConfigurationProvider, IConfigurationSource
    {
        private const string Key = "Resilience:identityEvents:Timeout:TotalSeconds";
        internal int Reads { get; private set; }
        public IConfigurationProvider Build(IConfigurationBuilder builder) => this;
        public override void Load() => Data[Key] = "4";
        public override bool TryGet(string key, out string? value)
        {
            var found = base.TryGet(key, out value);
            if (found && key == Key && ++Reads > 1) value = "90";
            return found;
        }
    }

    private static void Register(string option, string value)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { [$"Resilience:identityEvents:{option}"] = value }).Build();
        new ServiceCollection().AddLearnStackProviderEventMirror(configuration);
    }
}
