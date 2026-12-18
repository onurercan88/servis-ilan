using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using ServisIlan.Api.Infrastructure.Files;

namespace ServisIlan.Api.Tests.Auth;

/// <summary>
/// Görsel temizleyici: GERÇEK baytlar üzerinde. Gizli metin (konum) EXIF, XMP, IPTC, yorum, tEXt, iTXt içine konur ve
/// çıktıda HİÇ bulunmamalıdır; görüntü verisi değişmemelidir; yön korunmalıdır; bozuk/şüpheli dosya reddedilmelidir.
/// </summary>
public class ImageSanitizerTests
{
    private const int Max = 8000;

    private static SanitizedImage Clean(byte[] data) => ImageSanitizer.Sanitize(data, Max);

    private static InvalidImageException Rejected(byte[] data) => Assert.Throws<InvalidImageException>(() => Clean(data));

    [Fact]
    public void Crc32_matches_the_standard_check_value() =>
        Assert.Equal(0xCBF43926u, Crc32.Compute("123456789"u8));

    // ---- JPEG ----

    [Fact]
    public void Jpeg_metadata_is_removed_and_the_picture_data_is_untouched()
    {
        var source = TestImages.Jpeg(32, 16, orientation: 1);
        Assert.True(TestImages.Contains(source, TestImages.SecretMarker));

        var result = Clean(source);

        Assert.Equal(ImageKind.Jpeg, result.Kind);
        Assert.Equal((32, 16), (result.Width, result.Height));
        Assert.Equal(".jpg", result.Extension);
        Assert.False(TestImages.Contains(result.Bytes, TestImages.SecretMarker));
        Assert.Equal([0xE0, 0xDB, 0xC0, 0xC4, 0xDA, 0xD9], TestImages.JpegMarkers(result.Bytes));
        // Entropi verisi (FF00 dolgusu ve RST dahil) bayt bayt aynı kalır.
        Assert.True(result.Bytes.AsSpan().IndexOf(new byte[] { 0x12, 0x34, 0xFF, 0x00, 0x56, 0xFF, 0xD0, 0x78, 0x9A, 0xBC }) > 0);
        Assert.Equal([0xFF, 0xD8, 0xFF], result.Bytes[..3]);
        Assert.Equal([0xFF, 0xD9], result.Bytes[^2..]);
    }

    [Fact]
    public void Jfif_thumbnail_is_dropped_but_the_header_stays()
    {
        var result = Clean(TestImages.Jpeg());
        Assert.Equal(0xE0, result.Bytes[3]);
        Assert.Equal(16, (result.Bytes[4] << 8) | result.Bytes[5]);
        Assert.Equal("JFIF\0"u8.ToArray(), result.Bytes[6..11]);
        // Küçük resim boyutları sıfır, küçük resim baytları yok.
        Assert.Equal([0, 0], result.Bytes[18..20]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(8)]
    public void Jpeg_orientation_is_kept_as_a_minimal_exif_without_anything_else(int orientation)
    {
        var result = Clean(TestImages.Jpeg(orientation: orientation));

        Assert.Equal(orientation, TestImages.JpegOrientation(result.Bytes));
        Assert.Contains((byte)0xE1, TestImages.JpegMarkers(result.Bytes));
        Assert.False(TestImages.Contains(result.Bytes, TestImages.SecretMarker));
        Assert.False(TestImages.Contains(result.Bytes, "ImageDescription"));
    }

    [Fact]
    public void Jpeg_without_a_rotation_gets_no_exif_at_all()
    {
        var result = Clean(TestImages.Jpeg(orientation: 1));
        Assert.Null(TestImages.JpegOrientation(result.Bytes));
        Assert.DoesNotContain((byte)0xE1, TestImages.JpegMarkers(result.Bytes));
    }

    [Fact]
    public void Cleaning_twice_changes_nothing_so_an_image_the_app_already_cleaned_passes_through_unchanged()
    {
        var once = Clean(TestImages.Jpeg(orientation: 6));
        var twice = Clean(once.Bytes);
        Assert.Equal(once.Bytes, twice.Bytes);

        var png = Clean(TestImages.Png(extraBeforeIdat: TestImages.PngMetadataChunks(3)));
        Assert.Equal(png.Bytes, Clean(png.Bytes).Bytes);
    }

    [Fact]
    public void Progressive_jpeg_is_accepted()
    {
        var result = Clean(TestImages.Jpeg(progressive: true, withMetadata: false));
        Assert.Contains((byte)0xC2, TestImages.JpegMarkers(result.Bytes));
    }

    [Fact]
    public void Icc_profile_and_adobe_marker_are_kept_for_colour_fidelity()
    {
        var icc = Segment(0xE2, [.. "ICC_PROFILE\0"u8.ToArray(), 1, 1, 9, 9, 9, 9]);
        var adobe = Segment(0xEE, [.. "Adobe"u8.ToArray(), 0, 100, 0, 0, 0, 0, 2]);
        var source = InsertAfterSoi(TestImages.Jpeg(withMetadata: false), [.. icc, .. adobe]);

        var markers = TestImages.JpegMarkers(Clean(source).Bytes);

        Assert.Contains((byte)0xE2, markers);
        Assert.Contains((byte)0xEE, markers);
    }

    [Fact]
    public void Exif_in_big_endian_and_a_foreign_application_segment_are_removed()
    {
        var other = Segment(0xE4, "VENDOR-PRIVATE-DATA-MARKER"u8.ToArray());
        var source = InsertAfterSoi(TestImages.Jpeg(withMetadata: false), other);
        var result = Clean(source);
        Assert.False(TestImages.Contains(result.Bytes, "VENDOR-PRIVATE"));
        Assert.DoesNotContain((byte)0xE4, TestImages.JpegMarkers(result.Bytes));
    }

    [Fact]
    public void Jpeg_with_data_appended_after_the_end_marker_is_rejected_as_a_polyglot()
    {
        var zip = new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14, 0x00, 0x00, 0x00 };
        Assert.Contains("fazladan", Rejected(TestImages.Jpeg(trailing: zip)).Message);
        Rejected(TestImages.Jpeg(trailing: Encoding.UTF8.GetBytes("<script>alert(1)</script>")));
    }

    [Fact]
    public void Trailing_zero_padding_is_tolerated_and_dropped()
    {
        var result = Clean(TestImages.Jpeg(trailing: new byte[16]));
        Assert.Equal([0xFF, 0xD9], result.Bytes[^2..]);
    }

    [Fact]
    public void Truncated_or_mangled_jpegs_are_rejected()
    {
        var good = TestImages.Jpeg();
        Rejected(good[..^2]);                       // EOI yok
        Rejected(good[..(good.Length / 2)]);        // ortadan kesik
        Rejected(good[..3]);                        // yalnızca imza
        Rejected([0xFF, 0xD8, 0xFF]);

        var noScan = good.ToList();
        var sos = noScan.FindIndex(b => b == 0xDA) - 1;
        noScan.RemoveRange(sos, noScan.Count - sos - 2);   // tarama verisi silindi, EOI kaldı
        Rejected(noScan.ToArray());

        var garbage = good.ToArray();
        garbage[2] = 0x00;                          // işaretçi yerine rastgele bayt
        Rejected(garbage);
    }

    [Fact]
    public void Jpeg_dimensions_over_the_limit_or_zero_are_rejected()
    {
        Assert.Contains("çok büyük", Rejected(TestImages.Jpeg(8001, 10)).Message);
        Assert.Contains("çok büyük", Rejected(TestImages.Jpeg(10, 9000)).Message);
        Assert.Equal(8000, Clean(TestImages.Jpeg(8000, 8000, withMetadata: false)).Width);
        Rejected(TestImages.Jpeg(0, 10));
        Rejected(TestImages.Jpeg(10, 0));
    }

    // ---- PNG ----

    [Fact]
    public void Png_metadata_is_removed_and_the_picture_data_is_untouched()
    {
        var source = TestImages.Png(24, 12, extraBeforeIdat: TestImages.PngMetadataChunks(1), extraAfterIdat: [("tEXt", Encoding.Latin1.GetBytes("Comment\0sonradan-eklenen"))]);
        Assert.True(TestImages.Contains(source, TestImages.SecretMarker));

        var result = Clean(source);

        Assert.Equal(ImageKind.Png, result.Kind);
        Assert.Equal((24, 12), (result.Width, result.Height));
        Assert.Equal(".png", result.Extension);
        Assert.False(TestImages.Contains(result.Bytes, TestImages.SecretMarker));
        Assert.False(TestImages.Contains(result.Bytes, "sonradan-eklenen"));
        Assert.Equal(["IHDR", "IDAT", "IEND"], TestImages.PngChunkTypes(result.Bytes));
        Assert.Equal(TestImages.PngChunkData(source, "IDAT"), TestImages.PngChunkData(result.Bytes, "IDAT"));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    public void Png_orientation_is_kept_as_a_minimal_exif(int orientation)
    {
        var result = Clean(TestImages.Png(extraBeforeIdat: TestImages.PngMetadataChunks(orientation)));
        var exif = TestImages.PngChunkData(result.Bytes, "eXIf");

        Assert.NotNull(exif);
        Assert.Equal(26, exif!.Length);
        Assert.Equal(orientation, (exif[18] << 8) | exif[19]);
        Assert.False(TestImages.Contains(exif, TestImages.SecretMarker));
        Assert.Equal(["IHDR", "eXIf", "IDAT", "IEND"], TestImages.PngChunkTypes(result.Bytes));
    }

    [Fact]
    public void Png_colour_chunks_are_kept()
    {
        var result = Clean(TestImages.Png(extraBeforeIdat:
        [
            ("gAMA", [0, 1, 0x86, 0xA0]),
            ("sRGB", [0]),
            ("tEXt", Encoding.Latin1.GetBytes("Title\0x")),
        ]));
        Assert.Equal(["IHDR", "gAMA", "sRGB", "IDAT", "IEND"], TestImages.PngChunkTypes(result.Bytes));
    }

    [Fact]
    public void Png_with_a_wrong_checksum_is_rejected()
    {
        var png = TestImages.Png();
        png[^1] ^= 0xFF;                           // IEND CRC'si bozuk
        Assert.Contains("CRC", Rejected(png).Message);

        var idat = TestImages.Png();
        idat[40] ^= 0x01;                          // görüntü verisi bozuk -> CRC tutmaz
        Rejected(idat);
    }

    [Fact]
    public void Truncated_png_or_data_after_the_end_chunk_is_rejected()
    {
        var png = TestImages.Png();
        Rejected(png[..^6]);
        Rejected(png[..20]);
        Rejected(png[..8]);
        Rejected(TestImages.Png(trailing: [0x50, 0x4B, 0x03, 0x04]));
        Rejected(TestImages.Png(trailing: Encoding.UTF8.GetBytes("<?php system($_GET['c']); ?>")));
    }

    [Fact]
    public void Png_structure_violations_are_rejected()
    {
        var good = TestImages.Png();

        // IHDR ilk değil.
        var noHeader = TestImages.PngSignature.Concat(TestImages.Chunk("tEXt", Encoding.Latin1.GetBytes("a\0b"))).Concat(good.Skip(8)).ToArray();
        Rejected(noHeader);

        // IDAT yok.
        var noData = TestImages.PngSignature.Concat(good.Skip(8).Take(25)).Concat(TestImages.Chunk("IEND", [])).ToArray();
        Rejected(noData);

        // Bilinmeyen KRİTİK parça (çözülemez).
        Rejected(TestImages.Png(extraBeforeIdat: [("ZZZZ", [1, 2, 3])]));

        // Bilinmeyen yardımcı parça sessizce atılır.
        Assert.Equal(["IHDR", "IDAT", "IEND"], TestImages.PngChunkTypes(Clean(TestImages.Png(extraBeforeIdat: [("zzZz", [1, 2, 3])])).Bytes));
    }

    [Fact]
    public void Png_whose_pixel_data_does_not_match_its_header_is_rejected_including_decompression_bombs()
    {
        // Başlık 8x8 diyor ama akış 64x64'lük veri açıyor (bomba): beklenenden büyük.
        var big = TestImages.Png(64, 64);
        var small = TestImages.Png(8, 8);
        var mismatched = small.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(mismatched.AsSpan(16), 4);
        BinaryPrimitives.WriteUInt32BigEndian(mismatched.AsSpan(20), 4);          // başlık 4x4 diyor, akış 8x8
        FixIhdrCrc(mismatched);
        Assert.Contains("beklenenden", Rejected(mismatched).Message);

        // Akış başlıktan KÜÇÜK (eksik veri).
        var short1 = big.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(short1.AsSpan(16), 200);
        BinaryPrimitives.WriteUInt32BigEndian(short1.AsSpan(20), 200);
        FixIhdrCrc(short1);
        Assert.Contains("eksik", Rejected(short1).Message);

        // Gerçekten büyük bomba: 4000x4000 piksel boş veri çok küçük akışa sıkışır; başlık 8x8 ise reddedilir.
        var raw = new byte[4000 * (1 + (4000 * 3))];
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            zlib.Write(raw);
        }

        Assert.True(compressed.Length < 100_000);
        var bomb = TestImages.PngSignature
            .Concat(TestImages.Chunk("IHDR", [.. small.Skip(16).Take(13)]))
            .Concat(TestImages.Chunk("IDAT", compressed.ToArray()))
            .Concat(TestImages.Chunk("IEND", []))
            .ToArray();
        Assert.Contains("beklenenden", Rejected(bomb).Message);
    }

    [Fact]
    public void Png_dimensions_over_the_limit_are_rejected_before_any_decompression()
    {
        var png = TestImages.Png(8, 8);
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(16), 8001);
        FixIhdrCrc(png);
        Assert.Contains("çok büyük", Rejected(png).Message);

        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(16), 0);
        FixIhdrCrc(png);
        Rejected(png);
    }

    [Fact]
    public void Palette_and_grayscale_pngs_are_accepted()
    {
        var gray = Clean(TestImages.Png(10, 10, colorType: 0));
        Assert.Equal(["IHDR", "IDAT", "IEND"], TestImages.PngChunkTypes(gray.Bytes));
        var rgba = Clean(TestImages.Png(10, 10, colorType: 6));
        Assert.Equal(ImageKind.Png, rgba.Kind);
    }

    // ---- Bozuk EXIF dizin ofseti (uint taşması) ----

    /// <summary>Başlığı geçerli, ilk dizin ofseti verilen değer olan en küçük TIFF (dizin ofseti dosyanın dışında kalabilir).</summary>
    private static byte[] TiffWithDirectoryOffset(uint offset, bool little)
    {
        var tiff = new byte[16];
        tiff[0] = tiff[1] = little ? (byte)0x49 : (byte)0x4D;
        if (little)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(2), 42);
            BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(4), offset);
        }
        else
        {
            BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(2), 42);
            BinaryPrimitives.WriteUInt32BigEndian(tiff.AsSpan(4), offset);
        }

        return tiff;
    }

    public static TheoryData<uint, bool> BadDirectoryOffsets()
    {
        var data = new TheoryData<uint, bool>();
        foreach (var little in new[] { true, false })
        {
            // 0xFFFFFFFE ve 0xFFFFFFFF uint toplamında sarılıp denetimi geçerdi (ArgumentOutOfRangeException, 500).
            foreach (var offset in new uint[] { 15, 16, 17, 100, int.MaxValue, 0x80000000u, 0xFFFFFFFCu, 0xFFFFFFFDu, 0xFFFFFFFEu, 0xFFFFFFFFu })
            {
                data.Add(offset, little);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(BadDirectoryOffsets))]
    public void An_exif_directory_offset_outside_the_data_is_ignored_not_an_error(uint offset, bool little) =>
        Assert.Equal(1, ImageSanitizer.ReadOrientation(TiffWithDirectoryOffset(offset, little)));

    [Theory]
    [MemberData(nameof(BadDirectoryOffsets))]
    public void Jpeg_with_a_bad_exif_directory_offset_is_accepted_without_orientation(uint offset, bool little)
    {
        var exif = Segment(0xE1, [.. "Exif\0\0"u8.ToArray(), .. TiffWithDirectoryOffset(offset, little)]);
        var result = Clean(InsertAfterSoi(TestImages.Jpeg(withMetadata: false), exif));

        Assert.Equal(ImageKind.Jpeg, result.Kind);
        Assert.Null(TestImages.JpegOrientation(result.Bytes));
        Assert.DoesNotContain((byte)0xE1, TestImages.JpegMarkers(result.Bytes));
    }

    [Theory]
    [MemberData(nameof(BadDirectoryOffsets))]
    public void Png_with_a_bad_exif_directory_offset_is_accepted_without_orientation(uint offset, bool little)
    {
        var result = Clean(TestImages.Png(extraBeforeIdat: [("eXIf", TiffWithDirectoryOffset(offset, little))]));

        Assert.Equal(ImageKind.Png, result.Kind);
        Assert.Equal(["IHDR", "IDAT", "IEND"], TestImages.PngChunkTypes(result.Bytes));
    }

    [Fact]
    public void A_valid_orientation_next_to_the_boundary_is_still_read()
    {
        // ExifTiff düzeni: başlık 8 bayt, dizin 8'de (etiket sayısı 2 bayt), ardından 12 baytlık girdiler: ImageDescription 10-21,
        // Orientation 22-33 (değer 30-31), GPS göstergesi 34-45; sonra 4 bayt "sonraki dizin" ve metin.
        var tiff = TestImages.ExifTiff(6, "x");
        Assert.Equal(6, ImageSanitizer.ReadOrientation(tiff));

        // Sınır: yön girdisi (22-33) kesilen verinin son baytında bitiyorsa okunur; bir bayt eksikse (girdi sığmıyor) yok sayılır.
        // 33 baytta sınır denetimi olmasaydı değer baytları (30-31) yine okunurdu ve 6 dönerdi; yani bu satır sınırın kendisini sınar.
        Assert.Equal(6, ImageSanitizer.ReadOrientation(tiff[..34]));
        Assert.Equal(1, ImageSanitizer.ReadOrientation(tiff[..33]));
        Assert.Equal(1, ImageSanitizer.ReadOrientation(tiff[..31]));   // değer baytları da kesik: denetimsiz okuma burada sınır dışına taşardı

        var truncated = tiff[..(8 + 2 + 12)];   // ilk etiket tam, geri kalanı kesik: yön etiketi ikincidir
        Assert.Equal(1, ImageSanitizer.ReadOrientation(truncated));
        Assert.Equal(1, ImageSanitizer.ReadOrientation(tiff[..9]));
        Assert.Equal(1, ImageSanitizer.ReadOrientation([]));
    }

    // ---- Tür tanıma ----

    [Fact]
    public void Anything_that_is_not_jpeg_or_png_is_refused_whatever_it_claims_to_be()
    {
        var gif = Encoding.ASCII.GetBytes("GIF89a").Concat(new byte[40]).ToArray();
        var text = Encoding.UTF8.GetBytes("Bu bir fotoğraf değil.");
        var exe = new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00 };
        var svg = Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'><script>alert(1)</script></svg>");
        var webp = Encoding.ASCII.GetBytes("RIFF\0\0\0\0WEBPVP8 ").Concat(new byte[20]).ToArray();

        foreach (var data in new[] { gif, text, exe, svg, webp, Array.Empty<byte>(), new byte[] { 0xFF }, new byte[] { 0x89, 0x50, 0x4E, 0x47 } })
        {
            Assert.True(Rejected(data).IsUnsupportedType || data.Length < 8);
        }

        Assert.Contains("JPEG ve PNG", Rejected(gif).Message);
    }

    // ---- yardımcılar ----

    private static byte[] Segment(byte marker, byte[] body)
    {
        var length = body.Length + 2;
        return [0xFF, marker, (byte)(length >> 8), (byte)length, .. body];
    }

    private static byte[] InsertAfterSoi(byte[] jpeg, byte[] segment) => [.. jpeg[..2], .. segment, .. jpeg[2..]];

    private static void FixIhdrCrc(byte[] png)
    {
        var crc = Crc32.Compute(png.AsSpan(12, 17));
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(29), crc);
    }
}
