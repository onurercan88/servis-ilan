using System.Text;

namespace ServisIlan.Api.Infrastructure.Text;

/// <summary>
/// Türkçeye duyarlı küçük harf ve aksan katlama. İstemcideki <c>turkishLower</c> / <c>searchKey</c>
/// ile aynı sonucu verir. Kültür bilgisine (ICU) bağlı değildir: Docker'da invariant globalization
/// açık olsa bile aynı çıktıyı üretir.
/// </summary>
public static class TurkishText
{
    /// <summary>"İSTANBUL" -> "istanbul", "ISPARTA" -> "ısparta" (I -> ı, İ -> i).</summary>
    public static string Lower(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length);
        foreach (var ch in value.Normalize(NormalizationForm.FormC))
        {
            builder.Append(ch switch
            {
                'İ' => 'i',
                'I' => 'ı',
                _ => char.ToLowerInvariant(ch),
            });
        }

        return builder.ToString();
    }

    /// <summary>
    /// Arama anahtarı: küçük harf + ASCII katlama. "Şişli İSTANBUL" -> "sisli istanbul".
    /// Hem saklanan arama metni hem sorgu bu işlemden geçmelidir.
    /// </summary>
    public static string Fold(string? value)
    {
        var lower = Lower(value);
        var builder = new StringBuilder(lower.Length);
        foreach (var ch in lower)
        {
            builder.Append(ch switch
            {
                'ç' => 'c',
                'ğ' => 'g',
                'ı' => 'i',
                'ö' => 'o',
                'ş' => 's',
                'ü' => 'u',
                'â' => 'a',
                'î' => 'i',
                'û' => 'u',
                _ => ch,
            });
        }

        return builder.ToString();
    }

    /// <summary>Katlanmış arama metnini boşluklardan kelimelere böler (boşlar atılır).</summary>
    public static string[] Words(string? value) =>
        Fold(value).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private const string Alphabet = "abcçdefgğhıijklmnoöpqrsştuüvwxyz";

    /// <summary>Türk alfabesine göre sıralama karşılaştırması (istemcideki compareTurkish).</summary>
    public static int Compare(string? a, string? b)
    {
        var x = Lower(a);
        var y = Lower(b);
        for (var i = 0; i < x.Length && i < y.Length; i++)
        {
            var left = Alphabet.IndexOf(x[i]);
            var right = Alphabet.IndexOf(y[i]);
            var result = left >= 0 && right >= 0 ? left.CompareTo(right) : x[i].CompareTo(y[i]);
            if (result != 0)
            {
                return result;
            }
        }

        return x.Length.CompareTo(y.Length);
    }

    /// <summary>Türkçe büyük harf: i -> İ, ı -> I.</summary>
    public static string UpperFirst(string value)
    {
        if (value.Length == 0)
        {
            return value;
        }

        var first = value[0] switch
        {
            'i' => 'İ',
            'ı' => 'I',
            var ch => char.ToUpperInvariant(ch),
        };
        return first + value[1..];
    }
}
