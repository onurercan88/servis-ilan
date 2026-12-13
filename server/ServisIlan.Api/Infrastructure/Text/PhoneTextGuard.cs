using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ServisIlan.Api.Infrastructure.Text;

/// <summary>
/// Herkese açık metinlerde (başlık, açıklama, güzergâh notu, ad alanları) telefon numarası
/// gizlenmesini yakalar. İstemcideki <c>validateNoPhone</c> (lib/core/utils/validators.dart)
/// ile aynı kalıpları kullanır; üstüne iki sıkılaştırma ekler:
///  1) Unicode rakamlar ve rakam benzerleri (tam genişlik, Arapça-Hint, daire içinde, matematiksel) ASCII'ye çevrilir,
///  2) "sıfır beş yüz ..." gibi en az 7 ardışık rakam sözcüğü numara sayılır.
/// Yanlış pozitiften kaçınmak için saat ("07:30"), ücret ("45.000-55.000") ve tarih geçer.
/// </summary>
public static class PhoneTextGuard
{
    // Numara içinde ayraç sayılanlar: harf ve rakam dışındaki her karakter (istemciyle aynı).
    private const string Gap = @"[^\p{L}\p{N}]";

    // Her kalıpta ilk üç hane ya bitişiktir ya da tüm haneler tek tek ayrılmıştır;
    // "45.000-55.000" gibi aralıklar ve saatler bu yüzden eşleşmez. (\d yerine [0-9]: Unicode rakam
    // .NET'te \d ile de eşleşir, metni önceden ASCII'ye çevirdiğimiz için fark etmez ama açık olsun.)
    private static readonly string Pattern = string.Join(
        '|',
        new[]
        {
            // +90 ya da 0 ile başlayan cep numarası, nasıl gruplanırsa gruplansın.
            $@"(?:\+?90|0090|0){Gap}*5[0-9]{{2}}(?:{Gap}*[0-9]){{7}}",
            // Alışılmış 3-3-2-2 yazımı, sabit hatlar dahil.
            $@"(?:(?:\+?90|0090|0){Gap}*)?[2-58][0-9]{{2}}{Gap}*[0-9]{{3}}{Gap}*[0-9]{{2}}{Gap}*[0-9]{{2}}",
            // Haneleri tek tek ayrılmış cep numarası.
            $@"(?:0{Gap}+)?5(?:{Gap}+[0-9]){{9}}",
        }.Select(p => $"(?<![0-9])(?:{p})(?![0-9])"));

    private static readonly Regex PhoneInText = new(
        Pattern,
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250));

    // Katlanmış (ASCII) rakam sözcükleri; en az 7 tanesi art arda ise numara sayılır.
    private static readonly Regex DigitWords = new(
        @"(?<![a-z])(?:sifir|bir|iki|uc|dort|bes|alti|yedi|sekiz|dokuz)(?:[^a-z0-9]+(?:sifir|bir|iki|uc|dort|bes|alti|yedi|sekiz|dokuz)){6,}(?![a-z])",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250));

    /// <summary>Metin telefon numarası içeriyor mu?</summary>
    public static bool ContainsPhone(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        try
        {
            var ascii = ToAsciiDigits(text);
            return PhoneInText.IsMatch(ascii) || DigitWords.IsMatch(TurkishText.Fold(ascii));
        }
        catch (RegexMatchTimeoutException)
        {
            // Beklenmez; ama kasıtlı olarak kötü kurgulanmış metni kabul etme.
            return true;
        }
    }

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
}
