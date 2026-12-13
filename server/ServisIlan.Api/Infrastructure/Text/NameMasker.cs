using System.Globalization;

namespace ServisIlan.Api.Infrastructure.Text;

/// <summary>
/// Bireysel kullanıcının herkese açık adı: soyadı kısaltılır ("Elif Demir" -> "Elif D.").
/// İstemcideki <c>User.publicName</c> ile aynı kural; baş harf Türkçe kurala göre büyütülür.
/// </summary>
public static class NameMasker
{
    public static string Mask(string? fullName)
    {
        var parts = (fullName ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return string.Empty;
        }

        if (parts.Length == 1)
        {
            return parts[0];
        }

        var last = parts[^1];
        // İlk metin öğesi (emoji/ayrık işaretli harf bölünmesin).
        var initial = new StringInfo(last).SubstringByTextElements(0, 1);
        return $"{string.Join(' ', parts[..^1])} {TurkishText.UpperFirst(initial)}.";
    }
}
