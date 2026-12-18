namespace ServisIlan.Api.Infrastructure.Sms;

/// <summary>
/// Günlüğe telefon yazılacaksa YALNIZCA <see cref="Mask"/> ile: yalnızca son 4 hane görünür ("******4567").
/// Yönetici ekranında kısmi gösterim için <see cref="Display"/> ("5** *** ** 67").
/// </summary>
public static class PhoneMask
{
    /// <summary>
    /// Ekranda gösterilecek maske: 10 haneli numarada ilk hane ve son iki hane görünür, gruplar 3-3-2-2'dir ("5** *** ** 67").
    /// 10 rakam değilse hiçbir hane gösterilmez.
    /// </summary>
    public static string Display(string? phone)
    {
        if (phone is not { Length: 10 } || !phone.All(char.IsAsciiDigit))
        {
            return "*** *** ** **";
        }

        return $"{phone[0]}** *** ** {phone[8..]}";
    }

    public static string Mask(string? phone)
    {
        if (string.IsNullOrEmpty(phone))
        {
            return "****";
        }

        var visible = Math.Min(4, phone.Length);
        return new string('*', Math.Max(6, phone.Length - visible)) + phone[^visible..];
    }
}
