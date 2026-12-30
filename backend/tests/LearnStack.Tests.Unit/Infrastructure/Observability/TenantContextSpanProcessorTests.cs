using System.Diagnostics;
using FluentAssertions;
using LearnStack.Infrastructure.Observability;
using LearnStack.SharedKernel.Identifiers;
using LearnStack.SharedKernel.Jobs;
using LearnStack.SharedKernel.Tenancy;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LearnStack.Tests.Unit.Infrastructure.Observability;

/// <summary>
/// Backs the catalogue entry
/// TenantContextSpanProcessor_DoesNotThrow_When_Context_Missing
/// (ADR-0032 § Sub-decision 10). The processor must no-op when the
/// singleton accessor is null — auto-instrumentation libraries create
/// warm-up activities before any handler scope opens.
/// </summary>
public sealed class TenantContextSpanProcessorTests
{
    [Fact]
    public async Task Accessor_flows_only_within_its_own_host()
    {
        using var first = new ServiceCollection().AddLearnStackObservabilityServices().BuildServiceProvider();
        using var second = new ServiceCollection().AddLearnStackObservabilityServices().BuildServiceProvider();
        var accessor = first.GetRequiredService<ITenantContextAccessor>();
        accessor.Current = UnresolvedTenantContext.Instance;
        await Task.Yield();

        first.GetRequiredService<ITenantContextAccessor>().Current.Should().BeSameAs(UnresolvedTenantContext.Instance);
        second.GetRequiredService<ITenantContextAccessor>().Current.Should().BeNull();
    }

    [Fact]
    public void Recipient_submission_root_ignores_ambient_context_but_its_child_is_enriched()
    {
        var tenant = TenantId.From(Guid.CreateVersion7());
        using var processor = new TenantContextSpanProcessor(new TestAccessor(
            new TestTenantContext(true, tenant, null, null, "request", "education")));
        using var source = new ActivitySource(BackgroundJobTraceNames.Source);
        using var listener = new ActivityListener
        {
            ShouldListenTo = candidate => ReferenceEquals(candidate, source),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
        };
        ActivitySource.AddActivityListener(listener);
        using var root = source.StartActivity(BackgroundJobTraceNames.RecipientSubmission)!;
        processor.OnStart(root);
        root.GetTagItem("tenant.id").Should().BeNull();
        root.GetTagItem("correlation.id").Should().BeNull();
        using var child = source.StartActivity("route")!;
        processor.OnStart(child);
        child.GetTagItem("tenant.id").Should().Be(tenant.Value.ToString());
    }

    [Fact]
    public void OnStart_DoesNotThrow_When_Accessor_Current_Is_Null()
    {
        var accessor = new TestAccessor(current: null);
        var processor = new TenantContextSpanProcessor(accessor);

        using var activity = new Activity("warm-up");
        activity.Start();

        var act = () => processor.OnStart(activity);

        act.Should().NotThrow();
    }

    [Fact]
    public void OnStart_Enriches_Activity_When_Context_Is_Resolved()
    {
        var tenantId = Guid.Parse("018f4d40-1234-7000-8000-000000000001");
        var organizationId = Guid.Parse("018f4d40-1234-7000-8000-000000000002");
        var userId = UserId.From(Guid.Parse("018f4d40-1234-7000-8000-000000000003"));

        var accessor = new TestAccessor(new TestTenantContext(
            IsResolved: true,
            TenantId: TenantId.From(tenantId),
            OrganizationId: OrganizationId.From(organizationId),
            UserId: userId,
            CorrelationId: "00-aabbccdd-eeff0011-01",
            ModuleName: "education"));

        var processor = new TenantContextSpanProcessor(accessor);
        using var activity = new Activity("test-span");
        activity.Start();

        processor.OnStart(activity);

        // OTel attribute types are string / long / double / bool / array.
        // The processor projects Guid via ToString() (default "D" format)
        // so the wire format is stable across exporters — review-2 fix.
        activity.GetTagItem("tenant.id").Should().Be(tenantId.ToString());
        activity.GetTagItem("organization.id").Should().Be(organizationId.ToString());
        activity.GetTagItem("user.id").Should().Be(userId.Value.ToString());
        activity.GetTagItem("correlation.id").Should().Be("00-aabbccdd-eeff0011-01");
        activity.GetTagItem("module").Should().Be("education");
    }

    [Fact]
    public void OnStart_DoesNotEnrich_TenantTags_When_Context_Is_Unresolved()
    {
        var accessor = new TestAccessor(UnresolvedTenantContext.Instance);
        var processor = new TenantContextSpanProcessor(accessor);

        using var activity = new Activity("unresolved");
        activity.Start();

        var act = () => processor.OnStart(activity);

        act.Should().NotThrow();
        activity.GetTagItem("tenant.id").Should().BeNull();
    }

    private sealed class TestAccessor(ITenantContext? current) : ITenantContextAccessor
    {
        public ITenantContext? Current { get; set; } = current;
    }

    private sealed record TestTenantContext(
        bool IsResolved,
        TenantId TenantId,
        OrganizationId? OrganizationId,
        UserId? UserId,
        string? CorrelationId,
        string? ModuleName) : ITenantContext;
}
