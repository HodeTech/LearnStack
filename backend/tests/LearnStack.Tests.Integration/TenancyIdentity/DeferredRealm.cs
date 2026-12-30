using Xunit;

namespace LearnStack.Tests.Integration.TenancyIdentity;

// xUnit constructs collection fixtures even on shards containing only
// private realms. The first actual consumer owns the startup wait. Failure
// stays visible to every consumer and teardown joins any outstanding start.
internal sealed class DeferredRealm(Func<Task> start, Func<Task> release)
{
    private readonly Lock _gate = new();
    private Task? _startup;
    private Task? _cleanup;

    internal Task EnsureStartedAsync()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_cleanup is not null, this);
            return _startup ??= StartAsync();
        }
    }

    private async Task StartAsync() => await start();

    internal Task CloseAsync()
    {
        lock (_gate) return _cleanup ??= CloseAsync(_startup);
    }

    private async Task CloseAsync(Task? startup)
    {
        if (startup is null) return;
        try { await startup; }
        finally { await release(); }
    }
}

public sealed class SharedRealmFixture : IAsyncLifetime, IAsyncDisposable
{
    private readonly KeycloakFixture _provider = new();
    private readonly DeferredRealm _realm;

    public SharedRealmFixture() => _realm = new(_provider.InitializeAsync, _provider.DisposeAsync);

    public Task InitializeAsync() => Task.CompletedTask;

    internal async Task<KeycloakFixture> GetAsync()
    {
        await _realm.EnsureStartedAsync();
        return _provider;
    }

    public Task DisposeAsync() => _realm.CloseAsync();
    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();
}
