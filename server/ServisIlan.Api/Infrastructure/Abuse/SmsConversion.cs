using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;

namespace ServisIlan.Api.Infrastructure.Abuse;

/// <summary>Penceredeki gönderilmiş OTP sayısı ve bunlardan doğrulananlar.</summary>
public readonly record struct SmsConversionMeasure(int Sent, int Verified)
{
    /// <summary>Doğrulanan / gönderilen (gönderim yoksa 1: henüz kötü bir işaret yok).</summary>
    public double Rate => Sent == 0 ? 1.0 : (double)Verified / Sent;
}

/// <summary>
/// SMS dönüşüm oranı: gönderilen kodların kaçı doğru girildi (<see cref="OtpChallenge.VerifiedAt"/>)? Sabit kodlu
/// hesaplar SMS göndermez, SmsSendLog satırı yoktur: oranlara girmezler. Sağlayıcı hatası (Failed) gönderim sayılmaz
/// (sağlayıcı kesintisi devre kesiciyi açmasın).
/// </summary>
internal static class SmsConversion
{
    public static async Task<SmsConversionMeasure> MeasureAsync(AppDbContext db, SmsKind kind, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var sent = db.SmsSendLogs.AsNoTracking()
            .Where(l => l.Kind == kind && l.Result == SmsSendResult.Sent && l.CreatedAt > since);
        var total = await sent.CountAsync(cancellationToken);
        if (total == 0)
        {
            return new SmsConversionMeasure(0, 0);
        }

        var verified = await db.OtpChallenges.AsNoTracking()
            .CountAsync(c => c.VerifiedAt != null && sent.Any(l => l.ChallengeId == c.Id), cancellationToken);
        return new SmsConversionMeasure(total, verified);
    }
}
