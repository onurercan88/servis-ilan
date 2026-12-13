namespace ServisIlan.Api.Infrastructure.Files;

/// <summary>
/// JPEG yapısal temizleyicisi: görüntü çözülmez, yalnızca işaretçi (marker) yapısı doğrulanıp yeniden kurulur.
/// Korunan: tablolar (DQT/DHT/DRI/DAC), kare başlığı (SOF0-2), tarama verisi, JFIF (küçük resimsiz, yalnızca başlık),
/// ICC profili (APP2) ve Adobe (APP14; CMYK/YCCK renk dönüşümü için gerekli). Yön 1 değilse yalnızca yönü taşıyan
/// en küçük EXIF yazılır. Geri kalan her şey (diğer EXIF/GPS, XMP, IPTC/APP13, yorumlar, MPF, küçük resimler,
/// dosya sonu artığı) atılır. Dosya EOI ile bitmiyorsa ya da arkasında veri varsa reddedilir.
/// </summary>
internal static class JpegSanitizer
{
    private static ReadOnlySpan<byte> JfifId => "JFIF\0"u8;
    private static ReadOnlySpan<byte> ExifId => "Exif\0\0"u8;
    private static ReadOnlySpan<byte> IccId => "ICC_PROFILE\0"u8;
    private static ReadOnlySpan<byte> AdobeId => "Adobe"u8;

    public static SanitizedImage Sanitize(ReadOnlySpan<byte> data, int maxDimension)
    {
        var kept = new List<(int Start, int Length)>();
        byte[]? jfif = null;
        var orientation = 1;
        var orientationSeen = false;
        int width = 0, height = 0;
        var sofSeen = false;
        var scans = 0;
        var pos = 2; // SOI atlandı

        while (true)
        {
            if (pos >= data.Length)
            {
                throw ImageSanitizer.Corrupt("JPEG yarım kalmış");
            }

            if (data[pos] != 0xFF)
            {
                throw ImageSanitizer.Corrupt("JPEG parçaları arasında beklenmeyen veri");
            }

            // Parça başlangıcından önce 0xFF dolgu baytları olabilir.
            var j = pos + 1;
            while (j < data.Length && data[j] == 0xFF)
            {
                j++;
            }

            if (j >= data.Length)
            {
                throw ImageSanitizer.Corrupt("JPEG yarım kalmış");
            }

            var marker = data[j];
            var markerStart = j - 1;

            if (marker == 0xD9)
            {
                if (!sofSeen || scans == 0)
                {
                    throw ImageSanitizer.Corrupt("JPEG'de görüntü verisi yok");
                }

                pos = j + 1;
                break;
            }

            // Sıfır, SOI, TEM ve RSTn bir parçanın dışında geçersizdir.
            if (marker == 0x00 || marker == 0x01 || marker == 0xD8 || marker is >= 0xD0 and <= 0xD7)
            {
                throw ImageSanitizer.Corrupt("JPEG işaretçisi geçersiz");
            }

            if (j + 2 >= data.Length)
            {
                throw ImageSanitizer.Corrupt("JPEG yarım kalmış");
            }

            var segmentLength = (data[j + 1] << 8) | data[j + 2];
            var segmentEnd = j + 1 + segmentLength;
            if (segmentLength < 2 || segmentEnd > data.Length)
            {
                throw ImageSanitizer.Corrupt("JPEG parça uzunluğu geçersiz");
            }

            var body = data[(j + 3)..segmentEnd];
            pos = segmentEnd;

            switch (marker)
            {
                case 0xC0 or 0xC1 or 0xC2:
                {
                    if (sofSeen)
                    {
                        throw ImageSanitizer.Corrupt("JPEG'de birden çok kare başlığı");
                    }

                    if (body.Length < 6)
                    {
                        throw ImageSanitizer.Corrupt("JPEG kare başlığı kısa");
                    }

                    var components = body[5];
                    if (body[0] != 8 || components is < 1 or > 4 || body.Length != 6 + (3 * components))
                    {
                        throw ImageSanitizer.Corrupt("JPEG kare başlığı geçersiz");
                    }

                    height = (body[1] << 8) | body[2];
                    width = (body[3] << 8) | body[4];
                    if (width == 0 || height == 0)
                    {
                        throw ImageSanitizer.Corrupt("JPEG boyutu sıfır");
                    }

                    if (width > maxDimension || height > maxDimension)
                    {
                        throw new InvalidImageException($"Görsel çok büyük (en fazla {maxDimension}x{maxDimension} piksel).");
                    }

                    sofSeen = true;
                    kept.Add((markerStart, segmentEnd - markerStart));
                    break;
                }

                case 0xC3 or 0xC5 or 0xC6 or 0xC7 or 0xC9 or 0xCA or 0xCB or 0xCD or 0xCE or 0xCF:
                    throw ImageSanitizer.Corrupt("desteklenmeyen JPEG türü");

                case 0xC4 or 0xDB or 0xDD or 0xCC:
                    if (body.Length == 0 || (marker == 0xDD && body.Length != 2))
                    {
                        throw ImageSanitizer.Corrupt("JPEG tablosu geçersiz");
                    }

                    kept.Add((markerStart, segmentEnd - markerStart));
                    break;

                case 0xDA:
                {
                    if (!sofSeen)
                    {
                        throw ImageSanitizer.Corrupt("JPEG tarama verisi kare başlığından önce");
                    }

                    var ns = body.Length > 0 ? body[0] : 0;
                    if (ns is < 1 or > 4 || body.Length != 1 + (2 * ns) + 3)
                    {
                        throw ImageSanitizer.Corrupt("JPEG tarama başlığı geçersiz");
                    }

                    var end = SkipEntropyCoded(data, pos);
                    scans++;
                    kept.Add((markerStart, end - markerStart));
                    pos = end;
                    break;
                }

                case 0xE0:
                    if (jfif is null && body.Length >= 14 && body[..5].SequenceEqual(JfifId))
                    {
                        // Küçük resim atılır; yalnızca başlık yeniden yazılır.
                        jfif =
                        [
                            0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0x00,
                            body[5], body[6], body[7], body[8], body[9], body[10], body[11], 0x00, 0x00,
                        ];
                    }

                    break;

                case 0xE1:
                    if (!orientationSeen && body.Length > ExifId.Length && body[..ExifId.Length].SequenceEqual(ExifId))
                    {
                        orientation = ImageSanitizer.ReadOrientation(body[ExifId.Length..]);
                        orientationSeen = true;
                    }

                    break;

                case 0xE2:
                    if (body.Length >= IccId.Length && body[..IccId.Length].SequenceEqual(IccId))
                    {
                        kept.Add((markerStart, segmentEnd - markerStart));
                    }

                    break;

                case 0xEE:
                    if (body.Length >= AdobeId.Length && body[..AdobeId.Length].SequenceEqual(AdobeId))
                    {
                        kept.Add((markerStart, segmentEnd - markerStart));
                    }

                    break;

                // Diğer APPn (APP13/IPTC, MPF, vb.) ve yorum (COM) atılır.
                case >= 0xE3 and <= 0xED:
                case 0xEF:
                case 0xFE:
                    break;

                default:
                    throw ImageSanitizer.Corrupt("desteklenmeyen JPEG işaretçisi");
            }
        }

        if (!OnlyZeros(data[pos..]))
        {
            throw ImageSanitizer.Corrupt("dosyanın sonunda fazladan veri var");
        }

        using var output = new MemoryStream(data.Length + 64);
        output.WriteByte(0xFF);
        output.WriteByte(0xD8);
        if (jfif is not null)
        {
            output.Write(jfif);
        }

        if (orientation is >= 2 and <= 8)
        {
            var tiff = ImageSanitizer.OrientationTiff(orientation);
            var length = 2 + ExifId.Length + tiff.Length;
            output.Write([0xFF, 0xE1, (byte)(length >> 8), (byte)length]);
            output.Write(ExifId);
            output.Write(tiff);
        }

        foreach (var (start, length) in kept)
        {
            output.Write(data.Slice(start, length));
        }

        output.Write([0xFF, 0xD9]);
        return new SanitizedImage(output.ToArray(), ImageKind.Jpeg, width, height);
    }

    /// <summary>
    /// Tarama verisinin (entropi kodlu) sonunu bulur: 0xFF 0x00 (dolgu) ve RSTn verinin parçasıdır, başka her
    /// 0xFF+bayt bir işaretçidir. Dönen değer, işaretçiyi (varsa önündeki 0xFF dolguyla birlikte) gösterir.
    /// </summary>
    private static int SkipEntropyCoded(ReadOnlySpan<byte> data, int start)
    {
        var i = start;
        while (true)
        {
            var relative = data[i..].IndexOf((byte)0xFF);
            if (relative < 0)
            {
                throw ImageSanitizer.Corrupt("JPEG tarama verisi yarım kalmış");
            }

            i += relative;
            var k = i + 1;
            while (k < data.Length && data[k] == 0xFF)
            {
                k++;
            }

            if (k >= data.Length)
            {
                throw ImageSanitizer.Corrupt("JPEG tarama verisi yarım kalmış");
            }

            var next = data[k];
            if (next == 0x00 || next is >= 0xD0 and <= 0xD7)
            {
                i = k + 1;
                continue;
            }

            if (i == start)
            {
                throw ImageSanitizer.Corrupt("JPEG tarama verisi boş");
            }

            return i;
        }
    }

    private static bool OnlyZeros(ReadOnlySpan<byte> rest) => rest.IndexOfAnyExcept((byte)0) < 0;
}
