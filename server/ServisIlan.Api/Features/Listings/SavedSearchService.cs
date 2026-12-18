using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Json;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Features.Listings;

/// <summary>
/// Arama alarmları (oturum sahibine özel). Süzgeç arama parametreleriyle aynıdır; en az bir koşul şarttır (boş süzgeç her
/// ilanda bildirim üretirdi). Aynı süzgeç ikinci kez eklenmez; kullanıcı başına sınır Abuse:Listings:MaxSavedSearches.
/// </summary>
public sealed class SavedSearchService(
    AppDbContext db,
    ICurrentUser current,
    TimeProvider clock,
    IOptions<ListingLimitsOptions> limits)
{
    private const string EmptyMessage = "Haber verilebilmesi için en az bir süzgeç seçin.";

    /// <summary>saved_searches.criteria sütununun uzunluğu (SavedSearchConfiguration). Kaçışlı JSON'un uzunluğu bunu aşamaz.</summary>
    internal const int MaxCriteriaLength = 4000;

    /// <summary>En son eklenen önce.</summary>
    public async Task<List<SavedSearchResponse>> ListAsync(CancellationToken cancellationToken)
    {
        var userId = current.RequiredUserId;
        var rows = await db.SavedSearches.AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.CreatedAt).ThenByDescending(s => s.Id)
            .ToListAsync(cancellationToken);
        return rows.Select(ToResponse).ToList();
    }

    public async Task<SavedSearchResponse> CreateAsync(SavedSearchCriteria? request, CancellationToken cancellationToken)
    {
        var userId = current.RequiredUserId;
        var filter = ToFilter(request ?? throw ApiException.Validation(EmptyMessage), limits.Value);
        var json = Serialize(Canonical(filter));

        // Sayım ve ekleme tek işlemde, kullanıcı başına kilitle: eşzamanlı istekler sınırı aşamaz.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await UserWriteLocks.AcquireForActiveUserAsync(db, UserWriteLocks.SavedSearch(userId), userId, cancellationToken);

        var existing = await db.SavedSearches.AsNoTracking()
            .FirstOrDefaultAsync(s => s.UserId == userId && s.Criteria == json, cancellationToken);
        if (existing is not null)
        {
            return ToResponse(existing);
        }

        var max = limits.Value.MaxSavedSearches;
        if (await db.SavedSearches.CountAsync(s => s.UserId == userId, cancellationToken) >= max)
        {
            throw ApiException.Conflict(ErrorCodes.LimitReached, $"En fazla {max} arama için haber alabilirsiniz. Önce birini silin.");
        }

        var row = new SavedSearch
        {
            UserId = userId,
            Criteria = json,
            Type = filter.Type,
            Province = filter.Province,
            CreatedAt = clock.GetUtcNow(),
        };
        db.SavedSearches.Add(row);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ToResponse(row);
    }

    /// <summary>Başkasının ya da olmayan kayıt için de başarılıdır (eşgüçlü).</summary>
    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var userId = current.RequiredUserId;
        await db.SavedSearches.Where(s => s.Id == id && s.UserId == userId).ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>Arama kurallarıyla denetler. "Yalnızca yeni" alarmda anlamsızdır: yok sayılır.</summary>
    internal static ListingFilter ToFilter(SavedSearchCriteria c, ListingLimitsOptions options)
    {
        var filter = ListingSearchService.Parse(
            new SearchCriteria(
                c.Q, c.Type, c.Province, c.District, c.VehicleType, c.CapacityMin, c.CapacityMax, c.TimeBand, c.Experience,
                OnlyNew: false, c.SalaryMin, c.SalaryMax, Limit: null),
            options);

        // İlçe ilsiz süzmez; hiç sözcük içermeyen metin de süzmez.
        return filter with
        {
            Text = TurkishText.Words(filter.Text).Any() ? filter.Text : "",
            Districts = filter.Province is null ? [] : filter.Districts.Order(StringComparer.Ordinal).ToArray(),
        };
    }

    /// <summary>
    /// Sütuna yazılacak JSON. Alan sınırları tek tek makuldür ama tırnak, ters eğik çizgi ve kontrol karakteri JSON'da 2-6 karakter
    /// tuttuğu için toplam sütunu aşabilir: aşan arama 500 değil 400 olur.
    /// </summary>
    internal static string Serialize(SavedSearchCriteria criteria)
    {
        var json = JsonSerializer.Serialize(criteria, JsonDefaults.Options);
        return json.Length <= MaxCriteriaLength
            ? json
            : throw ApiException.Validation("Arama süzgeci çok uzun. Metni kısaltın ya da daha az ilçe seçin.");
    }

    internal static SavedSearchCriteria Canonical(ListingFilter f)
    {
        var criteria = new SavedSearchCriteria(
            f.Text.Length == 0 ? null : f.Text,
            f.Type is { } type ? EnumNames<ListingType>.ToName(type) : null,
            f.Province,
            f.Districts.Length == 0 ? null : f.Districts,
            f.VehicleType is { } vehicle ? EnumNames<VehicleType>.ToName(vehicle) : null,
            f.CapacityMin,
            f.CapacityMax,
            f.TimeBand is { } band ? EnumNames<TimeBand>.ToName(band) : null,
            f.Experience is { } experience ? EnumNames<Experience>.ToName(experience) : null,
            f.SalaryMin,
            f.SalaryMax);

        return criteria == new SavedSearchCriteria(null, null, null, null, null, null, null, null, null, null, null)
            ? throw ApiException.Validation(EmptyMessage)
            : criteria;
    }

    private static SavedSearchResponse ToResponse(SavedSearch row) =>
        new(row.Id, JsonSerializer.Deserialize<SavedSearchCriteria>(row.Criteria, JsonDefaults.Options)!, row.CreatedAt);
}
