using System.Collections.Concurrent;

namespace ServisIlan.Api.Infrastructure.Abuse;

/// <summary>
/// SMS hattının bellekteki küçük durumu (sayaç DEĞİL; sayaçlar PostgreSQL'dedir): (1) sağlayıcı gecikmesinin hareketli
/// ortalaması (SMS gitmeyen yolların yanıt süresini gönderen yola yaklaştırmak için), (2) uyarı günlüklerinin seyreltilmesi.
/// </summary>
public sealed class SmsRuntime(TimeProvider clock)
{
    private static readonly TimeSpan MaxPadding = TimeSpan.FromSeconds(3);

    private readonly ConcurrentDictionary<string, DateTimeOffset> lastAlert = new();
    private readonly object gate = new();
    private double averageMilliseconds;

    /// <summary>Gönderim süresini hareketli ortalamaya katar (ağırlık: yeni ölçüm %20).</summary>
    public void RecordSendDuration(TimeSpan duration)
    {
        lock (gate)
        {
            var ms = Math.Min(duration.TotalMilliseconds, MaxPadding.TotalMilliseconds);
            averageMilliseconds = averageMilliseconds == 0 ? ms : (averageMilliseconds * 0.8) + (ms * 0.2);
        }
    }

    /// <summary>SMS GÖNDERİLMEYEN (engelli numara vb.) yolun, gönderen yola benzer sürede dönmesi için beklenecek süre.</summary>
    public TimeSpan TypicalSendDuration
    {
        get
        {
            lock (gate)
            {
                return TimeSpan.FromMilliseconds(averageMilliseconds);
            }
        }
    }

    /// <summary>Aynı uyarının günlüğe çok sık yazılmasını önler (saldırı sırasında günlük şişmesin).</summary>
    public bool ShouldAlert(string key, TimeSpan every)
    {
        var now = clock.GetUtcNow();
        var allowed = false;
        lastAlert.AddOrUpdate(
            key,
            _ =>
            {
                allowed = true;
                return now;
            },
            (_, previous) =>
            {
                if (now - previous < every)
                {
                    return previous;
                }

                allowed = true;
                return now;
            });
        return allowed;
    }
}
