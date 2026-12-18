using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Listings;

namespace ServisIlan.Api.Tests.Listings;

/// <summary>
/// Kopya ilan anahtarı: yalnızca görünüşte değişen farklar (noktalama, emoji, boşluk, büyük/küçük harf, Türkçe harf, başlık sonuna
/// eklenen TEK kısa sayaç) aynı anahtarı verir; sözcük, sayı, güzergâh ya da bölge farkı farklı ilan demektir. Kapasite ("16+1"),
/// saat ("06:30") ve ücret ("45.000") gibi iki parçalı sayı belirteçleri sayaç değildir. Veritabanı gerektirmez.
/// </summary>
public class DuplicateKeyTests
{
    private const string Title = "Okul servisi şoförü aranıyor";
    private const string Description = "Sabah 07:30 akşam 17:45, 14 koltuklu minibüs. Deneyimli şoför aranıyor.";
    private const string Route = "Kadıköy - Üsküdar";

    private static string Key(
        string title = Title,
        string description = Description,
        string routeNote = Route,
        ListingType type = ListingType.DriverWanted,
        string province = "İstanbul",
        string[]? districts = null,
        string? destinationProvince = null,
        string[]? destinationDistricts = null) =>
        ListingContent.DuplicateKeyOf(type, title, description, routeNote, province, districts ?? ["Kadıköy"], destinationProvince, destinationDistricts ?? []);

    [Theory]
    [InlineData("Okul servisi şoförü aranıyor.")]
    [InlineData("Okul servisi şoförü aranıyor!!!")]
    [InlineData("Okul servisi şoförü aranıyor 🚌")]
    [InlineData("🚌 Okul servisi şoförü aranıyor")]
    [InlineData("Okul servisi şoförü aranıyor 1")]
    [InlineData("Okul servisi şoförü aranıyor 12")]
    [InlineData("Okul servisi şoförü aranıyor ...")]
    [InlineData("Okul  servisi   şoförü aranıyor")]
    [InlineData("  Okul servisi şoförü aranıyor  ")]
    [InlineData("OKUL SERVİSİ ŞOFÖRÜ ARANIYOR")]
    [InlineData("okul servisi şoförü aranıyor")]
    [InlineData("Okul servisi soforu araniyor")]
    [InlineData("OKUL SERVISI SOFORU ARANIYOR")]
    [InlineData("Okul-servisi / şoförü, aranıyor")]
    [InlineData("Okul servisi - şoförü aranıyor")]
    [InlineData("Okul.servisi.şoförü.aranıyor")]
    [InlineData("Okul servisi şoförü aranıyor \u00A0")]
    [InlineData("Okul\tservisi\nşoförü aranıyor")]
    [InlineData("Okul serv\u200Bisi şoförü aranıyor")]
    [InlineData("Okul servisi s\u0327oförü aranıyor")]      // birleşik cedilla
    [InlineData("Okul servisi şoförü aranıyor ·")]
    [InlineData("Ｏｋｕｌ ｓｅｒｖｉｓｉ şoförü aranıyor")]
    public void Cosmetic_title_changes_keep_the_same_key(string variant) =>
        Assert.Equal(Key(), Key(title: variant));

    [Theory]
    [InlineData("Sabah 07:30 akşam 17:45, 14 koltuklu minibüs. Deneyimli şoför aranıyor")]
    [InlineData("Sabah 07:30 akşam 17:45, 14 koltuklu minibüs. Deneyimli şoför aranıyor 😊")]
    [InlineData("sabah 07.30 akşam 17.45 14 koltuklu minibüs deneyimli şoför aranıyor,")]
    [InlineData("SABAH 07:30 AKŞAM 17:45, 14 KOLTUKLU MİNİBÜS. DENEYİMLİ ŞOFÖR ARANIYOR.")]
    [InlineData("Sabah 07:30 akşam 17:45,   14 koltuklu minibüs.\nDeneyimli şoför aranıyor.")]
    [InlineData("Sabah 07:30 akşam 17:45; 14 koltuklu minibüs! Deneyimli şoför aranıyor...")]
    public void Cosmetic_description_changes_keep_the_same_key(string variant) =>
        Assert.Equal(Key(), Key(description: variant));

    [Fact]
    public void Cosmetic_route_note_changes_keep_the_same_key()
    {
        Assert.Equal(Key(), Key(routeNote: "Kadıköy – Üsküdar"));
        Assert.Equal(Key(), Key(routeNote: "kadikoy  ÜSKÜDAR."));
        Assert.Equal(Key(), Key(routeNote: "Kadıköy → Üsküdar 🚍"));
    }

    [Theory]
    [InlineData("Okul servisi şoförü aranıyor yarın")]
    [InlineData("Okul servisi şoförü arıyor")]
    [InlineData("Okul servisi hostesi aranıyor")]
    [InlineData("Okul servisi şoförü aranıyor 2024")]       // dört haneli sayı (yıl) sayaç değildir
    [InlineData("Okul servisi şoförü aranıyor 1 2")]        // iki sayaç: yalnızca sonuncusu atılır, "1" kalır (bilinçli: kuralı tek sayaçla sınırlar)
    [InlineData("Okul servisi şoförü aranıyor 16+1")]       // kapasite sayaç değildir
    [InlineData("Okul servisi şoförü aranıyor 06:30")]      // saat sayaç değildir
    [InlineData("Okul servisi şoförü aranıyor 45.000")]     // ücret sayaç değildir
    [InlineData("2 Okul servisi şoförü aranıyor")]          // baştaki sayı sözcüğün parçasıdır
    [InlineData("Okul servisi 2 şoförü aranıyor")]
    [InlineData("Okul servisi şoförü")]
    [InlineData("Servis şoförü")]
    public void Different_titles_stay_different(string other) =>
        Assert.NotEqual(Key(), Key(title: other));

    [Theory]
    [InlineData("Sabah 07:30 akşam 17:45, 16 koltuklu minibüs. Deneyimli şoför aranıyor.")]       // 14 -> 16
    [InlineData("Sabah 07:30 akşam 18:45, 14 koltuklu minibüs. Deneyimli şoför aranıyor.")]       // saat farkı
    [InlineData("Sabah 07:30 akşam 17:45, 14 koltuklu minibüs. Deneyimli şoför aranıyor 2")]      // açıklamada sondaki sayı kalır
    [InlineData("Sabah 07:30 akşam 17:45, 14 koltuklu midibüs. Deneyimli şoför aranıyor.")]
    [InlineData("")]
    public void Different_descriptions_stay_different(string other) =>
        Assert.NotEqual(Key(), Key(description: other));

    [Theory]
    [InlineData("Kadıköy - Üsküdar 2")]
    [InlineData("Kadıköy - Ataşehir")]
    [InlineData("1 numaralı hat")]
    [InlineData("")]
    public void Different_route_notes_stay_different(string other) =>
        Assert.NotEqual(Key(), Key(routeNote: other));

    [Fact]
    public void A_numbered_route_note_is_not_collapsed_with_its_siblings()
    {
        // Mevcut davranış: "1 numaralı hat" ile "2 numaralı hat" farklı ilandır, boşluk ve büyük harf farkı değildir.
        Assert.NotEqual(Key(routeNote: "1 numaralı hat"), Key(routeNote: "2 numaralı hat"));
        Assert.Equal(Key(routeNote: "1 numaralı hat"), Key(routeNote: "1  NUMARALI hat"));
        Assert.NotEqual(Key(routeNote: "Hat 1"), Key(routeNote: "Hat 2"));
    }

    [Fact]
    public void Type_and_region_still_separate_otherwise_identical_listings()
    {
        Assert.NotEqual(Key(), Key(type: ListingType.HostessWanted));
        Assert.NotEqual(Key(), Key(province: "Ankara", districts: ["Çankaya"]));
        Assert.NotEqual(Key(), Key(districts: ["Üsküdar"]));
        Assert.NotEqual(Key(), Key(districts: ["Kadıköy", "Üsküdar"]));
        Assert.NotEqual(Key(), Key(destinationProvince: "İstanbul", destinationDistricts: ["Şişli"]));
        // Bölge sırası anahtarı değiştirmez.
        Assert.Equal(Key(districts: ["Kadıköy", "Üsküdar"]), Key(districts: ["Üsküdar", "Kadıköy"]));
    }

    [Fact]
    public void Field_boundaries_are_kept_so_text_cannot_slide_between_fields()
    {
        Assert.NotEqual(
            Key(title: "Servis aranıyor", description: "Kadıköy hattı"),
            Key(title: "Servis aranıyor Kadıköy", description: "hattı"));
    }

    [Fact]
    public void A_capacity_a_clock_time_or_a_price_in_the_title_is_not_a_counter()
    {
        // Eskiden sondaki tüm kısa sayılar atılıyordu: bu başlıklar aynı anahtarı veriyor, farklı ilanlar 409 duplicate_listing alıyordu.
        Assert.NotEqual(Key(title: "Kadıköy okul servisi şoförü 16+1"), Key(title: "Kadıköy okul servisi şoförü 19+1"));
        Assert.NotEqual(Key(title: "Servis 5+1"), Key(title: "Servis 8+1"));
        Assert.NotEqual(Key(title: "Üsküdar 06:30"), Key(title: "Üsküdar 07:00"));
        Assert.NotEqual(Key(title: "Pendik hattı 45.000"), Key(title: "Pendik hattı 55.000"));
        // Aynı belirteç kozmetik farkla yazılınca aynı anahtar kalır.
        Assert.Equal(Key(title: "Servis 16+1"), Key(title: "SERVİS 16+1!!"));
        Assert.Equal(Key(title: "Servis 16+1"), Key(title: "servis 16 + 1 🚌"));
        Assert.Equal(Key(title: "Üsküdar 06:30"), Key(title: "Üsküdar 06.30"));
    }

    [Fact]
    public void Only_one_trailing_counter_is_ignored()
    {
        // Belgelenmiş uzlaşma (ürün kararı): başlık sonuna eklenen tek kozmetik sayaç yutulur.
        Assert.Equal(Key(title: "Servis şoförü"), Key(title: "Servis şoförü 1"));
        Assert.Equal(Key(title: "Hat 1"), Key(title: "Hat 2"));
        // İki sayaç eklemek ise artık aynı anahtarı vermez: yalnızca sonuncusu atılır.
        Assert.NotEqual(Key(title: "Servis şoförü"), Key(title: "Servis şoförü 1 2"));
        Assert.Equal(Key(title: "Servis şoförü 1 2"), Key(title: "Servis şoförü 1 9"));
        // Gerçek sayaç, kapasite belirtecinin ardından da yutulur.
        Assert.Equal(Key(title: "Servis 16+1"), Key(title: "Servis 16+1 2"));
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData("!!! 🚌 ...", "")]
    [InlineData("Servis 1", "servis")]
    [InlineData("Servis 123", "servis")]
    [InlineData("Servis 1234", "servis 1234")]
    [InlineData("12", "12")]                    // metnin tek sözcüğü sayıysa dokunulmaz
    [InlineData("Servis 7 2", "servis 7")]      // yalnızca TEK sondaki sayaç atılır (eskiden ikisi de atılıyordu: "servis")
    [InlineData("Hat 2", "hat")]                // belgelenmiş uzlaşma: "Hat 1" ile "Hat 2" aynı anahtardır
    [InlineData("Servis 1 2 3", "servis 1 2")]
    [InlineData("Servis 16+1", "servis 16 1")]  // kapasite: iki parçalı belirteç, sayaç değil
    [InlineData("Servis 16 + 1", "servis 16 1")]
    [InlineData("Kadıköy 06:30", "kadikoy 06 30")]
    [InlineData("Servis 45.000", "servis 45 000")]
    [InlineData("Servis 1/2", "servis 1 2")]
    [InlineData("Servis 16+1 2", "servis 16 1")] // kapasite + ardından gerçek sayaç: yalnızca sayaç atılır
    [InlineData("Servis 16 🚌 2", "servis 16")]  // emoji bağlamaz: "2" sayaçtır
    [InlineData("Servis a+1", "servis a")]       // sayıdan önce sayı yoksa belirteç değildir, "1" sayaçtır
    [InlineData("Ş.Ö.F.Ö.R", "s o f o r")]
    [InlineData("ÇAĞRI", "cagri")]
    public void The_text_normaliser_gives_the_documented_form(string? input, string expected) =>
        Assert.Equal(expected, ListingContent.DuplicateText(input, dropTrailingNumber: true));

    [Fact]
    public void The_description_normaliser_does_not_drop_trailing_numbers()
    {
        Assert.Equal("ara 5", ListingContent.DuplicateText("Ara 5", dropTrailingNumber: false));
        Assert.Equal("servis 2", ListingContent.DuplicateText("Servis 2.", dropTrailingNumber: false));
    }
}
