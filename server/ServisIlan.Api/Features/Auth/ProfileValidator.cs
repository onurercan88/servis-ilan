using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Features.Auth;

internal sealed record VehicleData(VehicleType Type, int Capacity, int ModelYear);

internal sealed record DriverData(VehicleData? Vehicle, LicenseClass[] LicenseClasses, bool HasSrc, bool HasPsychotechnic, Experience Experience);

internal sealed record HostessData(string Province, string[] Districts, Experience Experience, TimeOnly Start, TimeOnly End);

/// <summary>Doğrulanmış ve temizlenmiş profil. Görsel adresi henüz çözülmemiş HAM metindir (ProfileImages doğrular).</summary>
internal sealed record ProfileData(
    string FullName,
    string Province,
    string District,
    string? CompanyName,
    DriverData? Driver,
    HostessData? Hostess);

/// <summary>
/// Üyelik ve profil güncelleme alanlarının sunucu doğrulaması. İstemci kuralları (lib/core/utils/validators.dart:
/// herkese açık alanlarda telefon yok, kapasite 1-100, model yılı 1980..bu yıl+1) ve ek sunucu
/// kuralları: il/ilçe listeden olmalı (TurkeyLocations), metinler temizlenir (fazla boşluk, kontrol karakteri),
/// uzunluk sınırları, listeler tekrarsız. İlk hata 400 validation_error olarak fırlatılır (Türkçe, alan adı içerir).
/// </summary>
internal static partial class ProfileValidator
{
    public const int MaxNameLength = 80;
    public const int MaxCompanyNameLength = 100;

    public static ProfileData Validate(
        UserRole role,
        string? fullName,
        string? province,
        string? district,
        string? companyName,
        DriverInput? driver,
        HostessInput? hostess,
        DateTimeOffset now,
        bool requireRoleSection)
    {
        // "En az iki sözcük" kuralı yalnızca istemci formundadır (validators.dart): sözleşme testi yönetici hesabını tek sözcükle
        // ("Yönetici") açar ve sunucunun kabul etmesini bekler. Sunucu yapıyı denetler: harf, uzunluk, kontrol karakteri, telefon yok.
        var name = CleanName(fullName, "Ad soyad", MaxNameLength);

        var provinceName = province?.Trim();
        if (!TurkeyLocations.IsProvince(provinceName))
        {
            throw ApiException.Validation("Geçerli bir il seçin.");
        }

        var districtName = district?.Trim();
        if (!TurkeyLocations.IsDistrictOf(provinceName, districtName))
        {
            throw ApiException.Validation("Geçerli bir ilçe seçin.");
        }

        string? company = null;
        if (role == UserRole.Company)
        {
            company = CleanName(companyName, "Firma adı", MaxCompanyNameLength);
            // Numara ad ile firma adı arasına bölünmüş olabilir (ikisi de ilanlarda yan yana görünür).
            if (PhoneTextGuard.ContainsPhoneAcross(name, company))
            {
                throw ApiException.Validation("Telefon numarası yazmayın.");
            }
        }

        DriverData? driverData = null;
        if (role == UserRole.Driver && (driver is not null || requireRoleSection))
        {
            driverData = ValidateDriver(driver, now);
        }

        HostessData? hostessData = null;
        if (role == UserRole.Hostess && (hostess is not null || requireRoleSection))
        {
            hostessData = ValidateHostess(hostess, provinceName!);
        }

        return new ProfileData(name, provinceName!, districtName!, company, driverData, hostessData);
    }

    private static DriverData ValidateDriver(DriverInput? input, DateTimeOffset now)
    {
        if (input is null)
        {
            throw ApiException.Validation("Şoför bilgileri zorunlu.");
        }

        var licenses = (input.LicenseClasses ?? []).Distinct().Order().ToArray();
        if (licenses.Length == 0)
        {
            throw ApiException.Validation("En az bir ehliyet sınıfı seçin.");
        }

        if (input.Experience is not { } experience)
        {
            throw ApiException.Validation("Deneyim seçin.");
        }

        VehicleData? vehicle = null;
        if (input.Vehicle is { } v)
        {
            if (v.Type is not { } type)
            {
                throw ApiException.Validation("Araç tipini seçin.");
            }

            if (v.Capacity is not (>= 1 and <= 100))
            {
                throw ApiException.Validation("Araç kapasitesi 1 ile 100 arasında bir sayı olmalı.");
            }

            var maxYear = now.Year + 1;
            if (v.ModelYear is not { } year || year < 1980 || year > maxYear)
            {
                throw ApiException.Validation($"Araç model yılı 1980 ile {maxYear} arasında olmalı.");
            }

            vehicle = new VehicleData(type, v.Capacity.Value, year);
        }

        return new DriverData(vehicle, licenses, input.HasSrc ?? false, input.HasPsychotechnic ?? false, experience);
    }

    private static HostessData ValidateHostess(HostessInput? input, string userProvince)
    {
        if (input is null)
        {
            throw ApiException.Validation("Hostes bilgileri zorunlu.");
        }

        // İstemci tercih ilini kullanıcının iliyle aynı gönderir; yoksa kullanıcının ili esas alınır.
        var province = input.PreferredArea?.Province?.Trim() is { Length: > 0 } given ? given : userProvince;
        if (!TurkeyLocations.IsProvince(province))
        {
            throw ApiException.Validation("Çalışmak istediğiniz il geçersiz.");
        }

        var districts = new List<string>();
        foreach (var district in input.PreferredArea?.Districts ?? [])
        {
            var trimmed = district?.Trim();
            if (!TurkeyLocations.IsDistrictOf(province, trimmed))
            {
                throw ApiException.Validation("Çalışmak istediğiniz ilçelerden biri geçersiz.");
            }

            if (!districts.Contains(trimmed!))
            {
                districts.Add(trimmed!);
            }
        }

        if (input.Experience is not { } experience)
        {
            throw ApiException.Validation("Deneyim seçin.");
        }

        if (input.StartTime is not { } start || input.EndTime is not { } end)
        {
            throw ApiException.Validation("Çalışma saatlerini girin.");
        }

        return new HostessData(province, districts.ToArray(), experience, start, end);
    }

    /// <summary>
    /// Kişi/firma adı: fazla boşluk tek boşluğa iner, kontrol ve biçim karakterleri (sıfır genişlikli, yön değiştiren) ve
    /// görünmez dolgu harfleri (Hangul dolgu) reddedilir, harf içermeli, telefon numarası ve başka iletişim kanalı (e-posta,
    /// @kullanıcı adı, bağlantı) içeremez (ilanlarda herkese görünür, onaysız yayılır). Uzunluk NFC normalleştirmeden SONRA
    /// ölçülür: bazı karakterler normalleşince 2-3 karaktere açılır ve sütunu (120) aşardı.
    /// </summary>
    internal static string CleanName(string? value, string label, int maxLength)
    {
        var text = value is null ? "" : Whitespace().Replace(value.Trim(), " ");
        if (text.Length == 0)
        {
            throw ApiException.Validation($"{label} zorunlu.");
        }

        var hasLetter = false;
        foreach (var ch in text)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (category is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.OtherNotAssigned or UnicodeCategory.PrivateUse
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator || PhoneTextGuard.IsInvisibleFiller(ch))
            {
                throw ApiException.Validation($"{label} geçersiz karakter içeriyor.");
            }

            hasLetter |= char.IsLetter(ch);
        }

        if (!hasLetter)
        {
            throw ApiException.Validation($"{label} harf içermeli.");
        }

        // Vekil (surrogate) karakterler yukarıda reddedildi; kalan metin geçerli Unicode'dur, Normalize atmaz.
        text = text.Normalize(NormalizationForm.FormC);
        if (text.Length > maxLength)
        {
            throw ApiException.Validation($"{label} en fazla {maxLength} karakter olabilir.");
        }

        if (PhoneTextGuard.ContainsPhone(text))
        {
            throw ApiException.Validation("Telefon numarası yazmayın.");
        }

        if (ContactChannelGuard.ContainsChannel(text))
        {
            throw ApiException.Validation($"{label} e-posta, kullanıcı adı (@) ya da bağlantı içeremez.");
        }

        return text;
    }

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();
}
