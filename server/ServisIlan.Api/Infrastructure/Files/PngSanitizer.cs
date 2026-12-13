using System.Buffers.Binary;
using System.IO.Compression;

namespace ServisIlan.Api.Infrastructure.Files;

/// <summary>
/// PNG yapısal temizleyicisi. Her parçanın CRC'si doğrulanır; IHDR ilk, IEND son olmalı, IDAT'lar bitişik olmalı,
/// IEND'den sonra veri olmamalı. IDAT akışı SINIRLI olarak açılıp beklenen ham boyutla karşılaştırılır
/// (kesik dosya ve sıkıştırma bombası reddedilir). Korunan: IHDR, PLTE, tRNS, IDAT, IEND ve renk bilgisi
/// (gAMA, cHRM, sRGB, iCCP, cICP, sBIT, bKGD). eXIf yalnızca yön için en küçük haliyle yeniden yazılır.
/// tEXt/zTXt/iTXt (yazar, konum, XMP), tIME, pHYs, eXIf'in geri kalanı ve APNG parçaları atılır.
/// </summary>
internal static class PngSanitizer
{
    public static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly byte[] IendChunk = [0, 0, 0, 0, (byte)'I', (byte)'E', (byte)'N', (byte)'D', 0xAE, 0x42, 0x60, 0x82];

    private static readonly (int XStart, int YStart, int XStep, int YStep)[] Adam7 =
    [
        (0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2),
    ];

    public static SanitizedImage Sanitize(ReadOnlySpan<byte> data, int maxDimension)
    {
        var pos = Signature.Length;
        var first = true;
        var width = 0;
        var height = 0;
        var bitDepth = 0;
        var colorType = 0;
        var interlaced = false;
        (int Start, int Length)? ihdr = null;
        (int Start, int Length)? plte = null;
        var plteEntries = 0;
        var pre = new List<(int Start, int Length)>();    // PLTE'den önce gelmesi gerekenler
        var post = new List<(int Start, int Length)>();   // PLTE'den sonra, IDAT'tan önce
        var idat = new List<(int Start, int Length, int DataStart, int DataLength)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var idatStarted = false;
        var idatEnded = false;
        var orientation = 1;
        var orientationSeen = false;
        var iendSeen = false;

        while (pos < data.Length)
        {
            if (pos + 12 > data.Length)
            {
                throw ImageSanitizer.Corrupt("PNG parçası yarım kalmış");
            }

            var length = BinaryPrimitives.ReadUInt32BigEndian(data[pos..]);
            if (length > int.MaxValue || pos + 12L + length > data.Length)
            {
                throw ImageSanitizer.Corrupt("PNG parça uzunluğu geçersiz");
            }

            var body = data.Slice(pos + 8, (int)length);
            var typeBytes = data.Slice(pos + 4, 4);
            foreach (var c in typeBytes)
            {
                if (!char.IsAsciiLetter((char)c))
                {
                    throw ImageSanitizer.Corrupt("PNG parça türü geçersiz");
                }
            }

            var stored = BinaryPrimitives.ReadUInt32BigEndian(data[(pos + 8 + (int)length)..]);
            var computed = Crc32.Finish(Crc32.Update(Crc32.Update(Crc32.Start, typeBytes), body));
            if (stored != computed)
            {
                throw ImageSanitizer.Corrupt("PNG sağlama toplamı (CRC) tutmuyor");
            }

            var type = System.Text.Encoding.ASCII.GetString(typeBytes);
            var total = 12 + (int)length;
            var chunk = (pos, total);

            if (first)
            {
                if (type != "IHDR" || length != 13)
                {
                    throw ImageSanitizer.Corrupt("PNG başlığı (IHDR) yok");
                }

                var w = BinaryPrimitives.ReadUInt32BigEndian(body);
                var h = BinaryPrimitives.ReadUInt32BigEndian(body[4..]);
                if (w == 0 || h == 0)
                {
                    throw ImageSanitizer.Corrupt("PNG boyutu sıfır");
                }

                if (w > maxDimension || h > maxDimension)
                {
                    throw new InvalidImageException($"Görsel çok büyük (en fazla {maxDimension}x{maxDimension} piksel).");
                }

                width = (int)w;
                height = (int)h;
                bitDepth = body[8];
                colorType = body[9];
                if (!ValidDepth(colorType, bitDepth) || body[10] != 0 || body[11] != 0 || body[12] > 1)
                {
                    throw ImageSanitizer.Corrupt("PNG başlığı geçersiz");
                }

                interlaced = body[12] == 1;
                ihdr = chunk;
                first = false;
                pos += total;
                continue;
            }

            if (idatStarted && !idatEnded && type != "IDAT")
            {
                idatEnded = true;
            }

            switch (type)
            {
                case "IHDR":
                    throw ImageSanitizer.Corrupt("PNG'de birden çok başlık");

                case "PLTE":
                    if (idatStarted || plte is not null || colorType is 0 or 4 || length % 3 != 0 || length < 3 || length > 768)
                    {
                        throw ImageSanitizer.Corrupt("PNG paleti geçersiz");
                    }

                    plteEntries = (int)length / 3;
                    if (colorType == 3 && plteEntries > (1 << bitDepth))
                    {
                        throw ImageSanitizer.Corrupt("PNG paleti geçersiz");
                    }

                    plte = chunk;
                    break;

                case "IDAT":
                    if (idatEnded)
                    {
                        throw ImageSanitizer.Corrupt("PNG görüntü verisi bölünmüş");
                    }

                    if (!idatStarted && colorType == 3 && plte is null)
                    {
                        throw ImageSanitizer.Corrupt("PNG paleti eksik");
                    }

                    idatStarted = true;
                    idat.Add((pos, total, pos + 8, (int)length));
                    break;

                case "IEND":
                    if (length != 0 || !idatStarted)
                    {
                        throw ImageSanitizer.Corrupt("PNG sonu geçersiz");
                    }

                    iendSeen = true;
                    pos += total;
                    goto done;

                // Renk bilgisi (PLTE'den önce olmalı); geçersiz uzunluk sessizce atılır.
                case "gAMA" when !idatStarted && length == 4 && seen.Add(type):
                case "cICP" when !idatStarted && length == 4 && seen.Add(type):
                case "sRGB" when !idatStarted && length == 1 && seen.Add(type):
                case "cHRM" when !idatStarted && length == 32 && seen.Add(type):
                case "iCCP" when !idatStarted && ValidIccp(body) && seen.Add(type):
                case "sBIT" when !idatStarted && length == SbitLength(colorType) && seen.Add(type):
                    pre.Add(chunk);
                    break;

                case "tRNS" when !idatStarted && ValidTrns(colorType, (int)length, plteEntries, plte is not null) && seen.Add(type):
                case "bKGD" when !idatStarted && length == BkgdLength(colorType) && seen.Add(type):
                    post.Add(chunk);
                    break;

                case "eXIf":
                    if (!orientationSeen)
                    {
                        orientation = ImageSanitizer.ReadOrientation(body);
                        orientationSeen = true;
                    }

                    break;

                default:
                    // Bilinmeyen KRİTİK parça (büyük harfle başlar) çözülemez: reddet. Diğerleri atılır.
                    if (char.IsAsciiLetterUpper((char)typeBytes[0]))
                    {
                        throw ImageSanitizer.Corrupt($"desteklenmeyen PNG parçası {type}");
                    }

                    break;
            }

            pos += total;
        }

        done:
        if (first || !iendSeen || !idatStarted || ihdr is null)
        {
            throw ImageSanitizer.Corrupt("PNG yarım kalmış");
        }

        if (data[pos..].IndexOfAnyExcept((byte)0) >= 0)
        {
            throw ImageSanitizer.Corrupt("dosyanın sonunda fazladan veri var");
        }

        ValidateImageData(data, idat, width, height, bitDepth, colorType, interlaced);

        using var output = new MemoryStream(data.Length + 64);
        output.Write(Signature);
        output.Write(data.Slice(ihdr.Value.Start, ihdr.Value.Length));
        foreach (var (start, length) in pre)
        {
            output.Write(data.Slice(start, length));
        }

        if (plte is { } palette)
        {
            output.Write(data.Slice(palette.Start, palette.Length));
        }

        foreach (var (start, length) in post)
        {
            output.Write(data.Slice(start, length));
        }

        if (orientation is >= 2 and <= 8)
        {
            WriteChunk(output, "eXIf"u8, ImageSanitizer.OrientationTiff(orientation));
        }

        foreach (var chunk in idat)
        {
            output.Write(data.Slice(chunk.Start, chunk.Length));
        }

        output.Write(IendChunk);
        return new SanitizedImage(output.ToArray(), ImageKind.Png, width, height);
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> type, byte[] body)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(word, (uint)body.Length);
        output.Write(word);
        output.Write(type);
        output.Write(body);
        BinaryPrimitives.WriteUInt32BigEndian(word, Crc32.Finish(Crc32.Update(Crc32.Update(Crc32.Start, type), body)));
        output.Write(word);
    }

    /// <summary>
    /// Birleşik IDAT akışının zlib başlığını doğrular ve akışı AÇAR: çıkan bayt sayısı IHDR'dan hesaplanan beklenen
    /// ham boyutla birebir aynı olmalı. Beklenenden fazlası okunmaz (sıkıştırma bombası bellek/CPU yemez).
    /// </summary>
    private static void ValidateImageData(
        ReadOnlySpan<byte> data,
        List<(int Start, int Length, int DataStart, int DataLength)> idat,
        int width, int height, int bitDepth, int colorType, bool interlaced)
    {
        var compressedLength = idat.Sum(c => (long)c.DataLength);
        var compressed = new byte[compressedLength];
        var offset = 0;
        foreach (var chunk in idat)
        {
            data.Slice(chunk.DataStart, chunk.DataLength).CopyTo(compressed.AsSpan(offset));
            offset += chunk.DataLength;
        }

        if (compressed.Length < 6)
        {
            throw ImageSanitizer.Corrupt("PNG görüntü verisi kısa");
        }

        var cmf = compressed[0];
        var flg = compressed[1];
        if ((cmf & 0x0F) != 8 || (cmf >> 4) > 7 || ((cmf << 8) | flg) % 31 != 0 || (flg & 0x20) != 0)
        {
            throw ImageSanitizer.Corrupt("PNG görüntü verisi (zlib) geçersiz");
        }

        var expected = ExpectedRawSize(width, height, bitDepth, colorType, interlaced);
        try
        {
            using var zlib = new ZLibStream(new MemoryStream(compressed, writable: false), CompressionMode.Decompress);
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = zlib.Read(buffer, 0, buffer.Length)) > 0)
            {
                total += read;
                if (total > expected)
                {
                    throw ImageSanitizer.Corrupt("PNG görüntü verisi beklenenden büyük");
                }
            }

            if (total != expected)
            {
                throw ImageSanitizer.Corrupt("PNG görüntü verisi eksik");
            }
        }
        catch (InvalidDataException)
        {
            throw ImageSanitizer.Corrupt("PNG görüntü verisi bozuk");
        }
    }

    private static long ExpectedRawSize(int width, int height, int bitDepth, int colorType, bool interlaced)
    {
        var channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };
        long bitsPerPixel = channels * bitDepth;
        long Pass(long w, long h) => w <= 0 || h <= 0 ? 0 : h * (1 + (((w * bitsPerPixel) + 7) / 8));

        if (!interlaced)
        {
            return Pass(width, height);
        }

        long total = 0;
        foreach (var (xStart, yStart, xStep, yStep) in Adam7)
        {
            var w = width > xStart ? (width - xStart + xStep - 1) / xStep : 0;
            var h = height > yStart ? (height - yStart + yStep - 1) / yStep : 0;
            total += Pass(w, h);
        }

        return total;
    }

    private static bool ValidDepth(int colorType, int depth) => colorType switch
    {
        0 => depth is 1 or 2 or 4 or 8 or 16,
        2 or 4 or 6 => depth is 8 or 16,
        3 => depth is 1 or 2 or 4 or 8,
        _ => false,
    };

    private static int SbitLength(int colorType) => colorType switch { 0 => 1, 2 => 3, 3 => 3, 4 => 2, _ => 4 };

    private static int BkgdLength(int colorType) => colorType switch { 0 or 4 => 2, 3 => 1, _ => 6 };

    private static bool ValidTrns(int colorType, int length, int paletteEntries, bool paletteSeen) => colorType switch
    {
        0 => length == 2,
        2 => length == 6,
        3 => paletteSeen && length >= 1 && length <= paletteEntries,
        _ => false,
    };

    /// <summary>iCCP: 1-79 baytlık ad, NUL, sıkıştırma yöntemi 0, ardından en az bir bayt profil.</summary>
    private static bool ValidIccp(ReadOnlySpan<byte> body)
    {
        var nul = body.IndexOf((byte)0);
        return nul is >= 1 and <= 79 && body.Length >= nul + 3 && body[nul + 1] == 0;
    }
}
