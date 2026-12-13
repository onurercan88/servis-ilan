using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Auth;

/// <summary>
/// SMS sağlayıcıya gittikten sonra istemci bağlantısı koparsa gelen kod yine de geçerli olmalı.
/// Gerçek Kestrel: bağlantının kopması sunucuda RequestAborted'ı tetikler (TestServer'da istemci yanıtı beklemeye devam eder).
/// </summary>
public class OtpCancellationTests
{
    [Fact]
    public async Task A_client_that_disconnects_while_the_sms_is_being_sent_still_gets_a_usable_code()
    {
        using var factory = new KestrelApiFactory();
        var phone = TestData.NewPhone();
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

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!await factory.WithDbAsync(db => db.OtpChallenges.AnyAsync(c => c.Phone == phone)))
        {
            Assert.True(DateTime.UtcNow < deadline, "Gönderilen SMS'in kodu kaydedilmedi.");
            await Task.Delay(25);
        }

        Assert.Equal(SmsSendResult.Sent, await factory.WithDbAsync(db => db.SmsSendLogs.Select(l => l.Result).SingleAsync()));
        var code = factory.Sms.LastCodeFor(phone);
        using var login = await factory.CreateClient().PostAsJsonAsync("/api/auth/login", new { phone, code });
        Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);   // kod doğrulandı; numara kayıtlı değil
    }
}
