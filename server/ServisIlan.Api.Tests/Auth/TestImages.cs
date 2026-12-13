using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using ServisIlan.Api.Infrastructure.Files;

namespace ServisIlan.Api.Tests.Auth;

/// <summary>
/// Testler için GERÇEK baytlardan küçük JPEG/PNG üretir (dosya içeriği testte kurulur). PNG tam geçerlidir (CRC'li
/// parçalar, gerçek zlib akışı). JPEG yapısal olarak geçerlidir (tablolar, kare başlığı, tarama, EOI); piksel verisi
/// sentetiktir çünkü sunucu görüntüyü çözmez, yalnızca yapıyı doğrular ve yeniden kurar.
/// </summary>
public static class TestImages
{
    public const string SecretMarker = "GIZLI-KONUM-41.0082N-28.9784E";

    // ---- JPEG ----

    public static byte[] Jpeg(int width = 8, int height = 8, int orientation = 1, bool withMetadata = true, byte[]? trailing = null, bool progressive = false)
    {
        var output = new List<byte> { 0xFF, 0xD8 };
        output.AddRange(Segment(0xE0, Concat("JFIF\0"u8.ToArray(), [1, 2, 0, 0, 72, 0, 72, 2, 2, 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF, 0x11, 0x22, 0x33, 0x44])));
        if (withMetadata)
        {
            output.AddRange(Segment(0xE1, Concat("Exif\0\0"u8.ToArray(), ExifTiff(orientation, SecretMarker))));
            output.AddRange(Segment(0xE1, Concat("http://ns.adobe.com/xap/1.0/\0"u8.ToArray(), Encoding.UTF8.GetBytes($"<x:xmpmeta>{SecretMarker}</x:xmpmeta>"))));
            output.AddRange(Segment(0xED, Concat("Photoshop 3.0\0"u8.ToArray(), Encoding.UTF8.GetBytes($"8BIM{SecretMarker}"))));
            output.AddRange(Segment(0xFE, Encoding.UTF8.GetBytes($"yorum {SecretMarker}")));
        }

        output.AddRange(Segment(0xDB, [0, .. Enumerable.Repeat((byte)16, 64)]));
        output.AddRange(Segment(progressive ? (byte)0xC2 : (byte)0xC0, [8, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 1, 1, 0x11, 0]));
        output.AddRange(Segment(0xC4, [0x00, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x05]));
        // Tarama başlığı + entropi verisi (FF00 dolgusu ve RST işaretçisi içerir).
        output.AddRange(Segment(0xDA, [1, 1, 0x00, 0, 63, 0]));
        output.AddRange([0x12, 0x34, 0xFF, 0x00, 0x56, 0xFF, 0xD0, 0x78, 0x9A, 0xBC]);
        output.AddRange([0xFF, 0xD9]);
        if (trailing is not null)
        {
            output.AddRange(trailing);
        }

        return output.ToArray();
    }

    /// <summary>Verilen yön ve gizli metin içeren TIFF (EXIF gövdesi): IFD0'da yön, açıklama ve GPS göstergesi.</summary>
    public static byte[] ExifTiff(int orientation, string secret)
    {
        var text = Encoding.ASCII.GetBytes(secret + "\0");
        var buffer = new List<byte>();
        buffer.AddRange("II*\0"u8.ToArray());
        buffer.AddRange(BitConverter.GetBytes(8));            // IFD0 ofseti
        buffer.AddRange(BitConverter.GetBytes((ushort)3));    // üç etiket
        buffer.AddRange(Entry(0x010E, 2, text.Length, 8 + 2 + (3 * 12) + 4));    // ImageDescription (ofsetle)
        buffer.AddRange(Entry(0x0112, 3, 1, orientation));    // Orientation
        buffer.AddRange(Entry(0x8825, 4, 1, 0));              // GPS IFD göstergesi
        buffer.AddRange(BitConverter.GetBytes(0));            // sonraki IFD yok
        buffer.AddRange(text);
        return buffer.ToArray();

        static byte[] Entry(ushort tag, ushort type, int count, int value) =>
            [.. BitConverter.GetBytes(tag), .. BitConverter.GetBytes(type), .. BitConverter.GetBytes(count), .. BitConverter.GetBytes(value)];
    }

    // ---- PNG ----

    public static byte[] Png(int width = 8, int height = 8, IEnumerable<(string Type, byte[] Data)>? extraBeforeIdat = null, IEnumerable<(string Type, byte[] Data)>? extraAfterIdat = null, byte[]? trailing = null, int colorType = 2)
    {
        var channels = colorType == 2 ? 3 : colorType == 6 ? 4 : 1;
        var raw = new byte[height * (1 + (width * channels))];
        for (var i = 0; i < raw.Length; i++)
        {
            raw[i] = (byte)(i % 251);
        }

        for (var row = 0; row < height; row++)
        {
            raw[row * (1 + (width * channels))] = 0;   // süzgeç türü: yok
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            zlib.Write(raw);
        }

        var ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr, (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4), (uint)height);
        ihdr[8] = 8;
        ihdr[9] = (byte)colorType;

        var output = new List<byte>(PngSignature);
        output.AddRange(Chunk("IHDR", ihdr));
        foreach (var (type, data) in extraBeforeIdat ?? [])
        {
            output.AddRange(Chunk(type, data));
        }

        output.AddRange(Chunk("IDAT", compressed.ToArray()));
        foreach (var (type, data) in extraAfterIdat ?? [])
        {
            output.AddRange(Chunk(type, data));
        }

        output.AddRange(Chunk("IEND", []));
        if (trailing is not null)
        {
            output.AddRange(trailing);
        }

        return output.ToArray();
    }

    public static IEnumerable<(string Type, byte[] Data)> PngMetadataChunks(int orientation = 6) =>
    [
        ("tEXt", Encoding.Latin1.GetBytes($"Author\0{SecretMarker}")),
        ("iTXt", Encoding.UTF8.GetBytes($"XML:com.adobe.xmp\0\0\0\0\0<x>{SecretMarker}</x>")),
        ("tIME", [0x07, 0xEA, 12, 12, 9, 0, 0]),
        ("pHYs", [0, 0, 0x0B, 0x13, 0, 0, 0x0B, 0x13, 1]),
        ("eXIf", ExifTiff(orientation, SecretMarker)),
    ];

    public static byte[] Chunk(string type, byte[] data)
    {
        var typeBytes = Encoding.ASCII.GetBytes(type);
        var chunk = new byte[12 + data.Length];
        BinaryPrimitives.WriteUInt32BigEndian(chunk, (uint)data.Length);
        typeBytes.CopyTo(chunk, 4);
        data.CopyTo(chunk, 8);
        var crc = Crc32.Finish(Crc32.Update(Crc32.Update(Crc32.Start, typeBytes), data));
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8 + data.Length), crc);
        return chunk;
    }

    public static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    // ---- Okuma yardımcıları (çıktıyı doğrulamak için) ----

    /// <summary>PNG parça türleri, sırayla.</summary>
    public static List<string> PngChunkTypes(byte[] png)
    {
        var types = new List<string>();
        var pos = 8;
        while (pos + 12 <= png.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(pos));
            types.Add(Encoding.ASCII.GetString(png, pos + 4, 4));
            pos += 12 + length;
        }

        return types;
    }

    /// <summary>İlk bulunan parçanın verisi; yoksa null.</summary>
    public static byte[]? PngChunkData(byte[] png, string type)
    {
        var pos = 8;
        while (pos + 12 <= png.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(pos));
            if (Encoding.ASCII.GetString(png, pos + 4, 4) == type)
            {
                return png.AsSpan(pos + 8, length).ToArray();
            }

            pos += 12 + length;
        }

        return null;
    }

    /// <summary>JPEG işaretçi baytları (0xE0, 0xE1, 0xDA ...), sırayla; tarama verisi atlanır.</summary>
    public static List<byte> JpegMarkers(byte[] jpeg)
    {
        var markers = new List<byte>();
        var pos = 2;
        while (pos + 2 <= jpeg.Length)
        {
            Assert.Equal(0xFF, jpeg[pos]);
            var marker = jpeg[pos + 1];
            markers.Add(marker);
            if (marker == 0xD9)
            {
                break;
            }

            var length = (jpeg[pos + 2] << 8) | jpeg[pos + 3];
            pos += 2 + length;
            if (marker == 0xDA)
            {
                while (pos + 1 < jpeg.Length && !(jpeg[pos] == 0xFF && jpeg[pos + 1] != 0x00 && jpeg[pos + 1] is < 0xD0 or > 0xD7))
                {
                    pos++;
                }
            }
        }

        return markers;
    }

    /// <summary>JPEG'deki (tek) EXIF parçasının yön değeri; EXIF yoksa null.</summary>
    public static int? JpegOrientation(byte[] jpeg)
    {
        var pos = 2;
        while (pos + 4 <= jpeg.Length && jpeg[pos + 1] != 0xD9)
        {
            var marker = jpeg[pos + 1];
            var length = (jpeg[pos + 2] << 8) | jpeg[pos + 3];
            if (marker == 0xE1 && length > 8 && Encoding.ASCII.GetString(jpeg, pos + 4, 4) == "Exif")
            {
                var tiff = jpeg.AsSpan(pos + 10, length - 8);
                return tiff.Length >= 26 ? (tiff[18] << 8) | tiff[19] : null;
            }

            if (marker == 0xDA)
            {
                break;
            }

            pos += 2 + length;
        }

        return null;
    }

    public static bool Contains(byte[] haystack, string needle) =>
        haystack.AsSpan().IndexOf(Encoding.UTF8.GetBytes(needle)) >= 0 ||
        haystack.AsSpan().IndexOf(Encoding.ASCII.GetBytes(needle)) >= 0;

    private static byte[] Segment(byte marker, byte[] body)
    {
        var length = body.Length + 2;
        return [0xFF, marker, (byte)(length >> 8), (byte)length, .. body];
    }

    private static byte[] Concat(byte[] first, byte[] second) => [.. first, .. second];
}
