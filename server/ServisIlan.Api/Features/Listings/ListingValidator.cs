using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Auth;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Features.Listings;

/// <summary>
/// İlan girişinin sunucu doğrulaması. İstemci kuralları (lib/core/utils/validators.dart ve ilan formu: telefon yok,
/// kapasite 1-100, model yılı 1980..bu yıl+1, vehicleWanted'da nereden/nereye ilçeleri, çalışma günü, ücret aralığı) ve
/// sunucu sınırları: il/ilçe listeden olmalı (TurkeyLocations), metinler temizlenir ve uzunluğu sınırlanır, tip-ayrıntı
/// eşleşmesi, saat ve tarih makul, ücret üst sınırı. İlk hata 400 validation_error olarak fırlatılır (Türkçe, alan adı içerir).
/// </summary>
public static partial class ListingValidator
{
    // Formdaki sınırlar 80 (başlık, güzergâh) ve 500 (açıklama); sunucu eski/başka istemciler için pay bırakır.
    public const int MaxTitleLength = 100;
    public const int MaxRouteNoteLength = 120;
    public const int MaxDescriptionLength = 1000;
    public const int MaxSalary = 1_000_000;
    public const int MinModelYear = 1980;

    /// <summary>İşe başlama tarihi için makul aralık: en çok bir yıl geçmiş, en çok iki yıl ileri.</summary>
    private const int StartDatePastDays = 365;
    private const int StartDateFutureDays = 730;

    /// <summary>İlan türü details.type'tadır (istemcinin ListingInput.type'ı details.type'tır).</summary>
    public static ListingType RequireType(ListingRequest request) =>
        request.Details?.Type ?? throw ApiException.Validation("İlan türü (details.type) zorunlu.");

    public static ListingContent Validate(ListingRequest request, DateOnly today)
    {
        var type = RequireType(request);
        var title = CleanText(request.Title, "İlan başlığı", MaxTitleLength, required: true, multiline: false);
        var routeNote = CleanText(request.RouteNote, "Güzergâh notu", MaxRouteNoteLength, required: false, multiline: false);
        var description = CleanText(request.Description, "Açıklama", MaxDescriptionLength, required: false, multiline: true);
        // Alanlar tek tek temiz olsa da numara aralarına bölünmüş olabilir ("0532 111" başlıkta, "22 33" güzergâh notunda).
        if (PhoneTextGuard.ContainsPhoneAcross(title, routeNote, description))
        {
            throw ApiException.Validation("Başlık, güzergâh notu ve açıklama birlikte bir telefon numarası oluşturamaz. Numara yalnızca izninizle, iletişim düğmeleriyle paylaşılır.");
        }

        var wantsRoute = type == ListingType.VehicleWanted;
        var (province, districts) = ValidateArea(request.Area, wantsRoute ? "Nereden" : "Çalışma bölgesi", requireDistricts: wantsRoute);

        string? destinationProvince = null;
        string[] destinationDistricts = [];
        if (wantsRoute)
        {
            if (request.Destination is null)
            {
                throw ApiException.Validation("“Nereye” için il ve ilçe seçin.");
            }

            (destinationProvince, destinationDistricts) = ValidateArea(request.Destination, "Nereye", requireDistricts: true);
        }
        else if (request.Destination is not null)
        {
            throw ApiException.Validation("Varış bölgesi (destination) yalnızca araç arayan ilanlarda olur.");
        }

        var workDays = ValidateWorkDays(request.WorkDays, required: type != ListingType.DriverWanted);

        if (request.StartTime is not { } start || request.EndTime is not { } end)
        {
            throw ApiException.Validation("Çalışma saatlerini girin.");
        }

        if (start == end)
        {
            throw ApiException.Validation("Bitiş saati başlangıç saatinden farklı olmalı.");
        }

        var (salaryMin, salaryMax) = ValidateSalary(request.Salary);
        var contact = request.Contact;
        var details = ValidateDetails(type, request.Details!, today);

        return new ListingContent(
            type,
            title,
            province,
            districts,
            destinationProvince,
            destinationDistricts,
            routeNote,
            workDays,
            start,
            end,
            salaryMin,
            salaryMax,
            description,
            contact?.AllowCall ?? false,
            contact?.AllowWhatsApp ?? false,
            details.Json,
            details.VehicleType,
            details.Capacity,
            details.Experience);
    }

    private static (string Province, string[] Districts) ValidateArea(ServiceAreaInput? area, string label, bool requireDistricts)
    {
        var province = area?.Province?.Trim();
        if (!TurkeyLocations.IsProvince(province))
        {
            throw ApiException.Validation($"{label} için geçerli bir il seçin.");
        }

        var districts = new List<string>();
        foreach (var raw in area!.Districts ?? [])
        {
            var district = raw?.Trim();
            if (!TurkeyLocations.IsDistrictOf(province, district))
            {
                throw ApiException.Validation($"{label} için seçilen ilçelerden biri geçersiz.");
            }

            if (!districts.Contains(district!))
            {
                districts.Add(district!);
            }
        }

        if (requireDistricts && districts.Count == 0)
        {
            throw ApiException.Validation($"“{label}” için en az bir ilçe seçin.");
        }

        return (province!, districts.ToArray());
    }

    private static WorkDay[] ValidateWorkDays(List<WorkDay>? days, bool required)
    {
        var distinct = (days ?? []).Distinct().Order().ToArray();
        if (required && distinct.Length == 0)
        {
            throw ApiException.Validation("Çalışma günlerini seçin.");
        }

        return distinct;
    }

    private static (int? Min, int? Max) ValidateSalary(SalaryDto? salary)
    {
        // Hiç değer yok = ücret belirtilmemiş (istemci boş SalaryRange'i null yollar, ama {min:null,max:null} da gelebilir).
        if (salary is not { } range || (range.Min is null && range.Max is null))
        {
            return (null, null);
        }

        foreach (var (value, label) in new[] { (range.Min, "En düşük ücret"), (range.Max, "En yüksek ücret") })
        {
            if (value is { } amount && (amount < 1 || amount > MaxSalary))
            {
                throw ApiException.Validation($"{label} 1 ile 1.000.000 TL arasında olmalı.");
            }
        }

        if (range.Min is { } min && range.Max is { } max && max < min)
        {
            throw ApiException.Validation("En yüksek ücret, en düşük ücretten küçük olamaz.");
        }

        return (range.Min, range.Max);
    }

    private sealed record DetailsData(string Json, VehicleType? VehicleType, int? Capacity, Experience? Experience);

    private static DetailsData ValidateDetails(ListingType type, ListingDetailsInput input, DateOnly today)
    {
        switch (type)
        {
            case ListingType.VehicleWanted:
            {
                var vehicleType = input.VehicleType ?? throw ApiException.Validation("Araç tipini seçin.");
                var capacity = RequireCapacity(input.PassengerCapacity);
                if (input.StartDate is { } date &&
                    (date < today.AddDays(-StartDatePastDays) || date > today.AddDays(StartDateFutureDays)))
                {
                    throw ApiException.Validation("İşe başlama tarihi makul bir aralıkta olmalı.");
                }

                return new DetailsData(
                    ListingContent.SerializeDetails(new VehicleWantedDetails(type, vehicleType, capacity, input.StartDate)),
                    vehicleType,
                    capacity,
                    null);
            }

            case ListingType.DriverWanted:
            {
                var license = input.LicenseClass ?? throw ApiException.Validation("Aranan ehliyet sınıfını seçin.");
                return new DetailsData(
                    ListingContent.SerializeDetails(new DriverWantedDetails(type, license, input.SrcRequired ?? false, input.PsychotechnicRequired ?? false)),
                    null,
                    null,
                    null);
            }

            case ListingType.HostessWanted:
            case ListingType.HostessSeeking:
            {
                var experience = input.Experience ?? throw ApiException.Validation("Deneyim seçin.");
                return new DetailsData(ListingContent.SerializeDetails(new ExperienceDetails(type, experience)), null, null, experience);
            }

            case ListingType.VehicleSeeking:
            {
                var vehicle = input.Vehicle ?? throw ApiException.Validation("Araç bilgilerini girin.");
                var vehicleType = vehicle.Type ?? throw ApiException.Validation("Araç tipini seçin.");
                var capacity = RequireCapacity(vehicle.Capacity);
                var maxYear = today.Year + 1;
                if (vehicle.ModelYear is not { } year || year < MinModelYear || year > maxYear)
                {
                    throw ApiException.Validation($"Araç model yılı {MinModelYear} ile {maxYear} arasında olmalı.");
                }

                var experience = input.Experience ?? throw ApiException.Validation("Deneyim seçin.");
                return new DetailsData(
                    ListingContent.SerializeDetails(new VehicleSeekingDetails(type, new VehicleBody(vehicleType, capacity, year), experience)),
                    vehicleType,
                    capacity,
                    experience);
            }

            case ListingType.DriverSeeking:
            {
                var licenses = (input.LicenseClasses ?? []).Distinct().Order().ToArray();
                if (licenses.Length == 0)
                {
                    throw ApiException.Validation("Ehliyet sınıfınızı seçin.");
                }

                var experience = input.Experience ?? throw ApiException.Validation("Deneyim seçin.");
                return new DetailsData(
                    ListingContent.SerializeDetails(new DriverSeekingDetails(type, licenses, input.HasSrc ?? false, input.HasPsychotechnic ?? false, experience)),
                    null,
                    null,
                    experience);
            }

            default:
                throw ApiException.Validation("İlan türü geçersiz.");
        }
    }

    private static int RequireCapacity(int? capacity) =>
        capacity is >= 1 and <= 100
            ? capacity.Value
            : throw ApiException.Validation("Kapasite 1 ile 100 arasında bir sayı olmalı.");

    /// <summary>
    /// Herkese açık metin: fazla boşluk tek boşluğa iner (çok satırlı alanda satır sonları korunur, en çok iki ardışık),
    /// kontrol ve biçim karakterleri (sıfır genişlikli, yön değiştiren; telefonu gizlemekte kullanılır) ve görünmez dolgu
    /// harfleri (Hangul dolgu) reddedilir, uzunluk sınırlanır, telefon numarası (PhoneTextGuard) ve başka iletişim kanalı
    /// (e-posta, @kullanıcı adı, bağlantı; ContactChannelGuard) içeremez. Yalnızca yetkiliye giden metinlerde (şikâyet notu)
    /// bağlantıya izin verilir (<paramref name="allowContactChannels"/>); telefon her zaman yasaktır.
    /// </summary>
    internal static string CleanText(string? value, string label, int maxLength, bool required, bool multiline, bool allowContactChannels = false)
    {
        var text = (value ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        foreach (var rune in text.EnumerateRunes())
        {
            // Satır sonu ve sekme aşağıda boşluğa (çok satırlı alanda satır sonu korunarak) çevrilir.
            if (rune.Value is '\n' or '\t')
            {
                continue;
            }

            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.OtherNotAssigned
                or UnicodeCategory.PrivateUse or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                || PhoneTextGuard.IsInvisibleFiller(rune.Value))
            {
                throw ApiException.Validation($"{label} geçersiz karakter içeriyor.");
            }
        }

        text = multiline
            ? string.Join('\n', text.Split('\n').Select(line => InlineSpaces().Replace(line, " ").Trim()))
            : AnySpaces().Replace(text, " ");
        text = TooManyNewlines().Replace(text.Trim(), "\n\n").Normalize(NormalizationForm.FormC);

        if (text.Length == 0)
        {
            return required ? throw ApiException.Validation($"{label} zorunlu.") : "";
        }

        if (text.Length > maxLength)
        {
            throw ApiException.Validation($"{label} en fazla {maxLength} karakter olabilir.");
        }

        if (PhoneTextGuard.ContainsPhone(text))
        {
            throw ApiException.Validation($"{label} alanına telefon numarası yazmayın. Numara yalnızca izninizle, iletişim düğmeleriyle paylaşılır.");
        }

        if (!allowContactChannels && ContactChannelGuard.ContainsChannel(text))
        {
            throw ApiException.Validation($"{label} alanına e-posta, kullanıcı adı (@) ya da bağlantı yazmayın. İletişim yalnızca uygulamadaki düğmelerle kurulur.");
        }

        return text;
    }

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex AnySpaces();

    [GeneratedRegex(@"[^\S\n]+", RegexOptions.CultureInvariant)]
    private static partial Regex InlineSpaces();

    [GeneratedRegex(@"\n{3,}", RegexOptions.CultureInvariant)]
    private static partial Regex TooManyNewlines();
}
