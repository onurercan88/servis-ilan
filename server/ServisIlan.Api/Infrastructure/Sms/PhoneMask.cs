namespace ServisIlan.Api.Infrastructure.Sms;

/// <summary>Günlüğe telefon yazılacaksa YALNIZCA bu maskeyle: yalnızca son 4 hane görünür ("******4567").</summary>
public static class PhoneMask
{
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
