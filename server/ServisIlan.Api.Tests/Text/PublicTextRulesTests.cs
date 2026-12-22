using System.Text.Json;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Auth;
using ServisIlan.Api.Features.Listings;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Json;
using ServisIlan.Api.Infrastructure.Text;
using ServisIlan.Api.Tests.Infrastructure;
using ServisIlan.Api.Tests.Listings;

namespace ServisIlan.Api.Tests.Text;

/// <summary>
/// Herkese açık metin kuralları (ad, firma adı, ilan başlığı/açıklaması/güzergâh notu): telefon gizleme, e-posta/@kullanıcı/bağlantı,
/// görünmez dolgu karakteri ve alanlar arası bölünmüş numara. Veritabanı gerektirmez.
/// </summary>
[Collection(TimedTests.Name)]
public class PublicTextRulesTests
{
    private static ApiException Rejected(Action action) => Assert.Throws<ApiException>(action);

    [Theory]
    [InlineData("ali@example.com")]
    [InlineData("Ali ali.veli@gmail.com")]
    [InlineData("ara @servisci34")]
    [InlineData("instagram: @servisci34")]
    [InlineData("t.me/servisci34")]
    [InlineData("wa.me/c/abc123")]
    [InlineData("WA.ME/905321112233")]
    [InlineData("bit.ly/3abcde")]
    [InlineData("https://example.com/servis")]
    [InlineData("http://servis.example")]
    [InlineData("ftp://x.example/a")]
    [InlineData("www.servis34.net")]
    [InlineData("servis34.com")]
    [InlineData("servis34.com.tr")]
    [InlineData("Servis Burada servis.xyz")]
    [InlineData("instagram.com/servisci")]
    [InlineData("youtu.be/abc")]
    [InlineData("ＡＬＩ＠ｅｘａｍｐｌｅ．ｃｏｍ")]            // tam genişlik
    [InlineData("ali@\u200Bexample.com")]                  // görünmez karakterle bölünmüş
    [InlineData("ht\u3164tps://example.com")]
    public void Contact_channels_are_caught(string text) =>
        Assert.True(ContactChannelGuard.ContainsChannel(text), text);

    [Theory]
    [InlineData("Yıldız Turizm A.Ş.")]
    [InlineData("Deneme Turizm Ltd. Şti.")]
    [InlineData("Güney San. ve Tic. Ltd. Şti.")]
    [InlineData("Ahmet Yılmaz Taşımacılık")]
    [InlineData("A.Ş. Servis")]
    [InlineData("Okul servisi için 16 kişilik minibüs ve şoför aranıyor. Sabah 07:30 akşam 17:45.")]
    [InlineData("Maaş 45.000 - 55.000 TL, yemek ve yol ücretsiz.")]
    [InlineData("2 araç, 14 koltuk, 07:30-17:45, 3 gün, 45 km, 2024 model, 120.000 km")]
    [InlineData("Kadıköy-Üsküdar hattı. Servis aracı var.Deneyimli şoför.")]
    [InlineData("Saat 05.30-07.30 / 16.30-18.30 arası, 05.01.2027 - 18.06.2027")]
    [InlineData("Mah. Cad. No: 5 Kat: 2 Daire: 3, Org. San. Böl.")]
    [InlineData("Fiyat 1.000,50 TL, %20 indirim, 3+1, 16+1")]
    [InlineData("Ford Transit 2.0 TDCI 2019 model")]
    [InlineData(null)]
    [InlineData("  ")]
    public void Ordinary_text_and_dotted_abbreviations_are_not_channels(string? text) =>
        Assert.False(ContactChannelGuard.ContainsChannel(text), text);

    [Fact]
    public void A_name_with_an_email_a_handle_or_a_link_is_a_400_with_the_field_name()
    {
        foreach (var bad in new[] { "Ali servis34@example.com", "Ali @servisci34", "Ali t.me/servisci34", "Ali https://example.com" })
        {
            var error = Rejected(() => ProfileValidator.CleanName(bad, "Firma adı", ProfileValidator.MaxCompanyNameLength));
            Assert.Equal(400, error.Status);
            Assert.Equal("Firma adı e-posta, kullanıcı adı (@) ya da bağlantı içeremez.", error.Message);
        }
    }

    [Theory]
    [InlineData("Yıldız Turizm A.Ş.")]
    [InlineData("Deneme Turizm Ltd. Şti.")]
    [InlineData("Mehmet Kaya")]
    [InlineData("Yıldız Turizm 2. Şube")]
    public void Ordinary_names_and_company_names_with_dotted_abbreviations_are_accepted(string name) =>
        Assert.Equal(name, ProfileValidator.CleanName(name, "Firma adı", ProfileValidator.MaxCompanyNameLength));

    [Theory]
    [InlineData("Ali 0532x111x22x33")]
    [InlineData("Ali 10532 111 22 33")]
    [InlineData("Ali 0532 111 22 331")]
    [InlineData("Ali 33 22 111 0532")]
    [InlineData("Ali 05 3 2 1 1 1 2 2 3 3")]
    [InlineData("Ali bes uc iki 111 22 33")]
    [InlineData("Ali zero five three two one one one two two three three")]
    [InlineData("Ali 0532 l11 22 33")]
    [InlineData("Ali 05\u04172 111 22 33")]
    public void A_name_that_hides_a_phone_number_is_a_400(string name)
    {
        var error = Rejected(() => ProfileValidator.CleanName(name, "Ad soyad", ProfileValidator.MaxNameLength));
        Assert.Equal("Telefon numarası yazmayın.", error.Message);
    }

    [Fact]
    public void A_company_name_and_a_contact_name_cannot_share_a_split_number()
    {
        var error = Rejected(() => ProfileValidator.Validate(
            UserRole.Company, "Ali 0532 111", "İstanbul", "Kadıköy", "22 33 Turizm", driver: null, hostess: null, DateTimeOffset.UtcNow, requireRoleSection: false));
        Assert.Equal("Telefon numarası yazmayın.", error.Message);

        var profile = ProfileValidator.Validate(
            UserRole.Company, "Ali Veli", "İstanbul", "Kadıköy", "Yıldız Turizm A.Ş.", driver: null, hostess: null, DateTimeOffset.UtcNow, requireRoleSection: false);
        Assert.Equal("Yıldız Turizm A.Ş.", profile.CompanyName);
    }

    [Theory]
    [InlineData("Ali\u3164Veli")]
    [InlineData("\u3164\u3164Ali")]
    [InlineData("Ali\u115FVeli")]
    [InlineData("Ali\uFFA0Veli")]
    [InlineData("Ali\u2800Veli")]
    [InlineData("Ali\u200BVeli")]
    public void Invisible_fillers_in_a_name_are_refused_as_invalid_characters(string name)
    {
        var error = Rejected(() => ProfileValidator.CleanName(name, "Ad soyad", ProfileValidator.MaxNameLength));
        Assert.Equal("Ad soyad geçersiz karakter içeriyor.", error.Message);
    }

    [Fact]
    public void Listing_text_rejects_channels_phones_and_fillers_with_the_field_name()
    {
        var channel = Rejected(() => ListingValidator.CleanText("Detay için t.me/servisci34", "Açıklama", 1000, required: false, multiline: true));
        Assert.Equal("Açıklama alanına e-posta, kullanıcı adı (@) ya da bağlantı yazmayın. İletişim yalnızca uygulamadaki düğmelerle kurulur.", channel.Message);

        var phone = Rejected(() => ListingValidator.CleanText("Ara 0532x111x22x33", "Güzergâh notu", 120, required: false, multiline: false));
        Assert.StartsWith("Güzergâh notu alanına telefon numarası yazmayın.", phone.Message);

        var filler = Rejected(() => ListingValidator.CleanText("Servis\u3164aranıyor", "İlan başlığı", 100, required: true, multiline: false));
        Assert.Equal("İlan başlığı geçersiz karakter içeriyor.", filler.Message);
    }

    [Fact]
    public void A_report_note_may_carry_a_link_as_evidence_but_never_a_phone()
    {
        Assert.Equal(
            "Aynı ilan https://example.com/x adresinde de var",
            ListingValidator.CleanText("Aynı ilan https://example.com/x adresinde de var", "Şikâyet notu", 1000, required: false, multiline: true, allowContactChannels: true));
        Rejected(() => ListingValidator.CleanText("Ara 0532x111x22x33", "Şikâyet notu", 1000, required: false, multiline: true, allowContactChannels: true));
    }

    [Theory]
    [InlineData("2 araç, 14 koltuk, 07:30-17:45, 3 gün, 45 km, 2024 model, 120.000 km")]
    [InlineData("Okul servisi için 16+1 koltuklu minibüs. Sabah 07:30, akşam 17:45; haftada 5 gün. Maaş 45.000 - 55.000 TL.")]
    public void Ordinary_listing_text_passes_every_rule(string description)
    {
        var request = Listing(description: description);
        var content = ListingValidator.Validate(request, new DateOnly(2026, 12, 18));
        Assert.Equal(description, content.Description);
    }

    [Theory]
    [InlineData("Servis şoförü aranıyor", "0532 111", "22 33")]
    [InlineData("Servis 0532", "Kadıköy", "111 22 33")]              // araya giren not sözcüklerden ibaret: başlık ve açıklama yan yana okunur
    [InlineData("Servis 0532", "111 22", "33")]
    [InlineData("Servis 0532 111", "22", "33")]
    [InlineData("Servis 0532", "111", "22 33")]
    [InlineData("Servis 05", "32 111", "22 33")]
    [InlineData("Servis 0", "532", "111 22 33")]
    [InlineData("Servis 0", "5 3 2", "1 1 1 2 2 3 3")]
    [InlineData("Servis 053", "2:11", "122:33")]                     // yalnızca alan sınırı kuralı yakalar (":" tek alanda ayraç değil)
    [InlineData("Servis 0532", "", "111 22 33")]
    [InlineData("Servis sıfır beş üç iki", "bir bir bir", "iki iki üç üç")]
    public void A_number_split_over_adjacent_title_route_note_and_description_is_a_400(string title, string routeNote, string description)
    {
        var request = Listing(title, routeNote, description);
        var error = Rejected(() => ListingValidator.Validate(request, new DateOnly(2026, 12, 18)));
        Assert.Equal(400, error.Status);
        Assert.Contains("birlikte bir telefon numarası", error.Message);
    }

    /// <summary>
    /// Tek tek temiz, sayı yoğun, aynı ilana ait başlık + güzergâh notu + açıklama üçlüleri. Alanlar arası kural bunları
    /// reddetmemelidir (rakam sözcük atlayarak birleştirildiğinde meşru ilanların onda birinden fazlası reddediliyordu; düzenleme de
    /// aynı denetimden geçtiği için mevcut ilanı düzeltmek bile 400 verirdi).
    /// </summary>
    public static TheoryData<string, string, string> Ordinary_listing_triples => new()
    {
        { "Şoför aranıyor, maaş 35.000 TL", "5 gün", "Sabah 07:30, akşam 17:45. 2 araç, 2 şoför. SRC 2-3-4." },
        { "Minibüs 5+1", "Üsküdar 06:30", "3 çocuk, 2 durak, 12 km, 400 TL." },
        { "Kadıköy - Üsküdar hattı için 16+1 servis şoförü", "Kadıköy 06:45, Üsküdar 07:05, 12 dakika", "Haftada 5 gün çalışılır. Ücret 45.000 TL. 2018 model Sprinter. SGK'lı." },
        { "Okul servisi şoförü aranıyor", "Hat 5, 3 durak", "25 öğrenci, 2018 model araç, günde 2 sefer, aylık 38.500 TL." },
        { "Personel servisi şoförü", "Gebze - Levent", "5 gün, 07:00 ve 17:30, 120 km, aylık 42.000 TL." },
        { "Hostes aranıyor", "Esenyurt 06:30", "5 yıl tecrübe, 25-40 yaş, 3 saat çalışma, aylık 2.500 TL." },
        { "Servis aracı kiralık 14+1", "34 ABC 123", "2019 model, 98.000 km, 5 koltuk boş, 3.500 TL/gün." },
        { "Servis 5 araç", "2 şoför, 3 hostes", "Aylık 120.000 TL ciro, 450 öğrenci." },
        { "Beşiktaş 50. Yıl okulu servisi", "12 öğrenci", "Sabah 08:00-09:00, öğleden sonra 15:30-16:30. 12 öğrenci." },
        { "Anaokulu servisi hostes", "5 yaş grubu", "Sabah 08:15, akşam 16:30. 2 hostes, 14 çocuk, 3 araç." },
        { "Servis 2005", "05:00 / 6:00", "2025 model, 251000 km, 20+1 koltuk, klimalı." },
        { "Şoför aranıyor 06.30 - 05.30 (her gün 5 sefer)", "05:15 / 6:00", "2023 model, 351 bin km, 15 kişilik. 4 araç, 6 şoför, 1 hostes." },
        { "Kartal 3 araç 5 şoför 2 gün", "2 gün", "Mesafe 1-15 km: 820 TL. Plaka 78 ZZ 8292." },
        { "Maaş 833 TL, hostes", "05:45 / 5:00", "2006 model, 249000 km, 26+1 koltuk. 2 araç, 2 şoför, 3 hostes aranıyor." },
        { "Hat devri 2018 model Sprinter", "120 bin km", "Ücret 41 000 TL, ödeme her ayın 15'inde. 2 araç, 3 şoför." },
        { "Servis 12", "34 ABC 123", "34 DEF 456 plakalı ikinci araç, 2020 model." },
        { "Osmangazi 2 araç 7 şoför 5 gün", "2 gün", "Mesafe 1-15 km: 820 TL. Plaka 78 ZZ 8292." },
        { "Esenyurt servisi Hat No 53", "21 durak", "22 yolcu, 33 koltuk, 11 yıl tecrübe, 14 km." },
        { "Sürücü aranıyor 25-45 yaş", "3-4 saat", "5-6 gün, 2-3 sefer, 07:30-17:45 arası, SRC 1 2 3 4 5 belgeleri." },
        { "16+1 Transit servis aracı 2019", "Kadıköy 05:30", "Ücret 45.000 - 55.000 TL. 5 gün 8 saat, 45 dakika mola, 2 mola." },
        { "Kadıköy 18+1 minibüs", "06:30 - 07:00", "250 öğrenci, 12 araç, 14 şoför. Plaka 34 AB 1234." },
        { "Personel servisi 20+1", "Maslak 05.30", "Her gün 3 sefer. 2024 model, 120.000 km. Maaş 50 000 - 55 000 TL." },
        { "Gebze Darıca 4 araç", "5 durak, 2 saat", "5 yıl, 2 çocuk, 3 kat, 4 daire, 120 m2 depo, 2024 model." },
        { "Okul servisi 53. Anaokulu", "21. Cadde No 11", "22 öğrenci, 33 koltuk. 2 hostes, 4 şoför, 5 araç." },
    };

    [Theory]
    [MemberData(nameof(Ordinary_listing_triples))]
    public void Ordinary_listings_with_numbers_in_every_field_are_accepted(string title, string routeNote, string description)
    {
        // Önce alanların her biri tek başına temiz olmalı (yoksa test alanlar arası kuralı sınamaz).
        Assert.False(PhoneTextGuard.ContainsPhone(title), title);
        Assert.False(PhoneTextGuard.ContainsPhone(routeNote), routeNote);
        Assert.False(PhoneTextGuard.ContainsPhone(description), description);

        var request = Listing(title, routeNote, description);
        var content = ListingValidator.Validate(request, new DateOnly(2026, 12, 18));

        Assert.Equal(title, content.Title);
        Assert.Equal(routeNote, content.RouteNote);
        Assert.Equal(description, content.Description);
    }

    [Fact]
    public void Generated_realistic_listings_are_never_read_as_a_split_phone_number()
    {
        // Sabit tohumlu 5.000 gerçekçi ilan (saat, ücret, yıl, km, plaka, kapasite, adres, tarih sayıları): tek alan ya da alanlar
        // arası kuralla reddedilen sayı 0 olmalı. Ölçüm (20.000 ilan): eski sözcük atlayan birleştirmede %16,95, şimdi 0.
        var texts = new RealisticListingTexts(20260101);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var rejected = new List<string>();
        for (var i = 0; i < 5000; i++)
        {
            var (title, routeNote, description) = (texts.Title(), texts.RouteNote(), texts.Description());
            if (PhoneTextGuard.ContainsPhone(title) || PhoneTextGuard.ContainsPhone(routeNote) || PhoneTextGuard.ContainsPhone(description) ||
                PhoneTextGuard.ContainsPhoneAcross(title, routeNote, description))
            {
                rejected.Add($"{title} | {routeNote} | {description}");
            }
        }

        Assert.True(rejected.Count == 0, $"{rejected.Count} meşru ilan reddedildi, ilki: {rejected.FirstOrDefault()}");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"{watch.Elapsed}");
    }

    private static ListingRequest Listing(string title = "Servis şoförü aranıyor", string routeNote = "Kadıköy - Üsküdar", string description = "Açıklama metni")
    {
        var body = ListingTestSupport.Request(ListingType.DriverWanted, title);
        body["routeNote"] = routeNote;
        body["description"] = description;
        var json = JsonSerializer.Serialize(body, JsonDefaults.Options);
        return JsonSerializer.Deserialize<ListingRequest>(json, JsonDefaults.Options)!;
    }
}
