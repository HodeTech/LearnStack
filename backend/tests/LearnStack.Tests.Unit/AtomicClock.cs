using LearnStack.SharedKernel.Time;

namespace LearnStack.Tests.Unit;

/// <summary>
/// A clock the race test can advance from one thread while others read it.
/// <see cref="FixedClock"/> stores a <see cref="DateTimeOffset"/> in a plain
/// field, and reads of one are not atomic — a torn value would make the test
/// fail for a reason that has nothing to do with the store.
/// </summary>
internal sealed class AtomicClock(DateTimeOffset origin) : IClock
{
    private long _ticks = origin.UtcTicks;

    public DateTimeOffset UtcNow => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);

    public void Advance(TimeSpan delta) => Interlocked.Add(ref _ticks, delta.Ticks);
}
