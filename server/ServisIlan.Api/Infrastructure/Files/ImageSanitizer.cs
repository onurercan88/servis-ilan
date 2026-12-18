using System.Buffers.Binary;

namespace ServisIlan.Api.Infrastructure.Files;

public enum ImageKind { Jpeg, Png }

/// <summary>Temizlenmiş görsel: yalnızca görüntüyü çizmek için gerekenler (ve yön bilgisi) kalır.</summary>
public sealed record SanitizedImage(byte[] Bytes, ImageKind Kind, int Width, int Height)
{
    public string Extension => Kind == ImageKind.Jpeg ? ".jpg" : ".png";

    public string ContentType => Kind == ImageKind.Jpeg ? "image/jpeg" : "image/png";
}

/// <summary>Görsel kabul edilmedi. <see cref="IsUnsupportedType"/> true ise dosya JPEG/PNG değil; değilse bozuk/şüpheli.</summary>
public sealed class InvalidImageException(string message, bool unsupportedType = false) : Exception(message)
{
    public bool IsUnsupportedType { get; } = unsupportedType;
}

/// <summary>
/// Yüklenen görseli İÇERİĞİNE bakarak (sihirli baytlar + yapı) tanır ve yeniden yazar. Dosya adına ve istemcinin
/// bildirdiği içerik türüne HİÇ güvenilmez. Görüntü verisi yeniden sıkıştırılmaz (kalite kaybı yok); dosya,
/// doğrulanmış parçalardan yeniden kurulur. Bu yüzden EXIF/GPS, XMP, IPTC, yorum, küçük resim ve dosya sonuna
/// eklenmiş her türlü veri çıktıda YOKTUR. Yapı bozuksa, yarımsa, boyut sınırı aşılıyorsa ya da dosyanın sonunda
/// artık veri varsa (poliglot: görsel + arşiv/komut dosyası) <see cref="InvalidImageException"/> atılır.
/// Yalnızca yön bilgisi (EXIF Orientation 2-8) en küçük bir EXIF olarak korunur; istemci de aynısını yapar
/// (lib/services/photo_picker.dart), bu yüzden istemcinin temizlediği dosya burada değişmeden geçer.
/// </summary>
public static class ImageSanitizer
{
    public static SanitizedImage Sanitize(ReadOnlySpan<byte> data, int maxDimension)
    {
        if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
        {
            return JpegSanitizer.Sanitize(data, maxDimension);
        }

        if (data.Length >= 8 && data[..8].SequenceEqual(PngSanitizer.Signature))
        {
            return PngSanitizer.Sanitize(data, maxDimension);
        }

        throw new InvalidImageException("Yalnızca JPEG ve PNG görseller yüklenebilir.", unsupportedType: true);
    }

    internal static InvalidImageException Corrupt(string detail) =>
        new($"Görsel dosyası bozuk ya da desteklenmeyen bir yapıda ({detail}). Başka bir fotoğraf deneyin.");

    /// <summary>EXIF'in TIFF yapısındaki yön etiketi (1-8); okunamazsa ya da geçersizse 1 (düz). Sınır dışı okuma yapmaz.</summary>
    internal static int ReadOrientation(ReadOnlySpan<byte> tiff)
    {
        if (tiff.Length < 8)
        {
            return 1;
        }

        bool little;
        if (tiff[0] == 0x49 && tiff[1] == 0x49)
        {
            little = true;
        }
        else if (tiff[0] == 0x4D && tiff[1] == 0x4D)
        {
            little = false;
        }
        else
        {
            return 1;
        }

        if (U16(tiff, 2, little) != 42)
        {
            return 1;
        }

        // Dosyadan gelen 32 bitlik ofset ile hesaplar long yapılır: uint toplamı sarılıp sınır denetimini geçerdi (0xFFFFFFFE + 2 = 0).
        // Ofset dosya içinde değilse EXIF bozuktur: yön yok sayılır (düz), görsel reddedilmez.
        long directory = U32(tiff, 4, little);
        if (directory + 2 > tiff.Length)
        {
            return 1;
        }

        var count = U16(tiff, (int)directory, little);
        for (var n = 0; n < count; n++)
        {
            var entry = directory + 2 + (n * 12L);
            if (entry + 12 > tiff.Length)
            {
                break;
            }

            if (U16(tiff, (int)entry, little) == 0x0112)
            {
                var value = U16(tiff, (int)entry + 8, little);
                return value is >= 1 and <= 8 ? value : 1;
            }
        }

        return 1;
    }

    private static ushort U16(ReadOnlySpan<byte> s, int at, bool little) =>
        little ? BinaryPrimitives.ReadUInt16LittleEndian(s[at..]) : BinaryPrimitives.ReadUInt16BigEndian(s[at..]);

    private static uint U32(ReadOnlySpan<byte> s, int at, bool little) =>
        little ? BinaryPrimitives.ReadUInt32LittleEndian(s[at..]) : BinaryPrimitives.ReadUInt32BigEndian(s[at..]);

    /// <summary>Yalnızca yön etiketini taşıyan en küçük TIFF yapısı (26 bayt, big-endian).</summary>
    internal static byte[] OrientationTiff(int orientation) =>
    [
        0x4D, 0x4D, 0x00, 0x2A, 0x00, 0x00, 0x00, 0x08, // başlık, ilk dizin 8. bayt
        0x00, 0x01,                                     // tek etiket
        0x01, 0x12, 0x00, 0x03, 0x00, 0x00, 0x00, 0x01, // yön: tek SHORT
        0x00, (byte)orientation, 0x00, 0x00,            // değeri
        0x00, 0x00, 0x00, 0x00,                         // başka dizin yok
    ];
}
