using System.Net;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Sms;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Auth;

/// <summary>
/// Kod SMS'ten ÖNCE (gönderim hakkı alındıktan sonra) kaydedilir: kayıt başarısız olursa SMS hiç gitmez, SMS başarısız olursa kayıt silinir
/// ve önceki geçerli kod yeniden en yeni olur. Sınıra takılan istek hiçbir şeye dokunmaz. Her test kendi (gevşek) sunucusunu kurar.
/// </summary>
public class OtpStoreBeforeSendTests
{
    private static ConfiguredApiFactory NewFactory() => new("Testing");

    [Fact]
    public async Task The_code_is_already_stored_when_the_sms_goes_out()
    {
        using var f = NewFactory();
        var phone = TestData.NewPhone();
        bool? storedWhileSending = null;
        SmsSendResult? logWhileSending = null;
        f.Sms.WhileSending = async _ =>
        {
            storedWhileSending = await f.WithDbAsync(db => db.OtpChallenges.AnyAsync(c => c.Phone == phone));
            logWhileSending = await f.WithDbAsync(db => db.SmsSendLogs.Select(l => l.Result).SingleAsync());
        };

        using var response = await f.CreateClient().OtpAsync(phone);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(storedWhileSending);
        Assert.Equal(SmsSendResult.Queued, logWhileSending);
        Assert.Equal(SmsSendResult.Sent, await f.WithDbAsync(db => db.SmsSendLogs.Select(l => l.Result).SingleAsync()));
    }

    [Fact]
    public async Task When_the_code_cannot_be_stored_no_sms_is_sent_the_log_row_says_before_send_failed_and_a_later_request_works()
    {
        using var f = NewFactory();
        var phone = TestData.NewPhone();
        _ = f.Services;

        // Veritabanının bu tabloya yazamadığı durumu benzetir (doygunluk, kopma): yeni satırlar reddedilir.
        await f.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE otp_challenges ADD CONSTRAINT ci_yazma_kapali CHECK (false) NOT VALID"));
        using var failed = await f.CreateClient().OtpAsync(phone);

        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Equal(0, f.Sms.Count);
        var log = await f.WithDbAsync(db => db.SmsSendLogs.AsNoTracking().SingleAsync());
        // SMS hiç gitmediği için satır Blocked yazılır (hiçbir sayaca girmez); Failed yalnızca sağlayıcı hatası içindir.
        Assert.Equal(SmsSendResult.Blocked, log.Result);
        Assert.Equal("before_send_failed", log.Reason);
        Assert.Equal(0, await f.WithDbAsync(db => db.OtpChallenges.CountAsync()));

        await f.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE otp_challenges DROP CONSTRAINT ci_yazma_kapali"));
        using var ok = await f.CreateClient().OtpAsync(phone);
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        Assert.Equal(1, f.Sms.Count);
        var code = f.Sms.LastCodeFor(phone)!;
        using var login = await f.CreateClient().PostJsonAsync("/api/auth/login", new { phone, code });
        Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);   // kod doğrulandı; numara kayıtlı değil
    }

    [Fact]
    public async Task A_code_that_could_not_be_stored_does_not_use_up_any_sms_limit_because_no_sms_was_sent()
    {
        // Her sınır tek hakka indirilir: ilk satır SAYILSAYDI hemen yeniden deneme bekleme, 5 dk, ağ, telefon+ağ ya da genel tavanda takılırdı.
        using var f = new ConfiguredApiFactory("Testing", s =>
        {
            s["Abuse:Sms:ResendCooldownSeconds"] = "60";
            s["Abuse:Sms:PhonePer5Minutes"] = "1";
            s["Abuse:Sms:NetworkPerHour"] = "1";
            s["Abuse:Sms:PhonePerNetworkPerDay"] = "1";
            s["Sms:HourlyLimit"] = "1";
        });
        var phone = TestData.NewPhone();
        _ = f.Services;

        await f.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE otp_challenges ADD CONSTRAINT ci_yazma_kapali CHECK (false) NOT VALID"));
        using var failed = await f.CreateClient().OtpAsync(phone);
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Equal(0, f.Sms.Count);

        await f.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE otp_challenges DROP CONSTRAINT ci_yazma_kapali"));
        using var retry = await f.CreateClient().OtpAsync(phone);
        Assert.Equal(HttpStatusCode.NoContent, retry.StatusCode);
        Assert.Equal(1, f.Sms.Count);

        // Sınırlar gerçekten etkin (test boş değil): gerçekten giden SMS hakkı harcar (burada önce genel tavan, 503).
        using var third = await f.CreateClient().OtpAsync(phone);
        await third.ExpectSmsUnavailableAsync();
        Assert.Equal(1, f.Sms.Count);

        // Harcanan yalnızca gerçekten giden SMS'tir; gönderim öncesi başarısız satır tutulur ama saymaz.
        var rows = await f.WithDbAsync(db => db.SmsSendLogs.AsNoTracking().OrderBy(l => l.CreatedAt).ThenBy(l => l.Id).Select(l => new { l.Result, l.Reason }).ToListAsync());
        Assert.Contains(rows, r => r.Result == SmsSendResult.Blocked && r.Reason == "before_send_failed");
        Assert.Equal(1, rows.Count(r => r.Result == SmsSendResult.Sent));
    }

    [Fact]
    public async Task A_failed_sms_deletes_the_unsent_code_so_the_previous_valid_code_works_again()
    {
        using var f = NewFactory();
        var phone = TestData.NewPhone();
        var client = f.CreateClient();
        var previous = await f.RequestCodeAsync(client, phone);

        f.Sms.FailWith = new SmsSendException("sağlayıcı zaman aşımı");
        using var failed = await client.OtpAsync(phone);
        await failed.ExpectSmsUnavailableAsync();

        Assert.Equal(1, await f.WithDbAsync(db => db.OtpChallenges.CountAsync(c => c.Phone == phone)));
        Assert.Equal(1, await f.WithDbAsync(db => db.OtpChallenges.CountAsync(c => c.Phone == phone && c.UsedAt == null)));
        Assert.Equal(1, f.Sms.Count);
        Assert.Equal(1, await f.WithDbAsync(db => db.SmsSendLogs.CountAsync(l => l.Result == SmsSendResult.Failed)));

        using var register = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(phone, previous));
        Assert.Equal(HttpStatusCode.OK, register.StatusCode);
    }

    [Fact]
    public async Task A_new_code_closes_the_older_ones_after_the_sms_went_out_and_only_the_newest_works()
    {
        using var f = NewFactory();
        var phone = TestData.NewPhone();
        var client = f.CreateClient();
        var first = await f.RequestCodeAsync(client, phone);
        var second = await f.RequestCodeAsync(client, phone);

        Assert.Equal(2, await f.WithDbAsync(db => db.OtpChallenges.CountAsync(c => c.Phone == phone)));
        Assert.Equal(1, await f.WithDbAsync(db => db.OtpChallenges.CountAsync(c => c.Phone == phone && c.UsedAt == null)));

        if (first != second)
        {
            using var old = await client.PostJsonAsync("/api/auth/login", new { phone, code = first });
            Assert.Equal(HttpStatusCode.BadRequest, old.StatusCode);
        }

        using var current = await client.PostJsonAsync("/api/auth/login", new { phone, code = second });
        Assert.Equal(HttpStatusCode.NotFound, current.StatusCode);   // kod doğrulandı; numara kayıtlı değil
    }

    [Fact]
    public async Task A_slow_older_request_that_finishes_last_does_not_close_the_newer_code()
    {
        using var f = NewFactory();
        var phone = TestData.NewPhone();
        var slowStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSlow = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        f.Sms.WhileSending = async token =>
        {
            // Yalnızca ilk gönderim (yavaş olan) bekler; ikincisi hemen biter.
            if (Interlocked.Increment(ref calls) == 1)
            {
                slowStarted.TrySetResult();
                await releaseSlow.Task.WaitAsync(TimeSpan.FromSeconds(30), token);
            }
        };

        // Kod SMS'ten ÖNCE kaydedildiğinden iki istek üst üste binebilir: ilkinin kodu kayıtlı, SMS'i sürüyor.
        var slow = f.CreateClient().OtpAsync(phone);
        await slowStarted.Task.WaitAsync(TimeSpan.FromSeconds(30));

        // İkinci istek sonradan kaydedilir (daha YENİ) ve önce biter; ilkinin kodunu kapatır.
        f.Clock.Advance(TimeSpan.FromSeconds(1));
        using var fast = await f.CreateClient().OtpAsync(phone);
        Assert.Equal(HttpStatusCode.NoContent, fast.StatusCode);
        var newest = f.Sms.LastCodeFor(phone)!;

        releaseSlow.SetResult();
        using var slowResponse = await slow;
        Assert.Equal(HttpStatusCode.NoContent, slowResponse.StatusCode);

        // Yavaş istek EN SON bitti ve "eski kodları kapat" adımını çalıştırdı: kendinden YENİ olan kodu kapatmamış olmalı
        // (kapatsaydı en yeni kod kapalı kalır, hiçbir kod çalışmazdı).
        var challenges = await f.WithDbAsync(db => db.OtpChallenges.AsNoTracking().Where(c => c.Phone == phone).OrderBy(c => c.CreatedAt).ToListAsync());
        Assert.Equal(2, challenges.Count);
        Assert.NotNull(challenges[0].UsedAt);
        Assert.Null(challenges[1].UsedAt);

        using var login = await f.CreateClient().PostJsonAsync("/api/auth/login", new { phone, code = newest });
        Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);   // kod doğrulandı; numara kayıtlı değil
    }

    [Fact]
    public async Task A_request_stopped_by_a_limit_stores_nothing_and_cannot_shadow_the_valid_code()
    {
        using var f = new StrictConfiguredApiFactory();
        var phone = TestData.NewPhone();
        var victim = f.ClientFrom();
        var code = await f.RequestCodeAsync(victim, phone);

        using var attack = await f.ClientFrom().OtpAsync(phone);
        await attack.ExpectRateLimitedAsync();

        Assert.Equal(1, await f.WithDbAsync(db => db.OtpChallenges.CountAsync(c => c.Phone == phone)));
        using var register = await victim.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(phone, code));
        Assert.Equal(HttpStatusCode.OK, register.StatusCode);
    }
}
