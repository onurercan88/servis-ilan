using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Tests.Text;

/// <summary>
/// PhoneTextGuard gizleme yöntemleri (canlı denetimde ilan başlığı/açıklaması/güzergâh notunda ve ad alanlarında kabul edilen
/// biçimler) ve meşru ilan metinlerinin geçmesi. Numara uydurmadır (0532 111 22 33). Bu bir silahlanma yarışıdır:
/// yakalanamayanlar <see cref="Known_gaps_are_documented"/> (tek alan) ve <see cref="Known_cross_field_gaps_are_documented"/> (alanlar arası)
/// altında sabitlenir, böylece iyileştirme de gerileme de görünür olur.
/// </summary>
public class PhoneTextGuardEvasionTests
{
    public static TheoryData<string> Hidden_numbers => new()
    {
        // Harf ayraçlı rakam grupları.
        "0532x111x22x33",
        "0532a111b22c33",
        "0532 abc 123 abc 45 abc 67",
        "0 5 3 2 x 1 1 1 y 2 2 z 3 3",
        // Görünmez dolgu karakterleri (Hangul dolgu, sıfır genişlikli, yumuşak tire, kelime birleştirici...).
        "0532\u3164111\u316422\u316433",
        "0532\u115F111\u115F22\u115F33",
        "0532\uFFA0111\uFFA022\uFFA033",
        "05\u200B32\u200B111\u200B22\u200B33",
        "0\u20605\u20603\u206032\u2060111 22 33",
        "05\u00AD32 111 22 33",
        "\uFEFF0532\uFEFF111\uFEFF22\uFEFF33",
        "0\u3164\u31645\u3164\u31643\u31642\u3164\u31641\u31641\u31641\u31642\u31642\u31643\u31643",
        // Rakam sözcükleri ve karışık yazım.
        "bes uc iki 111 22 33",
        "zero five three two one one one two two three three",
        "ZERO FIVE THREE TWO ONE ONE ONE TWO TWO THREE THREE",
        "0 bes 3 iki 1 bir 1 iki 2 uc 3",
        "0 beş 3 iki 1 bir 1 iki 2 üç 3",
        "0532 111 22 otuz uc",
        "0532 111 22 thirty three",
        "sıfırbeşüçikibirbirbirikiikiüçüç",
        "sifir bes uc iki bir bir bir iki iki uc uc",
        "0532 bir bir bir 22 33",
        "Ara 0532 bir iki 3 45 67",
        // Ek bitişik rakam.
        "10532 111 22 33",
        "0532 111 22 331",
        "053211122339",
        "905321112233",
        // Benzer görünen harfler.
        "0532 l11 22 33",
        "0532 I11 22 33",
        "05\u04172 111 22 33",
        "O532 111 22 33",
        "O5\u04172 1Z3 4S 67",
        "S32 I23 45 67",
        "0532 ll1 22 33",
        "0532 l 11 22 33",
        // Ters grup sırası.
        "33 22 111 0532",
        "67 45 123 532",
        // Tek tek rakamlar ve kısmen ayrık gruplar.
        "05 3 2 1 1 1 2 2 3 3",
        "0 5 3 2 1 1 1 2 2 3 3",
        "5 3 2 1 2 3 4 5 6 7",
        "0 5 32 123 45 67",
        "05 32 123 45 67",
        "+90 5 32 123 45 67",
        "532 1 2 3 4 5 6 7",
        "0(5)32 123 45 67",
        "53 21 11 22 33",
        "05 32 11 12 23 3",
        // Eski sağlam davranış (gerileme olmasın).
        "0532 111 22 33",
        "+90 (532) 111-22-33",
        "0.532.111.22.33",
        "０５３２１１１２２３３",
        "0532🚌111🚌22🚌33",
    };

    [Theory]
    [MemberData(nameof(Hidden_numbers))]
    public void A_hidden_number_is_caught_on_its_own_and_inside_a_sentence(string text)
    {
        Assert.True(PhoneTextGuard.ContainsPhone(text), text);
        Assert.True(PhoneTextGuard.ContainsPhone("Servis şoförü aranıyor. Ara " + text + " akşam"), text);
        Assert.True(PhoneTextGuard.ContainsPhone(text + " Kadıköy"), text);
    }

    /// <summary>
    /// Noktalama ayraçlı düzensiz gruplama ("05.32.123.45.67"): boşluklu eşi zaten yakalanıyordu. Noktalama ayraçlarında yalnızca
    /// "0" ya da "90" ile başlayan pencere numara sayılır (kapasite listesi ve saat dizileri için, aşağıdaki kabul listesine bakın).
    /// </summary>
    public static TheoryData<string> Punctuation_grouped_numbers => new()
    {
        "05.32.123.45.67",
        "05-32-123-45-67",
        "05/32/123/45/67",
        "05,32,123,45,67",
        "05_32_123_45_67",
        "05+32+123+45+67",
        "0-5-32-111-22-33",
        "0.53.21.11.22.33",
        "0.5.32.111.22.33",
        "05.3.2.111.22.33",
        "05.321.112.233",
        "05-321-112-233",
        "+90 5-32-123-45-67",
        "+90 5.32.123.45.67",
        "90.532.111.22.33",
        "0 5-32 123.45 67",
    };

    [Theory]
    [MemberData(nameof(Punctuation_grouped_numbers))]
    public void A_number_grouped_with_punctuation_is_caught_on_its_own_and_inside_a_sentence(string text)
    {
        Assert.True(PhoneTextGuard.ContainsPhone(text), text);
        Assert.True(PhoneTextGuard.ContainsPhone("Servis şoförü aranıyor. Ara " + text + " akşam"), text);
        Assert.True(PhoneTextGuard.ContainsPhone(text + " Kadıköy"), text);
    }

    /// <summary>
    /// Sıkışık saat yazımları ("0530 0830") ve kapasite listeleri ("5+1 8+1 14+1 16+1") numara değildir. Telefon kalıplarının sonda
    /// ek rakamı ve ayraçları serbest bırakması bunları da yakalıyordu; ek rakam artık yalnızca TEK ve sonrasında rakam yoksa serbest,
    /// "+" ayracı da yalnızca "0"/"90" ile başlayan pencerede sayılır.
    /// </summary>
    public static TheoryData<string> Clock_and_capacity_sequences => new()
    {
        "Saat 0530 0830 1630 1830",
        "0530 0830 1630 1830",
        "Vardiya 0500-1300 / 1300-2100",
        "0530-0830 / 1630-1830 arası",
        "Seferler: 0530 0600 0630 0700 0730 0800",
        "0500 0800 1100 1400 1700",
        "Sabah 0530-0830, akşam 1630-1930",
        "No 0530 1234 5678 9012",
        "Seri 0531234567890",
        "Filomuzda 5+1 8+1 14+1 16+1 araç var",
        "Kapasite 5+1 8+1 14+1 16+1 19+1",
        "Araçlar: 5+1, 8+1, 14+1, 16+1, 19+1",
        "5+1 / 8+1 / 14+1 / 16+1",
        "Saat 05.30, 06.30, 07.30, 16.30, 17.30",
        "Vardiyalar 05-13, 13-21, 21-05, 07-15",
        "Hatlar 5, 53, 21, 11, 22, 33, 14, 16",
        "Plaka 34 ABC 123, 34 DEF 456, 06 GHI 789",
    };

    [Theory]
    [MemberData(nameof(Clock_and_capacity_sequences))]
    public void Clock_and_capacity_sequences_are_not_phone_numbers(string text)
    {
        Assert.False(PhoneTextGuard.ContainsPhone(text), text);
        Assert.False(PhoneTextGuard.ContainsPhone("Servis şoförü aranıyor. " + text + " Kadıköy"), text);
    }

    public static TheoryData<string> Legitimate_texts => new()
    {
        "2 araç, 14 koltuk, 07:30-17:45, 3 gün, 45 km, 2024 model, 120.000 km",
        "Okul servisi için 16 kişilik minibüs ve şoför aranıyor. Sabah 07:30 akşam 17:45, haftada 5 gün.",
        "Maaş 45.000 - 55.000 TL, yemek ve yol ücretsiz",
        "Maaş 50 000 - 55 000 TL",
        "Maaş 500 000 550 000 TL",
        "Maaş 50 000 55 000 TL",
        "Ford Transit 2019 model, 16+1 koltuk, 120.000 km, klimalı",
        "Mercedes Sprinter 515 CDI, 2018 model, 20+1 koltuk",
        "Kadıköy - Üsküdar hattı, 3 durak, 12 dakika",
        "Saat 05.30-07.30 / 16.30-18.30 arası, 05.01.2027 - 18.06.2027",
        "07:30-17:45 / 08:00-18:00 / 09:00-19:00 / 10:00-20:00 vardiya",
        "Fiyat 10.500.000 - 12.500.000 TL",
        "1.000 - 5.500 - 12.000 - 25.000 TL kademeli ödeme",
        "SRC 1 2 3 4 5 belgeleri, D sınıfı ehliyet, 25 yıl deneyim",
        "34 ABC 123 plakalı araç, 17 koltuk",
        "iki bir tane servis aracı, bir şoför, üç gün",
        "Üç dört kişilik küçük ekip, beş yıl tecrübe, altı ay deneme",
        "Yaş 25-45 arası, 3 çocuklu aile, 4 kişi",
        "5 gün 8 saat, 45 dakika mola, 2 mola",
        "Plaka 34 ABC 12, 2020 model, 14+1, 98.000 km, 3. el",
        "Bir servis firması olarak iki araç ve üç şoför arıyoruz",
        "Sosyal güvence, SGK, sigorta, bol kazanç, sol şerit, Zonguldak hattı",
        "Haftada 6 gün, günde 2 sefer, sefer başı 450 TL, aylık 30.000 TL",
        "Yıldız Turizm Ltd. Şti.",
        "Ali Veli",
    };

    [Theory]
    [MemberData(nameof(Legitimate_texts))]
    public void Ordinary_listing_text_is_not_a_phone_number(string text) =>
        Assert.False(PhoneTextGuard.ContainsPhone(text), text);

    [Theory]
    [InlineData("Ara 0532 111 22", "33")]
    [InlineData("Ara 0532x111", "22x33")]
    [InlineData("Servis 0532", "111 22 33")]
    [InlineData("Servis 0532 111", "22 33")]
    [InlineData("Servis 0532 111 22 3", "3")]
    [InlineData("Servis 05", "32 111 22 33")]
    [InlineData("Servis 053", "2 111 22 33")]
    [InlineData("Servis 532", "111 22 33")]
    [InlineData("Servis +90 532", "111 22 33")]
    [InlineData("Servis 0532.111", "22.33")]
    [InlineData("Servis 0532-111", "22-33")]
    [InlineData("Servis 0532/111", "22/33")]
    [InlineData("Servis 053", "2:11:122:33")]                       // iki nokta ayracı yalnızca alanlar arası okumada geçer
    [InlineData("Servis sıfır beş üç iki bir", "bir bir iki iki üç üç")]
    public void A_number_split_over_two_adjacent_fields_is_caught_when_the_fields_are_scanned_together(string first, string second)
    {
        Assert.False(PhoneTextGuard.ContainsPhone(first), first);
        Assert.False(PhoneTextGuard.ContainsPhone(second), second);
        Assert.True(PhoneTextGuard.ContainsPhoneAcross(first, second));
        // Aradaki alan yalnızca harflerden oluşsa da (alt küme okuması) ve boş alanlar atlanarak aynı sonuç çıkar.
        Assert.True(PhoneTextGuard.ContainsPhoneAcross(first, "Orta alan harflerden ibaret", second));
        Assert.True(PhoneTextGuard.ContainsPhoneAcross(first, null, "", second));
    }

    [Theory]
    [InlineData("Servis 0532", "111 22", "33")]
    [InlineData("Servis 0532 111", "22", "33")]
    [InlineData("Servis 0532", "111", "22 33")]
    [InlineData("Servis 05", "32 111", "22 33")]
    [InlineData("Servis 0", "532", "111 22 33")]
    [InlineData("Servis 0", "5 3 2", "1 1 1 2 2 3 3")]
    [InlineData("Servis 05", "32 11", "1 22 33")]
    [InlineData("Servis 053", "2:11", "122:33")]                   // iki nokta ayracı yalnızca alanlar arası okumada geçer
    [InlineData("Servis sıfır beş üç iki", "bir bir bir", "iki iki üç üç")]
    public void A_number_split_over_three_adjacent_fields_is_caught(string title, string note, string description)
    {
        Assert.False(PhoneTextGuard.ContainsPhone(title), title);
        Assert.False(PhoneTextGuard.ContainsPhone(note), note);
        Assert.False(PhoneTextGuard.ContainsPhone(description), description);
        Assert.True(PhoneTextGuard.ContainsPhoneAcross(title, note, description));
    }

    [Fact]
    public void Three_fields_with_a_number_in_each_part_are_caught_and_ordinary_fields_are_not()
    {
        Assert.True(PhoneTextGuard.ContainsPhoneAcross("Servis 0532", "111 22", "33"));
        Assert.True(PhoneTextGuard.ContainsPhoneAcross("Servis 0532", "Kadıköy", "111 22 33"));
        Assert.False(PhoneTextGuard.ContainsPhoneAcross("Okul servisi şoförü aranıyor", "Kadıköy - Üsküdar", "2 araç, 14 koltuk, 07:30-17:45, 3 gün, 45 km, 2024 model, 120.000 km"));
        Assert.False(PhoneTextGuard.ContainsPhoneAcross());
        Assert.False(PhoneTextGuard.ContainsPhoneAcross(null, "  ", ""));
    }

    [Theory]
    [InlineData("Şoför aranıyor, maaş 35.000 TL", "5 gün", "Sabah 07:30, akşam 17:45. 2 araç, 2 şoför. SRC 2-3-4.")]
    [InlineData("Minibüs 5+1", "Üsküdar 06:30", "3 çocuk, 2 durak, 12 km, 400 TL.")]
    [InlineData("Servis 5", "30 06", "45 dakika, 2 sefer")]               // rakamdan oluşan alanlar zinciri sürdürür, ama numara biçimi yok
    [InlineData("Servis 2005", "05:00 / 6:00", "2025 model, 251000 km")]   // notu yalnızca saat olan ilan: kısa "05" ile başlayan pencere sayılmaz
    public void Numbers_at_the_edges_of_ordinary_fields_are_not_a_split_number(string title, string note, string description) =>
        Assert.False(PhoneTextGuard.ContainsPhoneAcross(title, note, description), $"{title} | {note} | {description}");

    [Fact]
    public void Invisible_characters_are_ignored_not_treated_as_separators()
    {
        // Bölünmüş "0532" bitişik sayılır: ilk üç hane bitişik olmalı kuralı da atlatılamaz.
        Assert.True(PhoneTextGuard.ContainsPhone("5\u200B3\u200B2 111 22 33"));
        Assert.Equal("0532", PhoneTextGuard.StripInvisible("05\u200B3\u31642\uFE0F"));
        Assert.False(PhoneTextGuard.ContainsPhone("Servis\u3164\u3164aranıyor"));
    }

    [Theory]
    [InlineData(0x3164, true)]
    [InlineData(0x115F, true)]
    [InlineData(0xFFA0, true)]
    [InlineData(0x2800, true)]
    [InlineData(0xFE0F, false)] // emoji değişim seçicisi: meşru emoji dizilerinin parçası
    [InlineData('a', false)]
    [InlineData(0x1F68C, false)]
    public void Only_blank_filler_letters_are_rejected_by_the_validators(int codePoint, bool filler) =>
        Assert.Equal(filler, PhoneTextGuard.IsInvisibleFiller(codePoint));

    /// <summary>
    /// Bilinen atlatmalar: bilerek yakalanmayanlar. Bir yöntem yakalanır hale gelirse bu test kırılır ve satır listeden
    /// taşınarak <see cref="Hidden_numbers"/> altına alınmalıdır.
    /// </summary>
    [Theory]
    [InlineData("HTML varlığı &#48;&#53;&#51;&#50; 111 22 33")]          // istemci HTML çözmez: okunmaz
    [InlineData("sıfır beş yüz otuz iki yüz on bir yirmi iki otuz üç")]    // yüzlü yazım
    [InlineData("sıfır beş yüz otuz iki, yüz on bir, yirmi iki, otuz üç")]
    [InlineData("5-32-123-45-67")]                                       // noktalama ayraçlı gruplamada başta 0/90 yoksa (kapasite listesiyle karışır)
    [InlineData("5.32.123.45.67")]
    [InlineData("05*32*111*22*33")]                                      // ayraç olarak yalnızca boşluk, parantez ve . - / , _ + okunur
    [InlineData("05:32:111:22:33")]                                      // ":" saat ayracıdır, bilerek yok
    [InlineData("0532 111 22 3312")]                                     // iki ek rakam: tek ek rakam kuralı (sıkışık saat dizileri için)
    public void Known_gaps_are_documented(string text) =>
        Assert.False(PhoneTextGuard.ContainsPhone(text), text);

    /// <summary>
    /// Bilinen yanlış pozitif (kaçak değil): tam 12 haneli ve "05" ile başlayan sıkışık saat dizisi, ek rakamlı numaradan
    /// ("0532 111 22 331") ayırt edilemez. Eski kalıp bunu kabul ediyordu; 4+4+4 sıkışık saat yazımı nadirdir.
    /// </summary>
    [Fact]
    public void A_twelve_digit_clock_run_starting_with_05_is_still_read_as_a_number()
    {
        Assert.True(PhoneTextGuard.ContainsPhone("Sefer 0530 0615 0700"));
        Assert.False(PhoneTextGuard.ContainsPhone("Sefer 0530 0615"));
    }

    /// <summary>
    /// Alanlar arası bilinen kaçaklar: araya sözcük giren ("Ara", "aranıyor", "ve", bir ilçe adı) ya da bir rakam öbeğinin
    /// ORTASINDAN bölünen numaralar. Sözcük atlayarak rakam birleştirmek meşru ilanların %11-17'sini reddettiği için bilerek
    /// yapılmaz; alan sınırında yan yana duran rakamlar (<see cref="A_number_split_over_two_adjacent_fields_is_caught_when_the_fields_are_scanned_together"/>)
    /// yakalanır. Bir kaçak kapanırsa bu test kırılır; satır yukarıdaki yakalama listesine taşınmalıdır.
    /// </summary>
    [Theory]
    [InlineData("Başlık 0532 111", "Not 22 33", "")]
    [InlineData("Servis 0532", "Ara 111 22 33", "")]
    [InlineData("Servis 0532", "Ara 111 22", "33")]
    [InlineData("Servis 0532 111 aranıyor", "Kadıköy hattı", "22 33")]
    [InlineData("Servis 0532 aranıyor", "Açıklama 111 22", "33")]
    [InlineData("Servis 0532 aranıyor", "111 22", "33")]
    [InlineData("Servis 0532 ve", "111 22", "33")]
    [InlineData("Servis 0532 sürücüsü", "güzergâh Kadıköy 111", "açıklama: 22 ve ayrıca 33 dir")]
    [InlineData("Servis aranıyor 0", "Kadıköy 5", "Not: 3 2 1 1 1 2 2 3 3")]
    [InlineData("Servis aracı için 0532", "Kadıköy Üsküdar Beşiktaş hattı üzerinde çalışacak şoför aranıyor 111", "22 33")]
    [InlineData("Servis 05", "321112233", "")]                          // rakam öbeğinin ortasından bölme
    [InlineData("Servis 053", "21112233", "")]
    public void Known_cross_field_gaps_are_documented(string title, string note, string description)
    {
        Assert.False(PhoneTextGuard.ContainsPhone(title), title);
        Assert.False(PhoneTextGuard.ContainsPhone(note), note);
        Assert.False(PhoneTextGuard.ContainsPhone(description), description);
        Assert.False(PhoneTextGuard.ContainsPhoneAcross(title, note, description), $"{title} | {note} | {description}");
    }
}
