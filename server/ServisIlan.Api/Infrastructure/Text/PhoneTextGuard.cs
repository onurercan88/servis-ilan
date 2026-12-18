using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ServisIlan.Api.Infrastructure.Text;

/// <summary>
/// Herkese açık metinlerde (başlık, açıklama, güzergâh notu, ad alanları) telefon numarası gizlenmesini yakalar.
/// SUNUCU TEK YETKİLİDİR: istemcideki <c>validateNoPhone</c> (lib/core/utils/validators.dart) bu kuralların yalnızca eski, dar bir
/// alt kümesiyle hızlı bir ön denetim yapar (temel kalıplar aynıdır, aşağıdaki eklemeler istemcide YOKTUR ve aynalanmaz: iki
/// kopya ayrışır, istemci sunucudan sıkı olursa geçerli metni reddederdi). Sunucu 400 verince ileti istemcide olduğu gibi gösterilir.
/// Temel kalıpların üstüne şunlar eklenir:
///  1) görünmez karakterler (Hangul dolgu, sıfır genişlikli, yumuşak tire...) ayraç değil yok sayılır; Unicode rakamlar ve
///     rakam benzerleri (tam genişlik, Arapça-Hint, daire içinde, matematiksel) ASCII'ye çevrilir,
///  2) rakam sözcükleri (Türkçe/İngilizce, "otuz üç" gibi onlar dahil) rakama çevrilir,
///  3) rakamların arasındaki 1-3 harflik ayraçlar ("0532x111x22x33") ve rakam yerine kullanılan benzer harfler
///     ("O532", "l11", Kiril З) rakam gruplarına katlanır,
///  4) boşlukla ya da noktalamayla ayrılmış rakam grupları (tek tek rakamlar, "05 32 123 45 67", "05.32.123.45.67"; noktalama
///     ayraçlı olanlarda numara "0" ya da "90" ile başlamalıdır), ek bitişik rakam ("10532 111 22 33", "0532 111 22 331") ve
///     ters grup sırası ("33 22 111 0532") ayrıca denenir.
/// Bu bir silahlanma yarışıdır: hedef her gizlemeyi değil, yaygın ve ucuz yöntemleri yakalamaktır; asıl güvence insan
/// moderasyonudur. Yanlış pozitiften kaçınmak için saat ("07:30-17:45", "0530 0830"), ücret ("45.000-55.000"), tarih, kapasite
/// ("16+1", "5+1 8+1 14+1") ve ölçü ("14 koltuk, 2024 model, 120.000 km") geçer. Alanlara bölünmüş numara için
/// <see cref="ContainsPhoneAcross"/>: yalnızca alan sınırında YAN YANA duran rakamları birleştirir, araya sözcük girenleri
/// bilerek yakalamaz (bilinen kaçaklar <c>PhoneTextGuardEvasionTests</c> içinde sabittir).
/// </summary>
public static class PhoneTextGuard
{
    // Numara içinde ayraç sayılanlar: harf ve rakam dışındaki her karakter (istemciyle aynı).
    private const string Gap = @"[^\p{L}\p{N}]";

    // Her kalıpta ilk üç hane ya bitişiktir ya da tüm haneler tek tek ayrılmıştır;
    // "45.000-55.000" gibi aralıklar ve saatler bu yüzden eşleşmez. (\d yerine [0-9]: Unicode rakam
    // .NET'te \d ile de eşleşir, metni önceden ASCII'ye çevirdiğimiz için fark etmez ama açık olsun.)
    private static readonly string[] Shapes =
    [
        // +90 ile başlayan cep numarası, nasıl gruplanırsa gruplansın.
        $@"(?<![0-9])(?:\+?90|0090){Gap}*5[0-9]{{2}}(?:{Gap}*[0-9]){{7}}(?![0-9])",
        // 0 ile başlayan cep numarası. Sonda TEK ek rakam serbesttir ("0532 111 22 331", "053211122339"); ama o rakamdan sonra
        // başka rakam gelmemelidir: "0530 0830 1630 1830" gibi sıkışık saat dizileri numara sayılmasın. Başta ise numara bir
        // rakam öbeğinin başı olmalıdır ("10.500.000" gibi büyük sayılar eşleşmesin).
        $@"(?<![0-9])0{Gap}*5[0-9]{{2}}(?:{Gap}*[0-9]){{7}}(?:[0-9](?!{Gap}*[0-9]))?(?![0-9])",
        // Başa yapışık tek ek rakam: "10532 111 22 33" (kalan yedi hane alışılmış 3-2-2 ya da bitişik yazımda olmalı:
        // "10500 - 12500 - 15000" gibi ücret dizileri eşleşmesin).
        $@"(?<![0-9])[0-9]05[0-9]{{2}}{Gap}+(?:[0-9]{{3}}{Gap}+[0-9]{{2}}{Gap}+[0-9]{{2}}|[0-9]{{7}})(?![0-9])",
        // Alışılmış 3-3-2-2 yazımı, sabit hatlar dahil.
        $@"(?<![0-9])(?:(?:\+?90|0090|0){Gap}*)?[2-58][0-9]{{2}}{Gap}*[0-9]{{3}}{Gap}*[0-9]{{2}}{Gap}*[0-9]{{2}}(?![0-9])",
        // Haneleri tek tek ayrılmış cep numarası ("0 5 3 2 ...", "05 3 2 1 ...").
        $@"(?<![0-9])(?:0{Gap}*)?5(?:{Gap}+[0-9]){{9}}(?![0-9])",
    ];

    private static readonly Regex PhoneInText = new(
        string.Join('|', Shapes),
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250));

    // Aynı kalıplar, yalnızca TÜM metin numara olduğunda (ters grup sırası pencereleri için).
    private static readonly Regex WholePhone = new(
        $@"\A(?:{string.Join('|', Shapes)})\z",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250));

    // Boşluk ya da parantezle ayrılmış rakam grupları ("05 32 123 45 67") ve noktalama ayraçlı olanlar ("05.32.123.45.67",
    // "05-32-123-45-67", "05/32/...", "05,32,...", "05_32_...", "05+32+..."). Noktalama ayraçlı aralıklar saat, tarih, ücret
    // aralığı ve kapasite listesiyle ("5+1 8+1 14+1 16+1") aynı görünür; bu yüzden bu aralıklarda yalnızca "0" ya da "90"
    // ile başlayan pencere numara sayılır (bkz. HasMobileWindow). İki nokta (":") bilerek yok: saat ("17:45").
    // Öndeki "+90" aralığın başındaki "90" olarak okunur ("+" rakamlardan önce durur, aralığa girmez).
    private static readonly Regex SpacedDigitSpan = new(
        @"[0-9]+(?:[\s().\-/,_+]+[0-9]+)*",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250));

    // Aralıkta boşluk/parantez dışında bir ayraç var mı? (var ise numara "0" ya da "90" ile başlamalıdır)
    private static readonly Regex PunctuationSeparator = new(
        @"[.\-/,_+]",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250));

    // Boşluk, tire, eğik çizgi, virgül ve alt çizgiyle bölünmüş rakam grupları (ters sıra denemesi için). Nokta ve iki nokta bilerek
    // yok: saat ("17:45") ve binlik ayırıcı ("133.336") ters çevrilince rastlantıyla numara biçimi vermesin.
    private static readonly Regex AnyDigitSpan = new(
        @"[0-9]+(?:[\s\-/,_]+[0-9]+)+",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250));

    private static readonly Regex DigitRun = new(@"[0-9]+", RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(250));

    // Alanlar arası okuma için: rakam grubu ya da harf öbeği (başka karakterler yok sayılır).
    private static readonly Regex DigitOrLetterRun = new(@"[0-9]+|\p{L}+", RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(250));

    // Cep numarasının çıplak rakamları: [90] [0] 5XXXXXXXXX.
    private static readonly Regex MobileDigits = new(
        @"^(?:0{0,2}90)?0?5[0-9]{9}$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250));

    private const string UnitWords = "sifir|bir|iki|uc|dort|bes|alti|yedi|sekiz|dokuz|zero|one|two|three|four|five|six|seven|eight|nine";
    private const string TensWords = "otuz|yirmi|kirk|elli|altmis|yetmis|seksen|doksan|twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety";

    // Katlanmış (ASCII) rakam sözcükleri; en az 7 tanesi art arda ise numara sayılır.
    private static readonly Regex DigitWords = new(
        $@"(?<![a-z])(?:{UnitWords})(?:[^a-z0-9]+(?:{UnitWords})){{6,}}(?![a-z])",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250));

    // Onlar (+ isteğe bağlı birler): "otuz uc" -> 33, "otuz" -> 30.
    private static readonly Regex TensWord = new(
        $@"(?<![a-z])({TensWords})(?:[\s\-]*({UnitWords}))?(?![a-z])",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250));

    // Bitişik ya da tek tek rakam sözcükleri: "sifirbesuc" -> 053, "bes" -> 5.
    private static readonly Regex UnitWordRun = new(
        $@"(?<![a-z])(?:{UnitWords})+(?![a-z])",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250));

    private static readonly Regex UnitWord = new(UnitWords, RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(250));

    // Rakamların arasına sıkışmış 1-3 harflik ayraç ("0532x111", "0532 abc 123").
    private static readonly Regex LettersBetweenDigits = new(
        @"(?<=[0-9])\s*\p{L}{1,3}\s*(?=[0-9])",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250));

    private static readonly Regex WordToken = new(@"[\p{L}\p{N}]+", RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(250));

    /// <summary>Metin telefon numarası içeriyor mu?</summary>
    public static bool ContainsPhone(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        try
        {
            var ascii = ToAsciiDigits(StripInvisible(text));
            if (DigitWords.IsMatch(TurkishText.Fold(ascii)))
            {
                return true;
            }

            // Önce metnin kendisi (eski davranışın üst kümesi), sonra sözcük/ayraç katlanmış hali; ardından aynısı benzer harfler
            // rakama çevrilmiş halde. Katlanmış görünüm tek başına yetmez: "bir532 ..." gibi bir metin katlanınca bağlamı değişir.
            return Detect(ascii) || Detect(Fold(ascii)) || LookalikeViews(ascii);
        }
        catch (RegexMatchTimeoutException)
        {
            // Beklenmez; ama kasıtlı olarak kötü kurgulanmış metni kabul etme.
            return true;
        }
    }

    /// <summary>
    /// Alanlara bölünmüş numarayı da yakalar ("0532 111" başlıkta, "22 33" güzergâh notunda). Alanların her sıralı birleşimi
    /// (başlık+not, başlık+açıklama, hepsi...) için iki şey denenir: satır sonuyla birleştirilmiş metin
    /// (<see cref="ContainsPhone"/>) ve alan sınırında YAN YANA duran rakam grupları (bkz. <see cref="DigitGroupsSpanFields"/>).
    /// İkincisi yalnızca bir alanın SONUNDA biten rakam öbeği ile sonraki alanın BAŞINDA başlayan rakam öbeğinin birleşimine
    /// bakar; aradaki ya da alanların ortasındaki sözcükler zinciri keser. Bilinçli bir uzlaşmadır: sözcük atlayan birleştirme
    /// ("5 gün" + "07:30, 17:45. 2 araç") meşru ilanların onda birinden fazlasını reddediyordu; araya sözcük konarak bölünen
    /// numara bu kuralla yakalanmaz (bkz. <c>PhoneTextGuardEvasionTests.Known_cross_field_gaps_are_documented</c>), asıl güvence insan
    /// moderasyonudur.
    /// </summary>
    public static bool ContainsPhoneAcross(params string?[] fields)
    {
        var present = fields.Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f!).ToArray();
        if (present.Length == 0)
        {
            return false;
        }

        // En çok birkaç alan beklenir (başlık, not, açıklama); üstü 2^n büyümesin.
        if (present.Length > 6)
        {
            present = present[..6];
        }

        try
        {
            // Rakam/harf öbekleri alan başına bir kez çıkarılır; alt kümeler yalnızca hangi alanların yan yana okunacağını seçer.
            var tokens = present.Select(Tokenize).ToArray();
            for (var mask = 1; mask < 1 << present.Length; mask++)
            {
                var parts = present.Where((_, index) => (mask & (1 << index)) != 0).ToArray();
                if (ContainsPhone(string.Join('\n', parts)) || (parts.Length > 1 && DigitGroupsSpanFields(tokens, mask)))
                {
                    return true;
                }
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }

        return false;
    }

    /// <summary>Alanı rakam gruplarına ve harf öbeklerine böler (noktalama ve boşluk yok sayılır; rakam sözcükleri rakama çevrilmiştir).</summary>
    private static List<(string Text, bool IsDigits)> Tokenize(string field) =>
        DigitOrLetterRun.Matches(Fold(Plain(field))).Select(m => (m.Value, m.Value[0] is >= '0' and <= '9')).ToList();

    /// <summary>
    /// Seçilen alanlar sırayla okunurken, aralarında sözcük olmayan rakam grupları (bir alanın sonundakiler + sonraki alanın
    /// başındakiler; yalnızca rakamdan oluşan alanlar zinciri sürdürür) en az iki alana yayılan bir cep numarası ediyor mu?
    /// Tek alan içindeki rakamlar zaten kendi bağlamında denetlenir; bir sözcük zinciri keser.
    /// </summary>
    private static bool DigitGroupsSpanFields(List<(string Text, bool IsDigits)>[] fields, int mask)
    {
        var run = new List<(int Field, string Digits)>();
        for (var field = 0; field < fields.Length; field++)
        {
            if ((mask & (1 << field)) == 0)
            {
                continue;
            }

            foreach (var (text, isDigits) in fields[field])
            {
                if (isDigits)
                {
                    run.Add((field, text));
                    continue;
                }

                if (RunIsMobileAcrossFields(run))
                {
                    return true;
                }

                run.Clear();
            }
        }

        return RunIsMobileAcrossFields(run);
    }

    /// <summary>Kesintisiz rakam grubu dizisinde, en az iki alana yayılan ve numara biçiminde bir pencere var mı?</summary>
    private static bool RunIsMobileAcrossFields(List<(int Field, string Digits)> groups)
    {
        if (groups.Count < 2 || groups[0].Field == groups[^1].Field)
        {
            return false;
        }

        for (var start = 0; start < groups.Count; start++)
        {
            if (!PlausibleNumberStart(groups[start].Digits))
            {
                continue;
            }

            var window = new StringBuilder();
            for (var end = start; end < groups.Count; end++)
            {
                var group = groups[end].Digits;
                if (group.Length > 4 || (group.Length >= 3 && group.All(ch => ch == '0')))
                {
                    break;
                }

                window.Append(group);
                if (window.Length > 15)
                {
                    break;
                }

                if (groups[end].Field != groups[start].Field && window.Length >= 10 && MobileDigits.IsMatch(window.ToString()))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Alan sınırını geçen numara bir rakam öbeğinin başında başlar: en az üç haneli ("0532", "532", "905...") ya da "90" ile
    /// başlayan öbek. "5", "05" ya da "30" gibi kısa sayılardan ("5 gün", "05:30") başlayan pencere rastlantıdır; "05" | "32 111 22 33"
    /// gibi kısa ilk parçalı bölmeler zaten birleştirilmiş metin denetimiyle (<see cref="ContainsPhone"/>) yakalanır.
    /// </summary>
    private static bool PlausibleNumberStart(string digits) =>
        digits.Length >= 3 || digits.StartsWith("90", StringComparison.Ordinal);

    /// <summary>
    /// "Boşluk gibi davranan" ama harf ya da rakam sayılan görünmez karakterler (Hangul dolgu, braille boşluğu): kimse bunları
    /// ad ya da ilan metninde kullanmaz, görünür bir şey yazmadan alanı doldurur. Doğrulayıcılar bunları reddeder.
    /// (Değişim seçicileri ve emoji birleştiricileri bilerek dışarıda: emoji dizilerinin parçasıdırlar.)
    /// </summary>
    internal static bool IsInvisibleFiller(int codePoint) =>
        codePoint is 0x115F or 0x1160 or 0x3164 or 0xFFA0 or 0x2800;

    // Unicode "Default_Ignorable_Code_Point" özelliği (yaklaşık): ekranda görünmez, metinde ayraç değil "hiç yok" sayılır.
    internal static bool IsIgnorable(int codePoint) =>
        codePoint is 0x00AD or 0x034F or 0x061C or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or 0x3164 or 0xFEFF or 0xFFA0
        || codePoint is >= 0x180B and <= 0x180F
        || codePoint is >= 0x200B and <= 0x200F
        || codePoint is >= 0x202A and <= 0x202E
        || codePoint is >= 0x2060 and <= 0x206F
        || codePoint is >= 0xFE00 and <= 0xFE0F
        || codePoint is >= 0xFFF0 and <= 0xFFF8
        || codePoint is >= 0x1BCA0 and <= 0x1BCA3
        || codePoint is >= 0x1D173 and <= 0x1D17A
        || codePoint is >= 0xE0000 and <= 0xE0FFF;

    /// <summary>Görünmez karakterleri atar (ayraca çevirmez): "05​32" sıfır genişlikle bölünmüş numara bitişik sayılır.</summary>
    internal static string StripInvisible(string text)
    {
        var builder = (StringBuilder?)null;
        var index = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (IsIgnorable(rune.Value))
            {
                builder ??= new StringBuilder(text, 0, index, text.Length);
            }
            else
            {
                builder?.Append(rune.ToString());
            }

            index += rune.Utf16SequenceLength;
        }

        return builder?.ToString() ?? text;
    }

    /// <summary>Denetim için sadeleştirilmiş metin: görünmezler atılmış, rakam benzerleri ASCII rakam, uyumluluk biçimi (NFKC).</summary>
    internal static string Plain(string text) => ToAsciiDigits(StripInvisible(text));

    /// <summary>
    /// Rakam yerine geçen karakterleri ASCII rakama çevirir (yalnızca denetim için; saklanan metin değişmez). NFKC daire içindeki,
    /// tam genişlik ve matematiksel rakamları katlar; ayrışımı olmayan rakam simgeleri (ör. ❶, ⓿) ve başka alfabelerin rakamları
    /// Rune değeriyle çevrilir. Rune bazında gezilir: ek düzlem rakamları iki char'dır.
    /// </summary>
    internal static string ToAsciiDigits(string text)
    {
        if (System.Text.Ascii.IsValid(text))
        {
            return text;
        }

        var builder = new StringBuilder(text.Length);
        foreach (var rune in Compatibility(text).EnumerateRunes())
        {
            if (!rune.IsAscii &&
                Rune.GetUnicodeCategory(rune) is UnicodeCategory.DecimalDigitNumber or UnicodeCategory.OtherNumber &&
                Rune.GetNumericValue(rune) is var value and >= 0 and <= 9 && value == Math.Floor(value))
            {
                builder.Append((char)('0' + (int)value));
            }
            else
            {
                builder.Append(rune.ToString());
            }
        }

        return builder.ToString();
    }

    /// <summary>NFKC. Eşsiz vekil ve "karakter olmayan" kod noktaları Normalize'ı düşürdüğü için önce U+FFFD yapılır.</summary>
    private static string Compatibility(string text)
    {
        var valid = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            var noncharacter = (rune.Value & 0xFFFE) == 0xFFFE || rune.Value is >= 0xFDD0 and <= 0xFDEF;
            valid.Append(noncharacter ? "\uFFFD" : rune.ToString());
        }

        return valid.ToString().Normalize(NormalizationForm.FormKC);
    }

    // ---- Görünümler --------------------------------------------------------------------------------------------------------

    /// <summary>Küçük harf ve ASCII katlama, rakam sözcükleri -> rakam, rakam arası kısa harfler -> boşluk.</summary>
    private static string Fold(string ascii) =>
        CollapseSeparatorLetters(WordsToDigits(TurkishText.Fold(ascii)));

    /// <summary>
    /// Rakamlar arasındaki kısa harf ayraçlarını boşluğa çevirir; ama yalnızca yan yana en az iki tane varsa ("0532x111x22x33"):
    /// tek bir birim ya da bağlaç ("250.000 TL 08.30", "5 ve 6 kişi") sayıları numara gibi birleştirmesin.
    /// </summary>
    private static string CollapseSeparatorLetters(string text)
    {
        var matches = LettersBetweenDigits.Matches(text);
        if (matches.Count < 2)
        {
            return text;
        }

        var builder = new StringBuilder(text.Length);
        var last = 0;
        for (var i = 0; i < matches.Count; i++)
        {
            var match = matches[i];
            var nearPrevious = i > 0 && match.Index - (matches[i - 1].Index + matches[i - 1].Length) <= SeparatorChain;
            var nearNext = i + 1 < matches.Count && matches[i + 1].Index - (match.Index + match.Length) <= SeparatorChain;
            if (nearPrevious || nearNext)
            {
                builder.Append(text, last, match.Index - last).Append(' ');
                last = match.Index + match.Length;
            }
        }

        return builder.Append(text, last, text.Length - last).ToString();
    }

    // İki harf ayracı arasında en çok bu kadar karakter olabilir (bir sonraki rakam öbeği ve boşluklar).
    private const int SeparatorChain = 8;

    private static bool LookalikeViews(string ascii)
    {
        var looked = FoldLookalikes(ascii);
        return looked != ascii && (Detect(looked) || Detect(Fold(looked)));
    }

    private static string WordsToDigits(string folded)
    {
        var withTens = TensWord.Replace(
            folded,
            match => TenDigit(match.Groups[1].Value) + (match.Groups[2].Success ? UnitDigit(match.Groups[2].Value) : "0"));
        return UnitWordRun.Replace(
            withTens,
            match => string.Concat(UnitWord.Matches(match.Value).Select(unit => UnitDigit(unit.Value))));
    }

    private static string UnitDigit(string word) => word switch
    {
        "sifir" or "zero" => "0",
        "bir" or "one" => "1",
        "iki" or "two" => "2",
        "uc" or "three" => "3",
        "dort" or "four" => "4",
        "bes" or "five" => "5",
        "alti" or "six" => "6",
        "yedi" or "seven" => "7",
        "sekiz" or "eight" => "8",
        _ => "9",
    };

    private static string TenDigit(string word) => word switch
    {
        "otuz" or "thirty" => "3",
        "yirmi" or "twenty" => "2",
        "kirk" or "forty" => "4",
        "elli" or "fifty" => "5",
        "altmis" or "sixty" => "6",
        "yetmis" or "seventy" => "7",
        "seksen" or "eighty" => "8",
        _ => "9",
    };

    /// <summary>
    /// Rakam yerine yazılan benzer harfler ("O532", "l11", "S32", Kiril З). Yalnızca içinde rakam olan sözcüklerde ve 1-2
    /// harflik tamamen benzerlerden oluşan sözcüklerde ("l", "Oz") çevrilir: "Sosyal" ya da "Sprinter" gibi sözcükler değişmez.
    /// </summary>
    private static string FoldLookalikes(string text) =>
        WordToken.Replace(text, match =>
        {
            var token = match.Value;
            var hasDigit = token.Any(ch => ch is >= '0' and <= '9');
            if (!hasDigit && (token.Length > 2 || token.Any(ch => LookalikeDigit(ch) is null)))
            {
                return token;
            }

            return string.Create(token.Length, token, static (span, source) =>
            {
                for (var i = 0; i < source.Length; i++)
                {
                    span[i] = LookalikeDigit(source[i]) ?? source[i];
                }
            });
        });

    private static char? LookalikeDigit(char ch) => ch switch
    {
        'O' or 'o' or '\u041E' or '\u043E' or '\u039F' or '\u03BF' => '0',
        'l' or 'I' or '\u0406' or '\u0399' => '1',
        'Z' or 'z' => '2',
        '\u0417' or '\u0437' => '3', // Kiril Ze
        '\u0427' or '\u0447' => '4', // Kiril Che
        'S' or 's' or '\u0405' => '5',
        '\u0431' => '6',              // Kiril be
        'B' or '\u0412' => '8',       // Latin B, Kiril Ve
        'g' or 'q' => '9',
        _ => null,
    };

    // ---- Kalıplar ----------------------------------------------------------------------------------------------------------

    private static bool Detect(string text) =>
        PhoneInText.IsMatch(text) || SpacedGroups(text) || ReversedGroups(text);

    /// <summary>
    /// Boşlukla (ya da noktalamayla) ayrılmış rakam grupları art arda bir cep numarası ediyor mu? (grup boyutundan bağımsız)
    /// Noktalama ayraçlı aralıklarda yalnızca "0" ya da "90" ile başlayan pencere sayılır.
    /// </summary>
    private static bool SpacedGroups(string text)
    {
        foreach (Match span in SpacedDigitSpan.Matches(text))
        {
            if (span.Length >= 10 &&
                HasMobileWindow(DigitGroups(span.Value), minGroups: 3, maxGroupLength: 4, zeroOnly: PunctuationSeparator.IsMatch(span.Value)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// "33 22 111 0532": art arda rakam gruplarının sırası tersine çevrilince numara oluyor mu? Yalnızca pencerenin TAMAMI numara
    /// ederse sayılır (dizinin bir yerinde rastlantıyla numara biçimi çıkması yetmez: "134.366.699 / 12.275.955" gibi uzun
    /// sayı dizileri yanlış pozitif vermesin).
    /// </summary>
    private static bool ReversedGroups(string text)
    {
        foreach (Match span in AnyDigitSpan.Matches(text))
        {
            var groups = DigitGroups(span.Value);
            if (groups.Count < 3)
            {
                continue;
            }

            // Çok uzun diziler baştan kırpılır: maliyet sınırlı kalsın.
            if (groups.Count > 128)
            {
                groups = groups.GetRange(0, 128);
            }

            // Yalnızca alışılmış grup uzunlukları (ters sırada): 0532 111 22 33, 532 111 22 33, 90 532 111 22 33, 0 532 111 22 33.
            for (var start = 0; start + 4 <= groups.Count; start++)
            {
                foreach (var size in (ReadOnlySpan<int>)[4, 5])
                {
                    if (start + size > groups.Count)
                    {
                        break;
                    }

                    var window = groups.GetRange(start, size);
                    window.Reverse();
                    if (ReversedLengths.Contains(string.Concat(window.Select(g => (char)('0' + Math.Min(g.Length, 9))))) &&
                        WholePhone.IsMatch(string.Join(' ', window)))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static readonly HashSet<string> ReversedLengths = ["4322", "3322", "23322", "13322"];

    private static List<string> DigitGroups(string span) =>
        DigitRun.Matches(span).Select(m => m.Value).ToList();

    /// <summary>
    /// Komşu grupların birleşimi tam bir cep numarası mı? Pencere gruplara hizalıdır ve en az <paramref name="minGroups"/> gruptan
    /// oluşur (iki grup zaten alışılmış kalıplarla yakalanır). Binlik ayırıcıdan kalan "000" grubu ya da
    /// <paramref name="maxGroupLength"/>'ten uzun grup içeren pencereler sayılmaz ("50 000 55 000" ücret aralığı numara değildir,
    /// "864162 83 864739" gibi uzun sayılar da). <paramref name="zeroOnly"/> doluysa pencere "0" ya da "90" ile başlayan bir
    /// grupla başlamalıdır: noktalama ayraçlı diziler ("5+1 8+1 14+1", "05.30-07.30") rastlantıyla numara biçimi vermesin.
    /// </summary>
    private static bool HasMobileWindow(List<string> groups, int minGroups, int maxGroupLength, bool zeroOnly = false)
    {
        for (var start = 0; start < groups.Count; start++)
        {
            if (zeroOnly && groups[start][0] != '0' && !groups[start].StartsWith("90", StringComparison.Ordinal))
            {
                continue;
            }

            var window = new StringBuilder();
            for (var end = start; end < groups.Count; end++)
            {
                var group = groups[end];
                if (group.Length > maxGroupLength || (group.Length >= 3 && group.All(ch => ch == '0')))
                {
                    break;
                }

                window.Append(group);
                if (window.Length > 15)
                {
                    break;
                }

                if (end - start + 1 >= minGroups && window.Length >= 10 && MobileDigits.IsMatch(window.ToString()))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
