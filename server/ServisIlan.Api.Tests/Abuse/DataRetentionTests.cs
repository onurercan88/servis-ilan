using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Maintenance;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Abuse;

/// <summary>Bakım işi eski kayıtları siler, yenilerine dokunmaz. Zaman TestClock'tan gelir.</summary>
public class DataRetentionTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Old_rows_are_deleted_and_recent_rows_are_kept()
    {
        var now = factory.Clock.GetUtcNow();
        var (userId, _) = await factory.SeedUserAsync();
        var marker = Guid.NewGuid().ToString("N");

        await factory.WithDbAsync(async db =>
        {
            db.SmsSendLogs.AddRange(
                new SmsSendLog { PhoneHash = marker + "old", Network = "n", CreatedAt = now - TimeSpan.FromDays(8), Result = SmsSendResult.Sent },
                new SmsSendLog { PhoneHash = marker + "new", Network = "n", CreatedAt = now - TimeSpan.FromDays(6), Result = SmsSendResult.Sent });
            db.OtpChallenges.AddRange(
                new OtpChallenge { Phone = "5000000011", CodeHash = new byte[32], CreatedAt = now - TimeSpan.FromDays(3), ExpiresAt = now - TimeSpan.FromDays(2) },
                new OtpChallenge { Phone = "5000000012", CodeHash = new byte[32], CreatedAt = now - TimeSpan.FromHours(2), ExpiresAt = now - TimeSpan.FromHours(1) });
            db.AuthTokens.AddRange(
                new AuthToken { TokenHash = TokenCodec.Hash(TokenCodec.Generate()), UserId = userId, CreatedAt = now - TimeSpan.FromDays(200), LastUsedAt = now - TimeSpan.FromDays(100), ExpiresAt = now - TimeSpan.FromDays(31) },
                new AuthToken { TokenHash = TokenCodec.Hash(TokenCodec.Generate()), UserId = userId, CreatedAt = now - TimeSpan.FromDays(200), LastUsedAt = now - TimeSpan.FromDays(100), ExpiresAt = now + TimeSpan.FromDays(10), RevokedAt = now - TimeSpan.FromDays(40) },
                new AuthToken { TokenHash = TokenCodec.Hash(TokenCodec.Generate()), UserId = userId, CreatedAt = now - TimeSpan.FromDays(40), LastUsedAt = now, ExpiresAt = now - TimeSpan.FromDays(5) });
            db.UsageCounters.AddRange(
                new UsageCounter { Bucket = "t", Subject = marker + "old", WindowStart = now.AddDays(-3), Count = 1, ExpiresAt = now.AddDays(-2) },
                new UsageCounter { Bucket = "t", Subject = marker + "new", WindowStart = now, Count = 1, ExpiresAt = now.AddDays(1) });
            await db.SaveChangesAsync();
        });

        RetentionReport report;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            report = await scope.ServiceProvider.GetRequiredService<DataRetentionJob>().RunAsync(CancellationToken.None);
        }

        Assert.Equal(1, report.SmsLogs);
        Assert.Equal(1, report.OtpChallenges);
        Assert.Equal(2, report.AuthTokens);
        Assert.Equal(1, report.UsageCounters);

        await factory.WithDbAsync(async db =>
        {
            Assert.False(await db.SmsSendLogs.AnyAsync(l => l.PhoneHash == marker + "old"));
            Assert.True(await db.SmsSendLogs.AnyAsync(l => l.PhoneHash == marker + "new"));
            Assert.False(await db.OtpChallenges.AnyAsync(c => c.Phone == "5000000011"));
            Assert.True(await db.OtpChallenges.AnyAsync(c => c.Phone == "5000000012"));
            Assert.False(await db.UsageCounters.AnyAsync(c => c.Subject == marker + "old"));
            Assert.True(await db.UsageCounters.AnyAsync(c => c.Subject == marker + "new"));
            // Süresi 5 gün önce dolan anahtar 30 günlük saklama içinde: durur. Aktif kullanıcının anahtarı da.
            Assert.True(await db.AuthTokens.AnyAsync(t => t.UserId == userId && t.ExpiresAt == now - TimeSpan.FromDays(5)));
        });
    }

    [Fact]
    public async Task Running_twice_is_harmless()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var job = scope.ServiceProvider.GetRequiredService<DataRetentionJob>();
        await job.RunAsync(CancellationToken.None);
        var second = await job.RunAsync(CancellationToken.None);
        Assert.Equal(new RetentionReport(0, 0, 0, 0), second);
    }

    [Fact]
    public async Task Background_service_is_registered_but_disabled_in_tests_so_it_cannot_race_with_them()
    {
        var hosted = factory.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>();
        Assert.Contains(hosted, h => h is DataRetentionService);
        var options = factory.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<ServisIlan.Api.Infrastructure.Options.MaintenanceOptions>>();
        Assert.False(options.Value.Enabled);
        await Task.CompletedTask;
    }
}
