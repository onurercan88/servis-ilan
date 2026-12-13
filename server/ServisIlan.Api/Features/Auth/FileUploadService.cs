using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Files;
using ServisIlan.Api.Infrastructure.Options;

namespace ServisIlan.Api.Features.Auth;

/// <summary>
/// POST /api/files: görsel yükleme (oturumlu ya da oturumsuz). Sıra: boyut denetimi -> kotalar (deneme sayılır) ->
/// içerikten tür tanıma ve temizleme (<see cref="ImageSanitizer"/>) -> rastgele adla diske yazma -> kayıt.
/// Dosya adı, istemcinin bildirdiği içerik türü ve uzantısı HİÇ kullanılmaz.
/// </summary>
public sealed class FileUploadService(
    AppDbContext db,
    ICurrentUser current,
    IClientNetwork network,
    IQuotaCounter quota,
    UserQuotaSubject quotaSubject,
    IFileStore store,
    IUploadUrls urls,
    IOptions<UploadOptions> uploadOptions,
    IOptions<AbuseOptions> abuseOptions,
    TimeProvider clock,
    ILogger<FileUploadService> logger)
{
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    public async Task<UploadResponse> UploadAsync(IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null)
        {
            throw ApiException.Validation("Yüklenecek dosya bulunamadı (alan adı: file).");
        }

        var upload = uploadOptions.Value;
        if (file.Length > upload.MaxBytes)
        {
            throw new ApiException(413, ErrorCodes.TooLarge, $"Dosya çok büyük (en fazla {upload.MaxBytes / (1024 * 1024)} MB).");
        }

        if (file.Length == 0)
        {
            throw new ApiException(400, ErrorCodes.InvalidFile, "Dosya boş.");
        }

        var userId = current.UserId;
        // Kotadan ÖNCE: sunucu doluyken reddedilen istek kullanıcının günlük hakkından düşmesin.
        await EnsureCapacityAsync(userId, file.Length, cancellationToken);
        await ConsumeQuotasAsync(userId, (int)file.Length, cancellationToken);

        var content = new byte[file.Length];
        await using (var stream = file.OpenReadStream())
        {
            await stream.ReadExactlyAsync(content, cancellationToken);
        }

        SanitizedImage image;
        try
        {
            image = ImageSanitizer.Sanitize(content, upload.MaxDimension);
        }
        catch (InvalidImageException exception)
        {
            throw new ApiException(400, ErrorCodes.InvalidFile, exception.Message);
        }

        var name = UploadFileNames.Create(image.Extension);
        await store.SaveAsync(name, image.Bytes, cancellationToken);
        try
        {
            db.UploadedFiles.Add(new UploadedFile
            {
                FileName = name,
                OwnerId = userId,
                SizeBytes = image.Bytes.Length,
                ContentType = image.ContentType,
                Network = network.Key,
                CreatedAt = clock.GetUtcNow(),
            });
            await db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            // Kayıt yazılamadıysa disk dosyası sahipsiz kalmasın.
            await store.DeleteAsync(name, CancellationToken.None);
            throw;
        }

        logger.LogInformation("Görsel yüklendi: {Kind} {Bytes} bayt, oturum={Authenticated}", image.ContentType, image.Bytes.Length, userId is not null);
        return new UploadResponse(urls.Build(name));
    }

    /// <summary>
    /// Sunucu çapında iki kapı (ağ başına kotalar farklı adreslerden gelen doldurmayı durduramaz; disk veritabanıyla ortaktır):
    /// boş disk eşiği ve oturumsuz bekleyen dosyaların toplamı. Eşzamanlı istekler sınırı en çok birkaç dosya aşabilir.
    /// </summary>
    private async Task EnsureCapacityAsync(Guid? userId, long length, CancellationToken cancellationToken)
    {
        var upload = uploadOptions.Value;
        if (upload.MinFreeDiskBytes > 0 && store.AvailableBytes() is { } free && free - length < upload.MinFreeDiskBytes)
        {
            logger.LogError("Disk dolmak üzere: {FreeBytes} bayt boş; yükleme reddedildi.", free);
            throw Unavailable();
        }

        if (userId is not null)
        {
            return;
        }

        var waiting = await db.UploadedFiles.Where(f => f.OwnerId == null && f.AttachedAt == null)
            .SumAsync(f => (long?)f.SizeBytes, cancellationToken) ?? 0;
        if (waiting + length > upload.MaxAnonymousPendingBytes)
        {
            logger.LogWarning("Oturumsuz bekleyen yüklemeler sınırda: {WaitingBytes} bayt.", waiting);
            throw Unavailable();
        }
    }

    private static ApiException Unavailable() =>
        new(503, ErrorCodes.Unavailable, "Şu anda fotoğraf yüklenemiyor. Daha sonra tekrar deneyin.");

    /// <summary>
    /// Sayısal kotalar (kullanıcı/ağ günlük adet, ağ günlük bayt) ve kullanıcının toplam saklama sınırı.
    /// Oturumsuz yüklemeler ağ başına sayılır. Kota, dosya geçersiz çıksa da harcanır (deneme sayılır).
    /// </summary>
    private async Task ConsumeQuotasAsync(Guid? userId, int length, CancellationToken cancellationToken)
    {
        var quotas = abuseOptions.Value.Quotas;
        var networkKey = network.Key;

        var perActor = userId is { } id
            ? await quota.TryConsumeAsync("upload.user.day", await quotaSubject.ForAsync(id, cancellationToken), Day, quotas.UploadPerDay, cancellationToken)
            : await quota.TryConsumeAsync("upload.anon.day", networkKey, Day, quotas.AnonymousUploadPerNetworkPerDay, cancellationToken);
        Require(perActor);

        Require(await quota.TryConsumeAsync("upload.net.day", networkKey, Day, quotas.UploadPerNetworkPerDay, cancellationToken));
        Require(await quota.TryConsumeAsync("upload.net.bytes", networkKey, Day, quotas.UploadBytesPerNetworkPerDay, length, cancellationToken));

        if (userId is { } owner)
        {
            var stored = await db.UploadedFiles.Where(f => f.OwnerId == owner).SumAsync(f => (long?)f.SizeBytes, cancellationToken) ?? 0;
            if (stored + length > quotas.UploadBytesPerUserTotal)
            {
                throw ApiException.RateLimited(
                    TimeSpan.FromHours(1),
                    "Yükleme alanınız doldu. Kullanmadığınız fotoğrafları silmeden yenisini yükleyemezsiniz.");
            }
        }
    }

    private static void Require(QuotaResult result)
    {
        if (!result.Allowed)
        {
            throw ApiException.RateLimited(result.RetryAfter, "Günlük yükleme sınırına ulaştınız. Daha sonra tekrar deneyin.");
        }
    }
}
