using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Auth;

/// <summary>
/// SMS sağlayıcıya gittikten sonra istemci bağlantısı koparsa işin geri kalanı yine tamamlanmalı.
/// Gerçek Kestrel: bağlantının kopması sunucuda RequestAborted'ı tetikler (TestServer'da istemci yanıtı beklemeye devam eder).
///
/// KAPSAM (dürüst): kod artık SMS'ten ÖNCE kaydedilir; yani "kod kayıtlı mı" sorusu bağlantı kopmasından bağımsızdır ve tek başına bu testin
/// konusu olamaz. Test, kopmadan SONRA yapılan işleri sınar: (1) sağlayıcı çağrısına istek iptal belirteci verilmez (verilseydi bekleyen
/// gönderim iptalle düşer ve satır Failed olurdu), (2) günlük satırı Sent olarak sonuçlanır, (3) eski kod kapatılır (SMS'ten sonra çalışan
/// adım istek iptaline bağlanmaz) ve en yeni kod kullanılabilir kalır. Bu üçünden biri isteğin iptal belirtecine bağlanırsa test kırılır.
/// </summary>
public class OtpCancellationTests
{
    [Fact]
    public async Task A_client_that_disconnects_while_the_sms_is_being_sent_still_gets_the_send_completed_and_the_older_code_closed()
    {
        using var factory = new KestrelApiFactory();
        var phone = TestData.NewPhone();

        // Eski kod: kapatma adımının yapacak işi olsun diye önce normal bir istek tamamlanır.
        var older = await factory.RequestCodeAsync(factory.CreateClient(), phone);
        Assert.Equal(1, await factory.WithDbAsync(db => db.OtpChallenges.CountAsync(c => c.Phone == phone && c.UsedAt == null)));

        var sending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        factory.Sms.WhileSending = async token =>
        {
            sending.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(30), token);
        };

        try
        {
            using var disconnect = new CancellationTokenSource();
            var request = factory.CreateClient().PostAsJsonAsync("/api/auth/otp", new { phone }, disconnect.Token);
            await sending.Task.WaitAsync(TimeSpan.FromSeconds(30));
            await disconnect.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request.WaitAsync(TimeSpan.FromSeconds(30)));
            await Task.Delay(500);   // kopmanın sunucuya ulaşması için
        }
        finally
        {
            release.TrySetResult();
        }

        // (1) + (2): gönderim iptal edilmeden bitti ve satır Sent oldu.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (await factory.WithDbAsync(db => db.SmsSendLogs.CountAsync(l => l.Result == SmsSendResult.Sent)) != 2)
        {
            Assert.True(DateTime.UtcNow < deadline, "Gönderilen SMS sonuçlandırılmadı.");
            await Task.Delay(25);
        }

        Assert.Equal(0, await factory.WithDbAsync(db => db.SmsSendLogs.CountAsync(l => l.Result == SmsSendResult.Failed || l.Result == SmsSendResult.Queued)));

        // (3): SMS'ten sonra çalışan "eski kodları kapat" adımı da bağlantı kopmasından etkilenmedi (yalnızca en yeni kod açık).
        while (await factory.WithDbAsync(db => db.OtpChallenges.CountAsync(c => c.Phone == phone && c.UsedAt == null)) != 1)
        {
            Assert.True(DateTime.UtcNow < deadline, "Eski kod kapatılmadı.");
            await Task.Delay(25);
        }

        Assert.True(await factory.WithDbAsync(db => db.OtpChallenges.AnyAsync(c => c.Phone == phone)), "Gönderilen SMS'in kodu kaydedilmedi.");
        var code = factory.Sms.LastCodeFor(phone)!;
        if (code != older)
        {
            using var old = await factory.CreateClient().PostAsJsonAsync("/api/auth/login", new { phone, code = older });
            Assert.Equal(HttpStatusCode.BadRequest, old.StatusCode);
        }

        using var login = await factory.CreateClient().PostAsJsonAsync("/api/auth/login", new { phone, code });
        Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);   // kod doğrulandı; numara kayıtlı değil
    }
}
