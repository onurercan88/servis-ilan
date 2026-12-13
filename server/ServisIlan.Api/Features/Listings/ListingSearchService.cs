using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Json;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Features.Listings;

/// <summary>Arama parametreleri (lib/models/search_filter.dart SearchFilter.toQuery ile aynı adlar ve biçimler).</summary>
public sealed record SearchCriteria(
    string? Q,
    string? Type,
    string? Province,
    string[]? Districts,
    string? VehicleType,
    int? CapacityMin,
    int? CapacityMax,
    string? TimeBand,
    string? Experience,
    bool? OnlyNew,
    int? SalaryMin,
    int? SalaryMax,
    int? Limit);

/// <summary>Doğrulanmış arama süzgeci. Arama ve arama alarmı aynı süzgeci kullanır.</summary>
public sealed record ListingFilter(
    string Text,
    ListingType? Type,
    string? Province,
    string[] Districts,
    VehicleType? VehicleType,
    int? CapacityMin,
    int? CapacityMax,
    TimeBand? TimeBand,
    Experience? Experience,
    bool OnlyNew,
    int? SalaryMin,
    int? SalaryMax);

/// <summary>
/// GET /api/search/listings. Kurallar SearchFilter.matches (istemci mock'u) ile BİREBİR aynıdır; yalnızca onaylı, yayındaki
/// ve süresi dolmamış ilanlar aranır; en yeni önce; sonuç sayısı sınırlıdır. Tek SQL sorgusudur (N+1 yok); arama metni
/// parametriktir (SQL enjeksiyonu yok) ve LIKE joker karakterleri (% _ \) kaçışlıdır.
/// </summary>
public sealed class ListingSearchService(
    AppDbContext db,
    ICurrentUser current,
    TimeProvider clock,
    Paging paging,
    IOptions<ListingLimitsOptions> limits)
{
    private const int MaxWords = 10;
    private const int MaxFieldLength = 60;

    public async Task<List<ListingResponse>> SearchAsync(SearchCriteria criteria, CancellationToken cancellationToken)
    {
        var options = limits.Value;
        var now = clock.GetUtcNow();
        var filter = Parse(criteria, options);
        var query = Apply(db.Listings.AsNoTracking().Public(now).VisibleTo(db, current.UserId), filter, now);

        var take = Math.Min(paging.Clamp(criteria.Limit ?? options.SearchResultMax), options.SearchResultMax);
        var rows = await query.NewestFirst().Take(take).ToListAsync(cancellationToken);
        return ListingMapper.ToResponses(rows, _ => false);
    }

    /// <summary>İstek parametrelerini denetler; geçersiz değer 400'dür.</summary>
    public static ListingFilter Parse(SearchCriteria criteria, ListingLimitsOptions options)
    {
        var text = criteria.Q?.Trim() ?? "";
        if (text.Length > options.SearchQueryMaxLength)
        {
            throw ApiException.Validation($"Arama metni en fazla {options.SearchQueryMaxLength} karakter olabilir.");
        }

        var districts = (criteria.Districts ?? []).Select(d => d?.Trim() ?? "").Where(d => d.Length > 0).Distinct().ToArray();
        if (districts.Length > options.SearchMaxDistricts)
        {
            throw ApiException.Validation($"En fazla {options.SearchMaxDistricts} ilçe seçilebilir.");
        }

        if (districts.Any(d => d.Length > MaxFieldLength) || criteria.Province?.Trim().Length > MaxFieldLength)
        {
            throw ApiException.Validation("İl ya da ilçe adı geçersiz.");
        }

        var type = ParseEnum<ListingType>(criteria.Type, "type");
        var vehicleType = ParseEnum<VehicleType>(criteria.VehicleType, "vehicleType");
        var timeBand = ParseEnum<TimeBand>(criteria.TimeBand, "timeBand");
        var experience = ParseEnum<Experience>(criteria.Experience, "experience");
        var province = string.IsNullOrWhiteSpace(criteria.Province) ? null : criteria.Province.Trim();
        RequireNonNegative(criteria.CapacityMin, "capacityMin");
        RequireNonNegative(criteria.CapacityMax, "capacityMax");
        RequireNonNegative(criteria.SalaryMin, "salaryMin");
        RequireNonNegative(criteria.SalaryMax, "salaryMax");

        return new ListingFilter(
            text, type, province, districts, vehicleType, criteria.CapacityMin, criteria.CapacityMax, timeBand, experience,
            criteria.OnlyNew == true, criteria.SalaryMin, criteria.SalaryMax);
    }

    /// <summary>Süzgeci sorguya uygular (görünürlük ve sıralama çağıranındır).</summary>
    public static IQueryable<Listing> Apply(IQueryable<Listing> query, ListingFilter filter, DateTimeOffset now)
    {
        if (filter.Type is { } wantedType)
        {
            query = query.Where(l => l.Type == wantedType);
        }

        if (filter.Province is { } province)
        {
            // Aranan ildeki ilan ya da güzergâhın varış ili; ilçe verilmişse ilçe listesi boş (ilin tamamı) ya da kesişen ilan.
            var districts = filter.Districts;
            query = districts.Length == 0
                ? query.Where(l => l.Province == province || l.DestinationProvince == province)
                : query.Where(l =>
                    (l.Province == province && (l.Districts.Length == 0 || l.Districts.Any(d => districts.Contains(d)))) ||
                    (l.DestinationProvince == province &&
                        (l.DestinationDistricts.Length == 0 || l.DestinationDistricts.Any(d => districts.Contains(d)))));
        }

        if (filter.VehicleType is { } wantedVehicle)
        {
            query = query.Where(l => l.VehicleType == wantedVehicle);
        }

        if (filter.CapacityMin is not null || filter.CapacityMax is not null)
        {
            // Kapasitesi olmayan ilan (şoför/hostes) kapasite süzgecinde elenir.
            var min = filter.CapacityMin ?? 0;
            var max = filter.CapacityMax ?? int.MaxValue;
            query = query.Where(l => l.Capacity != null && l.Capacity >= min && l.Capacity <= max);
        }

        if (filter.TimeBand is { } wantedBand)
        {
            query = query.Where(l => l.TimeBand == wantedBand);
        }

        if (filter.Experience is { } level)
        {
            query = WithExperience(query, level);
        }

        if (filter.OnlyNew)
        {
            var since = now - ListingRules.NewWindow;
            query = query.Where(l => l.PublishedAt >= since);
        }

        if (filter.SalaryMin is not null || filter.SalaryMax is not null)
        {
            // SalaryRange.overlaps: ücreti olmayan elenir; üst sınırı olmayan (min ve üzeri) sınırsızdır; tek değerli aralık alt = üst = o değer.
            var wantedMin = filter.SalaryMin;
            var wantedMax = filter.SalaryMax;
            query = query.Where(l =>
                (l.SalaryMin != null || l.SalaryMax != null) &&
                (wantedMin == null || l.SalaryMax == null || l.SalaryMax >= wantedMin) &&
                (wantedMax == null || (l.SalaryMin ?? l.SalaryMax) <= wantedMax));
        }

        foreach (var word in TurkishText.Words(filter.Text).Take(MaxWords))
        {
            var pattern = $"%{EscapeLike(word)}%";
            query = query.Where(l => EF.Functions.Like(l.SearchText + " " + l.OwnerSearch, pattern, "\\"));
        }

        return query;
    }

    /// <summary>
    /// Deneyim süzgeci (SearchFilter.matches): arayan ilanda istenen deneyim seçilen seviyeyi AŞMAMALI (deneyim şartı olmayan ilan geçer);
    /// iş arayan ilanda adayın deneyimi en az seçilen seviye olmalı. Seviyeler metin saklandığı için küme olarak verilir.
    /// </summary>
    private static IQueryable<Listing> WithExperience(IQueryable<Listing> query, Experience level)
    {
        var order = Enum.GetValues<Experience>();
        var atMost = order.Where(e => e <= level).ToArray();
        var atLeast = order.Where(e => e >= level).ToArray();
        ListingType[] wanted = [ListingType.VehicleWanted, ListingType.DriverWanted, ListingType.HostessWanted];
        return query.Where(l =>
            (wanted.Contains(l.Type) && (l.Experience == null || atMost.Contains(l.Experience.Value))) ||
            (!wanted.Contains(l.Type) && l.Experience != null && atLeast.Contains(l.Experience.Value)));
    }

    /// <summary>LIKE kalıbında kaçış karakteri ve jokerleri (\ % _) düz metin yapar.</summary>
    internal static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    private static T? ParseEnum<T>(string? raw, string name) where T : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return EnumNames<T>.TryParse(raw, out var value)
            ? value
            : throw ApiException.Validation($"'{name}' değeri geçersiz.");
    }

    private static void RequireNonNegative(int? value, string name)
    {
        if (value < 0)
        {
            throw ApiException.Validation($"'{name}' negatif olamaz.");
        }
    }
}
