using FluentAssertions;
using Xunit;

namespace LearnStack.Tests.Integration.TenancyIdentity;

public sealed class DeferredRealmTests
{
    [Fact]
    public async Task An_unused_collection_starts_and_releases_nothing()
    {
        var realm = new DeferredRealm(() => throw new InvalidOperationException(), () => throw new InvalidOperationException());
        await realm.CloseAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(realm.EnsureStartedAsync);
    }

    [Fact]
    public async Task Overlapping_requests_share_startup_and_cleanup_waits_for_it_exactly_once()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var starts = 0;
        var releases = 0;
        var realm = new DeferredRealm(() => { starts++; return started.Task; }, () => { releases++; return Task.CompletedTask; });
        var first = realm.EnsureStartedAsync();
        realm.EnsureStartedAsync().Should().BeSameAs(first);
        var close = realm.CloseAsync();
        close.IsCompleted.Should().BeFalse();
        releases.Should().Be(0);
        await Assert.ThrowsAsync<ObjectDisposedException>(realm.EnsureStartedAsync);
        started.SetResult();
        await first;
        await close;
        await realm.CloseAsync();
        starts.Should().Be(1);
        releases.Should().Be(1);
    }

    [Fact]
    public async Task Startup_failure_is_retained_and_partial_resources_are_released()
    {
        var starts = 0;
        var releases = 0;
        var realm = new DeferredRealm(() => { starts++; throw new InvalidOperationException(); },
            () => { releases++; return Task.CompletedTask; });
        await Assert.ThrowsAsync<InvalidOperationException>(realm.EnsureStartedAsync);
        await Assert.ThrowsAsync<InvalidOperationException>(realm.EnsureStartedAsync);
        await Assert.ThrowsAsync<InvalidOperationException>(realm.CloseAsync);
        starts.Should().Be(1);
        releases.Should().Be(1);
    }

    [Fact]
    public async Task Failed_teardown_remains_a_failure()
    {
        var realm = new DeferredRealm(() => Task.CompletedTask, () => throw new InvalidOperationException());
        await realm.EnsureStartedAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(realm.CloseAsync);
        await Assert.ThrowsAsync<InvalidOperationException>(realm.CloseAsync);
    }
}
