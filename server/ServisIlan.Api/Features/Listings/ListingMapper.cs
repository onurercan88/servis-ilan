using System.Text.Json;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Auth;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Features.Listings;

/// <summary>
/// Listing varlığı → istemcinin okuduğu JSON (lib/models/listing.dart ile birebir). Onay akışı ajanı ve diğer özellikler
/// ilanı AYNI eşleyiciyle döndürmelidir. Telefon numarası bu yanıtta hiçbir koşulda yoktur.
/// </summary>
public static class ListingMapper
{
    /// <param name="includeReview">
    /// Kararı veren yetkilinin adı ve karar zamanı yalnızca ilan sahibine ve yetkililere gösterilir; herkese açık
    /// listelerde ve başkasının ilanında null döner (yetkili adı kamuya açık veri değildir).
    /// </param>
    public static ListingResponse ToResponse(Listing l, bool includeReview)
    {
        // Onay beklerken ve reddedilmişken tarihler yer tutucudur (istemci alanları yalnızca onaylı ilanda gösterir).
        var publishedAt = l.PublishedAt ?? l.CreatedAt;
        var expiresAt = l.ExpiresAt ?? l.CreatedAt + ListingRules.Lifetime;

        return new ListingResponse(
            l.Id,
            l.OwnerId,
            l.OwnerName,
            l.CompanyId,
            l.OwnerImageUrl,
            l.Status,
            l.IsFeatured,
            l.CreatedAt,
            publishedAt,
            expiresAt,
            l.Moderation,
            l.RejectionReason,
            l.SubmittedAt == default ? l.CreatedAt : l.SubmittedAt,
            includeReview ? l.ReviewedAt : null,
            includeReview ? l.ReviewedByName : null,
            l.Title,
            new ServiceAreaResponse(l.Province, l.Districts),
            l.DestinationProvince is { } destination ? new ServiceAreaResponse(destination, l.DestinationDistricts) : null,
            l.RouteNote,
            l.WorkDays,
            l.StartTime,
            l.EndTime,
            l.SalaryMin is null && l.SalaryMax is null ? null : new SalaryResponse(l.SalaryMin, l.SalaryMax),
            l.Description,
            new ListingContactResponse(l.AllowCall, l.AllowWhatsApp),
            ParseDetails(l.Details));
    }

    public static List<ListingResponse> ToResponses(IEnumerable<Listing> listings, Func<Listing, bool> includeReview) =>
        listings.Select(l => ToResponse(l, includeReview(l))).ToList();

    private static JsonElement ParseDetails(string json)
    {
        using var document = JsonDocument.Parse(DetailsCanonical.Canonicalize(json));
        return document.RootElement.Clone();
    }
}
