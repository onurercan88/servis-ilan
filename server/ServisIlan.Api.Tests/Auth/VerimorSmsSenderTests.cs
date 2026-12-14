using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Infrastructure.Options;
using ServisIlan.Api.Infrastructure.Sms;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Auth;

/// <summary>
/// VerimorSmsSender: sahte HttpMessageHandler ile (ağ yok). Belge: https://docs.verimor.com.tr/developer/sms/otp.
/// Canlı sağlayıcıyla davranış (kampanya numarası, filtreler, kredi) bu testlerle DOĞRULANMAZ; README'ye bakın.
/// </summary>
public class VerimorSmsSenderTests
{
    private const string Username = "SIR-KULLANICI-ADI";
    private const string Password = "SIR-PAROLA-12345";

    private sealed class RecordingHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Calls.Add((request, body));
            return await respond(request, cancellationToken);
        }
    }

    private sealed class FakeClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public string? RequestedName { get; private set; }

        public HttpClient CreateClient(string name)
        {
            RequestedName = name;
            return new HttpClient(handler, disposeHandler: false);
        }
    }

    private static (VerimorSmsSender Sender, RecordingHandler Handler, LogCapture Logs, FakeClientFactory Factory) Build(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond,
        Action<SmsOptions>? configure = null)
    {
        var options = new SmsOptions
        {
            Provider = "verimor",
            Verimor = { Username = Username, Password = Password, SourceAddr = "SERVISCILER", TimeoutSeconds = 8 },
        };
        configure?.Invoke(options);
        var handler = new RecordingHandler(respond);
        var logs = new LogCapture();
        var factory = new FakeClientFactory(handler);
        var loggerFactory = LoggerFactory.Create(b => b.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
        return (new VerimorSmsSender(factory, Options.Create(options), loggerFactory.CreateLogger<VerimorSmsSender>()), handler, logs, factory);
    }

    private static Task<HttpResponseMessage> Respond(HttpStatusCode status, string body = "") =>
        Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "text/plain") });

    // ---- İstek biçimi ----

    [Fact]
    public async Task The_request_follows_the_documented_otp_endpoint_format()
    {
        var (sender, handler, _, factory) = Build((_, _) => Respond(HttpStatusCode.OK, "9876543"));

        await sender.SendOtpAsync("5321234567", "482913", CancellationToken.None);

        var (request, body) = Assert.Single(handler.Calls);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://sms.verimor.com.tr/v2/otp", request.RequestUri!.ToString());
        Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
        Assert.Equal("verimor", factory.RequestedName);

        var json = JsonDocument.Parse(body).RootElement;
        Assert.Equal(Username, json.GetProperty("username").GetString());
        Assert.Equal(Password, json.GetProperty("password").GetString());
        Assert.Equal("SERVISCILER", json.GetProperty("header").GetString());
        Assert.Equal("905321234567", json.GetProperty("dest").GetString());
        Assert.Equal("482913", json.GetProperty("code").GetString());
        Assert.Equal("tr", json.GetProperty("lang").GetString());
        Assert.False(json.TryGetProperty("datacoding", out _));
        Assert.False(json.TryGetProperty("source_addr", out _));
    }

    [Fact]
    public async Task The_message_has_the_code_placeholder_and_the_code_is_sent_too_as_the_docs_require()
    {
        var (sender, handler, _, _) = Build((_, _) => Respond(HttpStatusCode.OK, "1"));
        await sender.SendOtpAsync("5321234567", "482913", CancellationToken.None);

        var json = JsonDocument.Parse(handler.Calls[0].Body).RootElement;
        var message = json.GetProperty("msg").GetString()!;
        Assert.Contains("{code}", message);
        Assert.Equal("482913", json.GetProperty("code").GetString());
        // Şablon sağlayıcıda doldurulur: kod metne gömülü gitmez.
        Assert.DoesNotContain("482913", message);
    }

    [Fact]
    public async Task Only_the_destination_is_a_single_number_in_international_format()
    {
        var (sender, handler, _, _) = Build((_, _) => Respond(HttpStatusCode.OK, "1"));
        await sender.SendOtpAsync("5001234567", "111111", CancellationToken.None);
        Assert.Equal("905001234567", JsonDocument.Parse(handler.Calls[0].Body).RootElement.GetProperty("dest").GetString());
    }

    [Fact]
    public async Task Configured_data_coding_and_a_custom_base_url_with_trailing_slash_are_used()
    {
        var (sender, handler, _, _) = Build(
            (_, _) => Respond(HttpStatusCode.OK, "1"),
            o => { o.Verimor.DataCoding = "0"; o.Verimor.BaseUrl = "https://sms.example.test/"; });

        await sender.SendOtpAsync("5321234567", "482913", CancellationToken.None);

        Assert.Equal("https://sms.example.test/v2/otp", handler.Calls[0].Request.RequestUri!.ToString());
        Assert.Equal("0", JsonDocument.Parse(handler.Calls[0].Body).RootElement.GetProperty("datacoding").GetString());
    }

    // ---- Mesaj metni ----

    [Fact]
    public void The_message_is_short_ascii_only_and_link_free_so_it_stays_one_gsm7_segment_and_passes_filters()
    {
        var text = SmsMessages.Otp("482913", "");

        Assert.All(text, c => Assert.True(c < 128, $"ASCII dışı karakter: {c}"));
        Assert.True(text.Length <= 160, $"Mesaj {text.Length} karakter");
        Assert.Contains("482913", text);
        Assert.DoesNotContain("http", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("www", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(".com", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("@", text);
        Assert.Contains("Kimseyle", text);
    }

    [Fact]
    public async Task The_ios_autofill_line_is_added_only_when_a_domain_is_configured()
    {
        var (without, handlerA, _, _) = Build((_, _) => Respond(HttpStatusCode.OK, "1"), o => o.AutofillDomain = "");
        await without.SendOtpAsync("5321234567", "482913", CancellationToken.None);
        Assert.DoesNotContain("@", JsonDocument.Parse(handlerA.Calls[0].Body).RootElement.GetProperty("msg").GetString());

        var (with, handlerB, _, _) = Build((_, _) => Respond(HttpStatusCode.OK, "1"), o => o.AutofillDomain = "serviscilerburada.com");
        await with.SendOtpAsync("5321234567", "482913", CancellationToken.None);
        var message = JsonDocument.Parse(handlerB.Calls[0].Body).RootElement.GetProperty("msg").GetString()!;
        Assert.EndsWith("\n\n@serviscilerburada.com #{code}", message);
        Assert.Equal("Servisciler Burada giris kodunuz: 482913. Kimseyle paylasmayin.\n\n@serviscilerburada.com #482913", SmsMessages.Otp("482913", " serviscilerburada.com "));
    }

    // ---- Hata eşlemesi ----

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "INSUFFICIENT_CREDITS", "INSUFFICIENT_CREDITS")]
    [InlineData(HttpStatusCode.BadRequest, "INVALID_DESTINATION_ADDRESS", "INVALID_DESTINATION_ADDRESS")]
    [InlineData(HttpStatusCode.BadRequest, "MISSING_CODE\n", "MISSING_CODE")]
    [InlineData(HttpStatusCode.Unauthorized, "", "401")]
    [InlineData(HttpStatusCode.Forbidden, "", "403")]
    [InlineData(HttpStatusCode.TooManyRequests, "", "429")]
    [InlineData(HttpStatusCode.InternalServerError, "", "500")]
    [InlineData(HttpStatusCode.BadGateway, "", "502")]
    public async Task Error_responses_become_SmsSendException_with_a_safe_message(HttpStatusCode status, string body, string expected)
    {
        var (sender, _, _, _) = Build((_, _) => Respond(status, body));

        var exception = await Assert.ThrowsAsync<SmsSendException>(() => sender.SendOtpAsync("5321234567", "482913", CancellationToken.None));

        Assert.Contains(expected, exception.Message);
    }

    [Fact]
    public async Task Unrecognized_error_bodies_are_not_copied_into_the_message()
    {
        var (sender, _, _, _) = Build((_, _) => Respond(HttpStatusCode.BadRequest, $"<html>kimlik {Username} {Password} 5321234567</html>"));

        var exception = await Assert.ThrowsAsync<SmsSendException>(() => sender.SendOtpAsync("5321234567", "482913", CancellationToken.None));

        Assert.DoesNotContain(Username, exception.Message);
        Assert.DoesNotContain(Password, exception.Message);
        Assert.DoesNotContain("5321234567", exception.Message);
        Assert.Contains("400", exception.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "Hesabınızda izinli IP ayarları yapılmamış")]
    [InlineData(HttpStatusCode.Forbidden, "İzinsiz DNS veya İzinsiz IP: 203.0.113.7\n")]
    public async Task The_explanation_of_401_and_403_is_kept_for_the_log(HttpStatusCode status, string body)
    {
        var (sender, _, _, _) = Build((_, _) => Respond(status, body));

        var exception = await Assert.ThrowsAsync<SmsSendException>(() => sender.SendOtpAsync("5321234567", "482913", CancellationToken.None));

        Assert.Contains(body.Trim(), exception.Message);
    }

    [Fact]
    public async Task An_explanation_that_echoes_secrets_is_dropped()
    {
        foreach (var secret in new[] { Username, Password, "905321234567", "482913" })
        {
            var (sender, _, _, _) = Build((_, _) => Respond(HttpStatusCode.Unauthorized, $"reddedildi: {secret}"));

            var exception = await Assert.ThrowsAsync<SmsSendException>(() => sender.SendOtpAsync("5321234567", "482913", CancellationToken.None));

            Assert.DoesNotContain("reddedildi:", exception.Message);
            Assert.Contains("401", exception.Message);
        }
    }

    [Fact]
    public async Task A_slow_provider_times_out_as_SmsSendException_within_the_configured_time()
    {
        var (sender, _, _, _) = Build(
            async (_, ct) =>
            {
                await Task.Delay(Timeout.Infinite, ct);
                return new HttpResponseMessage(HttpStatusCode.OK);
            },
            o => o.Verimor.TimeoutSeconds = 1);

        var started = DateTime.UtcNow;
        var exception = await Assert.ThrowsAsync<SmsSendException>(() => sender.SendOtpAsync("5321234567", "482913", CancellationToken.None));

        Assert.Contains("zaman aşımı", exception.Message);
        Assert.InRange(DateTime.UtcNow - started, TimeSpan.FromMilliseconds(800), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task A_network_failure_becomes_SmsSendException_and_carries_no_credentials()
    {
        var (sender, _, logs, _) = Build((_, _) => throw new HttpRequestException("Name or service not known (sms.verimor.com.tr:443)"));

        var exception = await Assert.ThrowsAsync<SmsSendException>(() => sender.SendOtpAsync("5321234567", "482913", CancellationToken.None));

        Assert.Contains("bağlanılamadı", exception.Message);
        Assert.IsType<HttpRequestException>(exception.InnerException);
        Assert.DoesNotContain(Password, exception.ToString());
        Assert.DoesNotContain(Username, exception.ToString());
        Assert.DoesNotContain(Password, string.Join('\n', logs.Entries.Select(l => l.Message)));
    }

    [Fact]
    public async Task Caller_cancellation_is_not_reported_as_a_provider_failure()
    {
        using var source = new CancellationTokenSource();
        var (sender, _, _, _) = Build(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var task = sender.SendOtpAsync("5321234567", "482913", source.Token);
        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    // ---- Günlük gizliliği ----

    [Fact]
    public async Task Logs_and_errors_never_contain_credentials_the_full_phone_or_the_code()
    {
        var statuses = new[] { HttpStatusCode.OK, HttpStatusCode.Unauthorized, HttpStatusCode.BadRequest, HttpStatusCode.TooManyRequests };
        var logs = new List<string>();
        foreach (var status in statuses)
        {
            var (sender, _, capture, _) = Build((_, _) => Respond(status, status == HttpStatusCode.BadRequest ? "INSUFFICIENT_CREDITS" : "ok"));
            try
            {
                await sender.SendOtpAsync("5321234567", "482913", CancellationToken.None);
            }
            catch (SmsSendException exception)
            {
                logs.Add(exception.ToString());
            }

            logs.AddRange(capture.Entries.Select(l => l.Message));
        }

        var text = string.Join('\n', logs);
        Assert.DoesNotContain(Username, text);
        Assert.DoesNotContain(Password, text);
        Assert.DoesNotContain("5321234567", text);
        Assert.DoesNotContain("482913", text);
        Assert.Contains("******4567", text);   // başarı kaydı maskeli telefonu yazar
    }

    // ---- Yapılandırma ----

    [Fact]
    public void Credentials_come_from_configuration_only_and_the_default_endpoint_is_https()
    {
        Assert.Equal("https://sms.verimor.com.tr", new VerimorOptions().EffectiveBaseUrl);
        Assert.Equal("", new VerimorOptions().Username);
        Assert.Equal("", new VerimorOptions().Password);
        Assert.Equal("", new SmsOptions().AutofillDomain);
        Assert.Equal(8, new VerimorOptions().TimeoutSeconds);
    }

    [Fact]
    public void The_http_client_is_registered_through_the_factory_with_the_verimor_name()
    {
        using var f = new ApiFactory();
        var clients = f.Services.GetRequiredService<IHttpClientFactory>();
        using var client = clients.CreateClient(VerimorSmsSender.ClientName);
        Assert.NotNull(client);
    }
}
