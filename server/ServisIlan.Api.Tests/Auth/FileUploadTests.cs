using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Files;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Auth;

/// <summary>POST /api/files ve GET /uploads/{ad}: gerçek baytlarla uçtan uca.</summary>
public class FileUploadTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static string PathOf(string url) => new Uri(url).PathAndQuery;

    private string DiskPath(string url) => Path.Combine(factory.UploadsPath, AuthTestHelpers.FileNameOf(url));

    private static HttpClient FromNetwork(ApiFactory f, string address)
    {
        var client = f.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", address);
        return client;
    }

    [Fact]
    public async Task A_valid_jpeg_is_stored_under_a_random_name_and_served_back_without_metadata()
    {
        var client = factory.CreateClient();
        var source = TestImages.Jpeg(40, 30, orientation: 6);

        var url = await client.UploadOkAsync(source, fileName: "../../benim foto.PHP.jpg");

        Assert.Matches(@"^http://localhost/uploads/[0-9a-f]{32}\.jpg$", url);
        using var served = await client.GetAsync(PathOf(url));
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        var bytes = await served.Content.ReadAsByteArrayAsync();
        Assert.False(TestImages.Contains(bytes, TestImages.SecretMarker));
        Assert.Equal(6, TestImages.JpegOrientation(bytes));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(DiskPath(url)));
        Assert.True(bytes.Length < source.Length);
    }

    [Fact]
    public async Task A_valid_png_is_stored_cleaned_and_keeps_its_orientation()
    {
        var client = factory.CreateClient();
        var url = await client.UploadOkAsync(TestImages.Png(extraBeforeIdat: TestImages.PngMetadataChunks(8)), "x.png", "image/png");

        Assert.EndsWith(".png", url);
        var bytes = await client.GetByteArrayAsync(PathOf(url));
        Assert.False(TestImages.Contains(bytes, TestImages.SecretMarker));
        Assert.Equal(["IHDR", "eXIf", "IDAT", "IEND"], TestImages.PngChunkTypes(bytes));
        Assert.Equal(8, (TestImages.PngChunkData(bytes, "eXIf")![18] << 8) | TestImages.PngChunkData(bytes, "eXIf")![19]);
    }

    [Fact]
    public async Task The_extension_and_content_type_come_from_the_content_not_from_what_the_client_claims()
    {
        var client = factory.CreateClient();
        var pngAsJpg = await client.UploadOkAsync(TestImages.Png(), "foto.jpg", "image/jpeg");
        var jpegAsPng = await client.UploadOkAsync(TestImages.Jpeg(), "foto.png", "image/png");
        var noName = await client.UploadOkAsync(TestImages.Jpeg(), "x", "application/octet-stream");

        Assert.EndsWith(".png", pngAsJpg);
        Assert.EndsWith(".jpg", jpegAsPng);
        Assert.EndsWith(".jpg", noName);
    }

    [Fact]
    public async Task Upload_works_without_a_token_and_records_the_network_while_a_token_records_the_owner()
    {
        var anon = await factory.CreateClient().UploadOkAsync(TestImages.Jpeg());
        var (userId, token) = await factory.SeedUserAsync();
        var owned = await factory.CreateClient().WithToken(token).UploadOkAsync(TestImages.Jpeg());

        var anonRow = await factory.WithDbAsync(db => db.UploadedFiles.AsNoTracking().SingleAsync(f => f.FileName == AuthTestHelpers.FileNameOf(anon)));
        var ownedRow = await factory.WithDbAsync(db => db.UploadedFiles.AsNoTracking().SingleAsync(f => f.FileName == AuthTestHelpers.FileNameOf(owned)));
        Assert.Null(anonRow.OwnerId);
        Assert.NotNull(anonRow.Network);
        Assert.Null(anonRow.AttachedAt);
        Assert.Equal(userId, ownedRow.OwnerId);
        Assert.Equal("image/jpeg", ownedRow.ContentType);
        Assert.Equal(new FileInfo(DiskPath(owned)).Length, ownedRow.SizeBytes);
    }

    [Fact]
    public async Task Served_files_carry_the_safe_headers()
    {
        var client = factory.CreateClient();
        var url = await client.UploadOkAsync(TestImages.Jpeg());

        using var response = await client.GetAsync(PathOf(url));

        Assert.Equal("image/jpeg", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Contains("sandbox", response.Headers.GetValues("Content-Security-Policy").Single());
        var cache = response.Headers.CacheControl!;
        Assert.True(cache.Public);
        Assert.Equal(TimeSpan.FromDays(365), cache.MaxAge);
        Assert.Contains("immutable", response.Headers.GetValues("Cache-Control").Single());
        Assert.NotNull(response.Headers.ETag);
        Assert.Equal("inline", response.Content.Headers.ContentDisposition?.DispositionType);
    }

    [Fact]
    public async Task Png_is_served_as_png_and_conditional_and_range_requests_work()
    {
        var client = factory.CreateClient();
        var url = await client.UploadOkAsync(TestImages.Png(), "a.png", "image/png");
        using var first = await client.GetAsync(PathOf(url));
        Assert.Equal("image/png", first.Content.Headers.ContentType?.MediaType);

        var conditional = new HttpRequestMessage(HttpMethod.Get, PathOf(url));
        conditional.Headers.IfNoneMatch.Add(first.Headers.ETag!);
        using var notModified = await client.SendAsync(conditional);
        Assert.Equal(HttpStatusCode.NotModified, notModified.StatusCode);

        var range = new HttpRequestMessage(HttpMethod.Get, PathOf(url));
        range.Headers.Range = new RangeHeaderValue(0, 7);
        using var partial = await client.SendAsync(range);
        Assert.Equal(HttpStatusCode.PartialContent, partial.StatusCode);
        Assert.Equal(TestImages.PngSignature, await partial.Content.ReadAsByteArrayAsync());

        using var head = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, PathOf(url)));
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
        Assert.Empty(await head.Content.ReadAsByteArrayAsync());
    }

    public static TheoryData<string> TraversalAttempts => new()
    {
        "/uploads/..%2f..%2fappsettings.json",
        "/uploads/%2e%2e%2fappsettings.json",
        "/uploads/..%5cappsettings.json",
        "/uploads/%2e%2e/%2e%2e/appsettings.json",
        "/uploads/....//appsettings.json",
        "/uploads/",
        "/uploads",
        "/uploads/.",
        "/uploads/secret.txt",
        "/uploads/Z0000000000000000000000000000000.jpg",
        "/uploads/ABCDEF00000000000000000000000000.jpg",
        "/uploads/0123456789abcdef0123456789abcdef.gif",
        "/uploads/0123456789abcdef0123456789abcdef",
        "/uploads/0123456789abcdef0123456789abcdef.jpg.jpg",
        "/uploads/0123456789abcdef0123456789abcdef.jpg/",
    };

    [Theory]
    [MemberData(nameof(TraversalAttempts))]
    public async Task Path_traversal_directory_listing_and_foreign_names_never_serve_anything(string path)
    {
        Directory.CreateDirectory(factory.UploadsPath);
        await File.WriteAllTextAsync(Path.Combine(factory.UploadsPath, "secret.txt"), "GIZLI");
        await File.WriteAllTextAsync(Path.Combine(factory.UploadsPath, "ABCDEF00000000000000000000000000.jpg"), "GIZLI");
        var client = factory.CreateClient();

        using var response = await client.GetAsync(path);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("GIZLI", await response.Content.ReadAsStringAsync());
        Assert.DoesNotContain("ConnectionStrings", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_missing_but_well_formed_name_is_a_clean_404()
    {
        using var response = await factory.CreateClient().GetAsync("/uploads/0123456789abcdef0123456789abcdef.jpg");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("not_found", (await response.ReadErrorAsync()).Code);
    }

    // ---- Reddedilenler ----

    [Fact]
    public async Task Non_image_content_is_refused_whatever_the_name_and_content_type()
    {
        var client = factory.CreateClient();
        var cases = new (string Name, byte[] Data, string Type)[]
        {
            ("a.jpg", Encoding.ASCII.GetBytes("GIF89a").Concat(new byte[64]).ToArray(), "image/jpeg"),
            ("a.jpg", Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'><script>alert(1)</script></svg>"), "image/jpeg"),
            ("a.png", Encoding.UTF8.GetBytes("<?php system($_GET['c']); ?>"), "image/png"),
            ("a.jpg", [0x4D, 0x5A, 0x90, 0x00, 0x03], "image/jpeg"),
            ("a.jpg", Encoding.ASCII.GetBytes("RIFF\0\0\0\0WEBPVP8 ").Concat(new byte[40]).ToArray(), "image/webp"),
            ("a.pdf", Encoding.ASCII.GetBytes("%PDF-1.7\n%âãÏÓ"), "application/pdf"),
        };

        foreach (var (name, data, type) in cases)
        {
            using var response = await client.UploadAsync(data, name, type);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var error = await response.ReadErrorAsync();
            Assert.Equal("invalid_file", error.Code);
            Assert.Contains("JPEG ve PNG", error.Message);
        }

        Assert.Empty(Directory.GetFiles(factory.UploadsPath, "*.gif"));
    }

    [Fact]
    public async Task Corrupt_truncated_and_polyglot_images_are_refused_and_leave_no_file_behind()
    {
        var client = factory.CreateClient();
        var before = Directory.Exists(factory.UploadsPath) ? Directory.GetFiles(factory.UploadsPath).Length : 0;
        var png = TestImages.Png();
        var badCrc = png.ToArray();
        badCrc[^1] ^= 0xFF;

        var bad = new (string Reason, byte[] Data, string Type)[]
        {
            ("kesik jpeg", TestImages.Jpeg()[..30], "image/jpeg"),
            ("kesik png", png[..40], "image/png"),
            ("crc bozuk png", badCrc, "image/png"),
            ("jpeg + zip", TestImages.Jpeg(trailing: [0x50, 0x4B, 0x03, 0x04, 0x14, 0, 0, 0]), "image/jpeg"),
            ("png + html", TestImages.Png(trailing: Encoding.UTF8.GetBytes("<script>alert(1)</script>")), "image/png"),
            ("dev boyutlu jpeg", TestImages.Jpeg(9000, 9000), "image/jpeg"),
            ("sıfır boyutlu png", PngWithWidth(0), "image/png"),
        };

        foreach (var (reason, data, type) in bad)
        {
            using var response = await client.UploadAsync(data, "x", type);
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, reason);
            Assert.Equal("invalid_file", (await response.ReadErrorAsync()).Code);
        }

        Assert.Equal(before, Directory.Exists(factory.UploadsPath) ? Directory.GetFiles(factory.UploadsPath).Length : 0);
    }

    private static byte[] PngWithWidth(uint width)
    {
        var png = TestImages.Png();
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(16), width);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(29), Crc32.Compute(png.AsSpan(12, 17)));
        return png;
    }

    [Fact]
    public async Task Empty_files_and_a_missing_file_field_are_400()
    {
        var client = factory.CreateClient();
        using var empty = await client.UploadAsync([], "bos.jpg");
        Assert.Equal("invalid_file", (await empty.ReadErrorAsync()).Code);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);

        using var wrongField = await client.UploadAsync(TestImages.Jpeg(), field: "foto");
        Assert.Equal(HttpStatusCode.BadRequest, wrongField.StatusCode);
        Assert.Equal("validation_error", (await wrongField.ReadErrorAsync()).Code);

        using var noParts = await client.PostAsync("/api/files", new MultipartFormDataContent());
        Assert.Equal(HttpStatusCode.BadRequest, noParts.StatusCode);
    }

    [Fact]
    public async Task Other_content_types_get_415_and_broken_multipart_gets_400()
    {
        var client = factory.CreateClient();
        using var json = await client.PostJsonAsync("/api/files", new { file = "x" });
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, json.StatusCode);
        Assert.Equal("unsupported_type", (await json.ReadErrorAsync()).Code);

        using var raw = new ByteArrayContent(TestImages.Jpeg());
        raw.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        using var direct = await client.PostAsync("/api/files", raw);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, direct.StatusCode);

        using var broken = new StringContent("--x\r\nContent-Disposition: form-data; name=\"file\"; filename=\"a.jpg\"\r\n\r\nabc", Encoding.UTF8);
        broken.Headers.ContentType = MediaTypeHeaderValue.Parse("multipart/form-data; boundary=zzz");
        using var response = await client.PostAsync("/api/files", broken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Files_over_the_size_limit_get_413_before_any_parsing()
    {
        var client = factory.CreateClient();
        var big = new byte[(5 * 1024 * 1024) + 1];
        TestImages.Jpeg(withMetadata: false).CopyTo(big, 0);

        using var response = await client.UploadAsync(big);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("too_large", (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task A_far_too_large_body_is_stopped_by_the_request_size_limit()
    {
        var client = factory.CreateClient();
        using var response = await client.UploadAsync(new byte[12 * 1024 * 1024]);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task A_file_just_under_the_limit_is_accepted()
    {
        var client = factory.CreateClient();
        // Geçerli JPEG + sıfır dolgu (sıfırlar yok sayılır): sınırın hemen altı kabul edilir.
        var data = new byte[(5 * 1024 * 1024) - 16];
        TestImages.Jpeg(withMetadata: false).CopyTo(data, 0);
        using var response = await client.UploadAsync(data);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ---- Temizlik işi ----

    [Fact]
    public async Task Cleanup_removes_unattached_uploads_after_2_hours_and_keeps_attached_and_recent_ones()
    {
        // Sınıftaki diğer testlerin (aynı sunucu) bıraktığı sahipsiz dosyalar sayıma karışmasın.
        factory.Clock.Advance(TimeSpan.FromHours(3));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<UnattachedFileCleanup>().RunAsync(CancellationToken.None);
        }

        var client = factory.CreateClient();
        var unattached = await client.UploadOkAsync(TestImages.Jpeg());
        var attached = await client.UploadOkAsync(TestImages.Png(), "a.png", "image/png");
        await factory.WithDbAsync(db => db.UploadedFiles
            .Where(f => f.FileName == AuthTestHelpers.FileNameOf(attached))
            .ExecuteUpdateAsync(s => s.SetProperty(f => f.AttachedAt, factory.Clock.GetUtcNow())));

        factory.Clock.Advance(TimeSpan.FromMinutes(90));
        var recent = await client.UploadOkAsync(TestImages.Jpeg());
        FileCleanupReport early;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            early = await scope.ServiceProvider.GetRequiredService<UnattachedFileCleanup>().RunAsync(CancellationToken.None);
        }

        Assert.Equal(0, early.Unattached);
        Assert.True(File.Exists(DiskPath(unattached)));

        factory.Clock.Advance(TimeSpan.FromMinutes(45));
        FileCleanupReport late;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            late = await scope.ServiceProvider.GetRequiredService<UnattachedFileCleanup>().RunAsync(CancellationToken.None);
        }

        Assert.Equal(1, late.Unattached);
        Assert.False(File.Exists(DiskPath(unattached)));
        Assert.Equal(0, await factory.WithDbAsync(db => db.UploadedFiles.CountAsync(f => f.FileName == AuthTestHelpers.FileNameOf(unattached))));
        Assert.True(File.Exists(DiskPath(attached)));
        Assert.True(File.Exists(DiskPath(recent)));
    }

    [Fact]
    public async Task Cleanup_also_removes_old_files_that_have_no_database_row_and_stale_temp_files()
    {
        Directory.CreateDirectory(factory.UploadsPath);
        var oldOrphan = Path.Combine(factory.UploadsPath, UploadFileNames.Create(".jpg"));
        var freshOrphan = Path.Combine(factory.UploadsPath, UploadFileNames.Create(".png"));
        var stray = Path.Combine(factory.UploadsPath, "ilgisiz.txt");
        var staleTemp = Path.Combine(factory.UploadsPath, Guid.NewGuid().ToString("N") + ".tmp");
        foreach (var path in new[] { oldOrphan, freshOrphan, stray, staleTemp })
        {
            await File.WriteAllBytesAsync(path, [1, 2, 3]);
        }

        var now = factory.Clock.GetUtcNow().UtcDateTime;
        File.SetLastWriteTimeUtc(oldOrphan, now - TimeSpan.FromHours(30));
        File.SetLastWriteTimeUtc(freshOrphan, now - TimeSpan.FromHours(2));
        File.SetLastWriteTimeUtc(stray, now - TimeSpan.FromDays(10));
        File.SetLastWriteTimeUtc(staleTemp, now - TimeSpan.FromHours(5));

        await using var scope = factory.Services.CreateAsyncScope();
        var report = await scope.ServiceProvider.GetRequiredService<UnattachedFileCleanup>().RunAsync(CancellationToken.None);

        Assert.False(File.Exists(oldOrphan));
        Assert.True(File.Exists(freshOrphan));
        Assert.True(File.Exists(stray));            // sunucunun adlandırmasına uymayan dosyaya dokunulmaz
        Assert.False(File.Exists(staleTemp));
        Assert.True(report.Orphans >= 1);
        Assert.True(report.Temporary >= 1);
    }

    [Fact]
    public async Task The_cleanup_window_is_configurable()
    {
        using var short1 = new ConfiguredApiFactory("Testing", s => s["Uploads:UnattachedMaxAgeHours"] = "1");
        var url = await short1.CreateClient().UploadOkAsync(TestImages.Jpeg());
        short1.Clock.Advance(TimeSpan.FromMinutes(90));

        await using var scope = short1.Services.CreateAsyncScope();
        var report = await scope.ServiceProvider.GetRequiredService<UnattachedFileCleanup>().RunAsync(CancellationToken.None);

        Assert.Equal(1, report.Unattached);
        Assert.False(File.Exists(Path.Combine(short1.UploadsPath, AuthTestHelpers.FileNameOf(url))));
    }

    // ---- Kotalar ----

    [Fact]
    public async Task Per_network_daily_count_quota_blocks_the_next_upload_with_429_and_Retry_After_and_other_networks_are_unaffected()
    {
        using var f = new ConfiguredApiFactory("Testing", s =>
        {
            s["Abuse:Quotas:UploadPerNetworkPerDay"] = "3";
            s["Abuse:Quotas:AnonymousUploadPerNetworkPerDay"] = "3";
        });
        var client = FromNetwork(f, "203.0.113.10");
        for (var i = 0; i < 3; i++)
        {
            await client.UploadOkAsync(TestImages.Jpeg());
        }

        using var blocked = await client.UploadAsync(TestImages.Jpeg());

        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.NotNull(blocked.Headers.RetryAfter);
        Assert.Equal("rate_limited", (await blocked.ReadErrorAsync()).Code);
        await FromNetwork(f, "203.0.113.11").UploadOkAsync(TestImages.Jpeg());

        f.Clock.Advance(TimeSpan.FromHours(24) + TimeSpan.FromMinutes(1));
        await client.UploadOkAsync(TestImages.Jpeg());
    }

    [Fact]
    public async Task Per_network_daily_byte_quota_counts_the_uploaded_size()
    {
        var size = TestImages.Jpeg().Length;
        using var f = new ConfiguredApiFactory("Testing", s => s["Abuse:Quotas:UploadBytesPerNetworkPerDay"] = (size * 2).ToString());
        var client = FromNetwork(f, "203.0.113.20");
        await client.UploadOkAsync(TestImages.Jpeg());
        await client.UploadOkAsync(TestImages.Jpeg());

        using var blocked = await client.UploadAsync(TestImages.Jpeg());

        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.NotNull(blocked.Headers.RetryAfter);
    }

    [Fact]
    public async Task A_user_cannot_store_more_than_the_total_allowance_until_old_files_are_removed()
    {
        // Saklanan boyut temizlenmiş dosyanındır; yeni yüklemenin ham boyutu eklenerek denetlenir.
        var raw = TestImages.Jpeg(withMetadata: false);
        var cleaned = ImageSanitizer.Sanitize(raw, 8000).Bytes.Length;
        using var f = new ConfiguredApiFactory("Testing", s => s["Abuse:Quotas:UploadBytesPerUserTotal"] = ((cleaned * 2) + raw.Length - 1).ToString());
        var (userId, token) = await f.SeedUserAsync();
        var client = f.CreateClient().WithToken(token);
        await client.UploadOkAsync(raw);
        await client.UploadOkAsync(raw);

        using var full = await client.UploadAsync(raw);

        Assert.Equal(HttpStatusCode.TooManyRequests, full.StatusCode);
        Assert.Contains("Yükleme alanınız doldu", (await full.ReadErrorAsync()).Message);

        // Eski dosyalar silinince (temizlik işi) yer açılır.
        f.Clock.Advance(TimeSpan.FromHours(25));
        await using (var scope = f.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<UnattachedFileCleanup>().RunAsync(CancellationToken.None);
        }

        await client.UploadOkAsync(raw);
        Assert.Equal(1, await f.WithDbAsync(db => db.UploadedFiles.CountAsync(x => x.OwnerId == userId)));
    }

    [Fact]
    public async Task Invalid_uploads_still_spend_quota_so_junk_cannot_be_probed_for_free()
    {
        using var f = new ConfiguredApiFactory("Testing", s =>
        {
            s["Abuse:Quotas:UploadPerNetworkPerDay"] = "2";
            s["Abuse:Quotas:AnonymousUploadPerNetworkPerDay"] = "2";
        });
        var client = FromNetwork(f, "203.0.113.30");
        using var first = await client.UploadAsync(Encoding.UTF8.GetBytes("bu bir resim değil"));
        using var second = await client.UploadAsync(Encoding.UTF8.GetBytes("bu da değil"));
        Assert.Equal(HttpStatusCode.BadRequest, first.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);

        using var third = await client.UploadAsync(TestImages.Jpeg());
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
    }

    [Fact]
    public async Task Per_minute_rate_limit_applies_to_uploads()
    {
        using var f = new RateLimitApiFactory();
        var client = f.CreateClient();
        await client.UploadOkAsync(TestImages.Jpeg());
        await client.UploadOkAsync(TestImages.Jpeg());

        using var limited = await client.UploadAsync(TestImages.Jpeg());

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.NotNull(limited.Headers.RetryAfter);
    }

    [Fact]
    public async Task Parallel_uploads_cannot_exceed_the_daily_count_quota()
    {
        using var f = new ConfiguredApiFactory("Testing", s =>
        {
            s["Abuse:Quotas:UploadPerNetworkPerDay"] = "5";
            s["Abuse:Quotas:AnonymousUploadPerNetworkPerDay"] = "5";
        });
        _ = f.Services;
        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => FromNetwork(f, "203.0.113.40").UploadAsync(TestImages.Jpeg()))));

        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(15, responses.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests));
        Assert.Equal(5, await f.WithDbAsync(db => db.UploadedFiles.CountAsync()));
    }

    // ---- Kayıt kotası ----

    [Fact]
    public async Task Registration_is_limited_per_network_per_day_and_the_code_is_not_burned_by_the_refusal()
    {
        using var f = new ConfiguredApiFactory("Testing", s => s["Abuse:Quotas:RegisterPerNetworkPerDay"] = "2");
        var client = FromNetwork(f, "203.0.113.50");
        await f.RegisterOkAsync(TestData.NewPhone(), AuthTestHelpers.AsCompany, client);
        await f.RegisterOkAsync(TestData.NewPhone(), AuthTestHelpers.AsDriver, client);

        var phone = TestData.NewPhone();
        var code = await f.RequestCodeAsync(client, phone);
        using var blocked = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.HostessBody(phone, code));

        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.NotNull(blocked.Headers.RetryAfter);
        Assert.Equal(0, await f.WithDbAsync(db => db.Users.CountAsync(u => u.Phone == phone)));

        // Başka ağdan aynı kodla üye olunabilir; ertesi gün aynı ağ da yeniden açılır.
        using var elsewhere = await FromNetwork(f, "203.0.113.51").PostJsonAsync("/api/auth/register", AuthTestHelpers.HostessBody(phone, code));
        Assert.Equal(HttpStatusCode.OK, elsewhere.StatusCode);

        f.Clock.Advance(TimeSpan.FromHours(24) + TimeSpan.FromMinutes(1));
        await f.RegisterOkAsync(TestData.NewPhone(), AuthTestHelpers.AsCompany, client);
    }

    [Fact]
    public async Task Failed_registrations_do_not_spend_the_registration_quota()
    {
        using var f = new ConfiguredApiFactory("Testing", s => s["Abuse:Quotas:RegisterPerNetworkPerDay"] = "1");
        var client = FromNetwork(f, "203.0.113.60");
        var phone = TestData.NewPhone();
        var code = await f.RequestCodeAsync(client, phone);
        using var invalid = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(phone, code, fullName: "Tek 05321112233"));
        using var wrongCode = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(phone, code == "000000" ? "000001" : "000000"));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, wrongCode.StatusCode);

        using var ok = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(phone, code));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }
}
