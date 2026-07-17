namespace Galacdick.Tests;

/// <summary>Часы с замороженным «сейчас» — для тестов границы игровых суток GameDay.</summary>
public sealed class FakeClock(DateTimeOffset utcNow) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => utcNow;
}
