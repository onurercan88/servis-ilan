using System.Net;
using Microsoft.Extensions.DependencyInjection;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Files;
using ServisIlan.Api.Infrastructure.Options;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Auth;

/// <summary>Sunucu çapındaki yükleme kapıları (disk veritabanıyla ortak), görsel ölçü sınırı ve hesap yenileyerek kota sıfırlama.</summary>
public class UploadCapacityTests
{
    private static ConfiguredApiFactory Factory(params (string Key, string Value)[] settings) => new("Testing", s =>
    {
        foreach (var (key, value) in settings)
        {
            s[key] = value;
        }
    });

    [Fact]
    public async Task Anonymous_uploads_stop_at_the_server_wide_cap_until_old_files_are_cleaned_up()
    {
        var raw = TestImages.Jpeg(withMetadata: false);
        var cleaned = ImageSanitizer.Sanitize(raw, 2048).Bytes.Length;
        // Sınır en az 1024 bayt olabilir; sığacak dosya sayısı sınırdan hesaplanır (yeni dosya ham boyutuyla denetlenir).
        var cap = Math.Max(1024, (cleaned * 2) + raw.Length - 1);
        var accepted = 1 + ((cap - raw.Length) / cleaned);
        using var f = Factory(("Uploads:MaxAnonymousPendingBytes", cap.ToString()));

        for (var i = 0; i < accepted; i++)
        {
            await f.ClientFrom().UploadOkAsync(raw);
        }

        // Her istek ayrı ağdan: durduran ağ kotası değil sunucu tavanıdır.
        using var full = await f.ClientFrom().UploadAsync(raw);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, full.StatusCode);
        Assert.Equal(ErrorCodes.Unavailable, (await full.ReadErrorAsync()).Code);

        // Oturumlu kullanıcı etkilenmez.
        var (_, token) = await f.SeedUserAsync();
        await f.ClientFrom().WithToken(token).UploadOkAsync(raw);

        // Bağlanmayan dosyalar varsayılan 2 saat sonra silinir ve yer açılır.
        f.Clock.Advance(TimeSpan.FromMinutes(121));
        await using (var scope = f.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<UnattachedFileCleanup>().RunAsync(CancellationToken.None);
        }

        await f.ClientFrom().UploadOkAsync(raw);
    }

    [Fact]
    public async Task No_upload_is_accepted_when_the_disk_is_nearly_full()
    {
        using var f = Factory(("Uploads:MinFreeDiskBytes", long.MaxValue.ToString()));
        var (_, token) = await f.SeedUserAsync();

        using var anonymous = await f.ClientFrom().UploadAsync(TestImages.Jpeg());
        using var signedIn = await f.ClientFrom().WithToken(token).UploadAsync(TestImages.Jpeg());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, signedIn.StatusCode);
        Assert.False(Directory.Exists(f.UploadsPath) && Directory.EnumerateFiles(f.UploadsPath).Any());
    }

    [Fact]
    public async Task Images_larger_than_2048_pixels_are_refused_by_default()
    {
        Assert.Equal(2048, new UploadOptions().MaxDimension);
        Assert.Equal(2, new UploadOptions().UnattachedMaxAgeHours);
        using var f = Factory();
        var client = f.CreateClient();

        await client.UploadOkAsync(TestImages.Png(2048, 16), "a.png", "image/png");
        using var tooWide = await client.UploadAsync(TestImages.Png(2049, 16), "a.png", "image/png");

        Assert.Equal(HttpStatusCode.BadRequest, tooWide.StatusCode);
        Assert.Equal(ErrorCodes.InvalidFile, (await tooWide.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Signing_up_again_with_the_same_number_does_not_reset_the_daily_upload_quota()
    {
        using var f = Factory(("Abuse:Quotas:UploadPerDay", "1"));
        var phone = TestData.NewPhone();
        var (_, first) = await f.SeedUserAsync(phone: phone);
        var client = f.ClientFrom().WithToken(first);
        await client.UploadOkAsync(TestImages.Jpeg());
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/users/me")).StatusCode);

        var (_, second) = await f.SeedUserAsync(phone: phone);
        using var again = await f.ClientFrom().WithToken(second).UploadAsync(TestImages.Jpeg());

        Assert.Equal(HttpStatusCode.TooManyRequests, again.StatusCode);
    }
}
