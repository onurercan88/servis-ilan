namespace ServisIlan.Api.Tests.Infrastructure;

/// <summary>Ayarlanabilir sahte saat. Sunucu zamanı (token süresi, SMS pencereleri...) buradan okur.</summary>
public sealed class TestClock : TimeProvider
{
    private readonly object gate = new();
    private DateTimeOffset now = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow()
    {
        lock (gate)
        {
            return now;
        }
    }

    public void Advance(TimeSpan by)
    {
        lock (gate)
        {
            now += by;
        }
    }

    public void Set(DateTimeOffset value)
    {
        lock (gate)
        {
            now = value.ToUniversalTime();
        }
    }
}
