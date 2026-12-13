using System.Net;
using Microsoft.Extensions.DependencyInjection;
using ServisIlan.Api.Infrastructure.Files;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Auth;

/// <summary>Dosya adresleri: PublicBaseUrl ile üretilir; yalnızca bizim /uploads/{ad} adreslerimiz kabul edilir.</summary>
/// <summary>PublicBaseUrl ayarlı sunucu: tüm adres vakaları tek sunucuyla (her vaka için yeni veritabanı açılmaz).</summary>
public sealed class PublicUrlApiFactory : ApiFactory
{
    protected override void ConfigureSettings(IDictionary<string, string?> settings)
    {
        base.ConfigureSettings(settings);
        settings["PublicBaseUrl"] = "https://api.serviscilerburada.com";
    }
}

public class UploadUrlTests(PublicUrlApiFactory shared) : IClassFixture<PublicUrlApiFactory>
{
    private const string Name = "0123456789abcdef0123456789abcdef.jpg";

    private static bool Accepts(IUploadUrls urls, string? url, out string name) => urls.TryGetFileName(url, out name);

    [Fact]
    public async Task Returned_url_uses_PublicBaseUrl_when_configured_and_registration_accepts_it()
    {
        using var f = new ConfiguredApiFactory("Testing", s => s["PublicBaseUrl"] = "https://api.serviscilerburada.com/");
        var client = f.CreateClient();

        var url = await client.UploadOkAsync(TestImages.Jpeg());

        Assert.Matches(@"^https://api\.serviscilerburada\.com/uploads/[0-9a-f]{32}\.jpg$", url);
        var (_, account) = await f.RegisterOkAsync(TestData.NewPhone(), (p, c) => AuthTestHelpers.DriverBody(p, c, imageUrl: url), client);
        Assert.Equal(url, account.GetProperty("user").GetProperty("photoUrl").GetString());
        // Dosya, yüklemedeki ADLA sunulur (taban adres istek ana bilgisayarından bağımsızdır).
        using var served = await client.GetAsync("/uploads/" + AuthTestHelpers.FileNameOf(url));
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
    }

    [Fact]
    public async Task Without_PublicBaseUrl_the_request_host_is_used()
    {
        using var f = new ApiFactory();
        var url = await f.CreateClient().UploadOkAsync(TestImages.Jpeg());
        Assert.StartsWith("http://localhost/uploads/", url);
    }

    [Fact]
    public void A_base_url_with_a_path_prefix_is_kept_and_required()
    {
        using var f = new ConfiguredApiFactory("Testing", s => s["PublicBaseUrl"] = "https://example.com/servis");
        var urls = f.Services.GetRequiredService<IUploadUrls>();

        Assert.Equal($"https://example.com/servis/uploads/{Name}", urls.Build(Name));
        Assert.True(Accepts(urls, $"https://example.com/servis/uploads/{Name}", out var name));
        Assert.Equal(Name, name);
        Assert.False(Accepts(urls, $"https://example.com/uploads/{Name}", out _));
    }

    [Theory]
    [InlineData("https://api.serviscilerburada.com/uploads/0123456789abcdef0123456789abcdef.jpg", true)]
    [InlineData("https://API.serviscilerburada.com/uploads/0123456789abcdef0123456789abcdef.jpg", true)]
    [InlineData("https://api.serviscilerburada.com/uploads/0123456789abcdef0123456789abcdef.png", true)]
    [InlineData("http://api.serviscilerburada.com/uploads/0123456789abcdef0123456789abcdef.jpg", false)]
    [InlineData("https://api.serviscilerburada.com:8443/uploads/0123456789abcdef0123456789abcdef.jpg", false)]
    [InlineData("https://evil.example/uploads/0123456789abcdef0123456789abcdef.jpg", false)]
    [InlineData("https://api.serviscilerburada.com.evil.example/uploads/0123456789abcdef0123456789abcdef.jpg", false)]
    [InlineData("https://user:pass@api.serviscilerburada.com/uploads/0123456789abcdef0123456789abcdef.jpg", false)]
    [InlineData("https://api.serviscilerburada.com/uploads/0123456789abcdef0123456789abcdef.jpg?x=1", false)]
    [InlineData("https://api.serviscilerburada.com/uploads/0123456789abcdef0123456789abcdef.jpg#a", false)]
    [InlineData("https://api.serviscilerburada.com/uploads/../uploads/0123456789abcdef0123456789abcdef.jpg", true)]
    [InlineData("https://api.serviscilerburada.com/uploads/%2e%2e/secret.jpg", false)]
    [InlineData("https://api.serviscilerburada.com/uploads/sub/0123456789abcdef0123456789abcdef.jpg", false)]
    [InlineData("https://api.serviscilerburada.com/other/0123456789abcdef0123456789abcdef.jpg", false)]
    [InlineData("https://api.serviscilerburada.com/uploads/0123456789ABCDEF0123456789ABCDEF.jpg", false)]
    [InlineData("https://api.serviscilerburada.com/uploads/0123456789abcdef0123456789abcdef.gif", false)]
    [InlineData("https://api.serviscilerburada.com/uploads/", false)]
    [InlineData("ftp://api.serviscilerburada.com/uploads/0123456789abcdef0123456789abcdef.jpg", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("data:image/png;base64,AAAA", false)]
    [InlineData("/uploads/0123456789abcdef0123456789abcdef.jpg", false)]
    [InlineData("0123456789abcdef0123456789abcdef.jpg", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("   ", false)]
    public void Only_our_own_upload_addresses_are_accepted(string? url, bool expected)
    {
        var urls = shared.Services.GetRequiredService<IUploadUrls>();

        Assert.Equal(expected, urls.TryGetFileName(url, out var name));
        Assert.Equal(expected ? Name.Replace(".jpg", url!.EndsWith(".png") ? ".png" : ".jpg") : "", name);
    }

    [Fact]
    public void An_address_longer_than_2048_characters_is_refused()
    {
        var urls = shared.Services.GetRequiredService<IUploadUrls>();
        Assert.False(urls.TryGetFileName("https://api.serviscilerburada.com/uploads/" + new string('a', 3000) + ".jpg", out _));
    }

    [Fact]
    public void Building_an_address_for_an_invalid_name_throws_so_no_path_can_be_injected()
    {
        var urls = shared.Services.GetRequiredService<IUploadUrls>();
        Assert.Throws<ArgumentException>(() => urls.Build("../../etc/passwd"));
        Assert.Throws<ArgumentException>(() => urls.Build("a.jpg"));
    }
}
