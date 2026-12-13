namespace ServisIlan.Api.Infrastructure.Text;

/// <summary>
/// Telefon numarasını tek biçime (10 hane, 5XXXXXXXXX) indirger.
/// İstemcideki <c>normalizePhone</c> (lib/core/utils/validators.dart) ile aynı kurallar;
/// sunucu ek olarak harf içeren girdiyi ve "0090" önekini de ele alır.
/// </summary>
public static class PhoneNumber
{
    public const int Length = 10;

    /// <summary>"+90 500 000 00 01", "0500 000 00 01", "500-000-00-01" gibi girdiyi 10 haneye çevirir; geçersizse null.</summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length > 40)
        {
            return null;
        }

        Span<char> digits = stackalloc char[input.Length];
        var count = 0;
        foreach (var ch in input)
        {
            if (ch is >= '0' and <= '9')
            {
                digits[count++] = ch;
            }
            else if (!IsSeparator(ch))
            {
                // Harf ya da beklenmeyen karakter: numara değildir (Unicode rakamlar da buraya düşer).
                return null;
            }
        }

        var value = digits[..count];
        if (value.StartsWith("0090") && value.Length == 14)
        {
            value = value[4..];
        }
        else if (value.StartsWith("90") && value.Length == 12)
        {
            value = value[2..];
        }
        else if (value.StartsWith("0") && value.Length == 11)
        {
            value = value[1..];
        }

        return IsValid(value) ? new string(value) : null;
    }

    /// <summary>Zaten normalleştirilmiş numara mı: tam olarak ^5[0-9]{9}$ (ASCII rakam).</summary>
    public static bool IsValid(string? phone) => phone is not null && IsValid(phone.AsSpan());

    private static bool IsValid(ReadOnlySpan<char> phone)
    {
        if (phone.Length != Length || phone[0] != '5')
        {
            return false;
        }

        foreach (var ch in phone)
        {
            if (ch is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Kullanıcıya gösterim: 5000000001 -> "0500 000 00 01" (istemcideki formatPhone).</summary>
    public static string Format(string phone) => phone.Length != Length
        ? phone
        : $"0{phone[..3]} {phone[3..6]} {phone[6..8]} {phone[8..]}";

    private static bool IsSeparator(char ch) =>
        char.IsWhiteSpace(ch) || ch is '+' or '-' or '(' or ')' or '.' or '/';
}
