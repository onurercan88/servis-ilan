using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Infrastructure.Options;

namespace ServisIlan.Api.Infrastructure.Files;

public sealed record StoredFile(string Name, DateTimeOffset LastWriteUtc, long Length);

/// <summary>
/// Yüklenen görsellerin saklandığı yer. Şimdilik yerel disk (<see cref="LocalFileStore"/>); ileride nesne depolamaya
/// (S3 vb.) geçmek yalnızca bu arayüzün yeni bir gerçeklemesidir. Ad HER ZAMAN <see cref="UploadFileNames"/> kuralına uyar.
/// </summary>
public interface IFileStore
{
    Task SaveAsync(string fileName, ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default);

    /// <summary>Dosya yoksa ya da ad geçersizse null.</summary>
    Stream? OpenRead(string fileName);

    /// <summary>Yoksa sessizce geçer (tekrarlanabilir).</summary>
    Task DeleteAsync(string fileName, CancellationToken cancellationToken = default);

    IReadOnlyList<StoredFile> List();

    /// <summary>Yazılacak yerdeki boş alan (bayt); öğrenilemiyorsa null.</summary>
    long? AvailableBytes();

    /// <summary>Yarım kalmış yazma artıklarını siler (çökme sonrası); silinen sayı.</summary>
    int DeleteTemporaryOlderThan(DateTimeOffset cutoff);
}

/// <summary>Sunucunun ürettiği dosya adı biçimi: 32 onaltılık hane + .jpg/.png. Yol gezintisi bu kuralla imkansızdır.</summary>
public static partial class UploadFileNames
{
    [GeneratedRegex("^[0-9a-f]{32}\\.(jpg|png)$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    public static bool IsValid(string? name) => name is { Length: 36 } && Pattern().IsMatch(name);

    public static string Create(string extension) => Guid.NewGuid().ToString("N") + extension;

    /// <summary>İçerik türü adın uzantısından (görsel dosyası içeriğe bakılarak yazıldığı için güvenilir).</summary>
    public static string ContentTypeOf(string name) => name.EndsWith(".png", StringComparison.Ordinal) ? "image/png" : "image/jpeg";
}

internal sealed class LocalFileStore : IFileStore
{
    private const string TemporarySuffix = ".tmp";

    private readonly string root;

    public LocalFileStore(IOptions<UploadOptions> options, IHostEnvironment environment)
    {
        root = Path.GetFullPath(options.Value.Path, environment.ContentRootPath);
        Directory.CreateDirectory(root);
    }

    public async Task SaveAsync(string fileName, ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default)
    {
        var target = PathOf(fileName) ?? throw new ArgumentException("Geçersiz dosya adı.", nameof(fileName));
        Directory.CreateDirectory(root);

        // Önce geçici dosyaya yaz, sonra taşı: yarım dosya hiçbir zaman adresten sunulmaz.
        var temporary = Path.Combine(root, $"{Guid.NewGuid():N}{TemporarySuffix}");
        try
        {
            await File.WriteAllBytesAsync(temporary, content, cancellationToken);
            File.Move(temporary, target, overwrite: false);
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }
    }

    public Stream? OpenRead(string fileName)
    {
        var path = PathOf(fileName);
        if (path is null || !File.Exists(path))
        {
            return null;
        }

        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    public Task DeleteAsync(string fileName, CancellationToken cancellationToken = default)
    {
        if (PathOf(fileName) is { } path)
        {
            TryDelete(path);
        }

        return Task.CompletedTask;
    }

    public IReadOnlyList<StoredFile> List()
    {
        if (!Directory.Exists(root))
        {
            return [];
        }

        return new DirectoryInfo(root).EnumerateFiles()
            .Where(f => UploadFileNames.IsValid(f.Name))
            .Select(f => new StoredFile(f.Name, new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero), f.Length))
            .ToList();
    }

    public long? AvailableBytes()
    {
        try
        {
            // Linux'ta verilen klasörün bağlı olduğu birim ölçülür (ayrı uploads birimi); Windows'ta sürücü.
            return new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    public int DeleteTemporaryOlderThan(DateTimeOffset cutoff)
    {
        if (!Directory.Exists(root))
        {
            return 0;
        }

        var deleted = 0;
        foreach (var file in new DirectoryInfo(root).EnumerateFiles("*" + TemporarySuffix))
        {
            if (new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero) < cutoff && TryDelete(file.FullName))
            {
                deleted++;
            }
        }

        return deleted;
    }

    /// <summary>Yalnızca üretilmiş ad biçimine uyan adlar diske dokunur; ".." ya da "/" içeren hiçbir ad geçemez.</summary>
    private string? PathOf(string fileName) => UploadFileNames.IsValid(fileName) ? Path.Combine(root, fileName) : null;

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
