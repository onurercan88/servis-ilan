using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Features.Listings;

/// <summary>İstemcideki ListingState'in sunucu karşılığı (lib/models/enums.dart); telde GİTMEZ, istemci kendisi hesaplar.</summary>
public enum ListingState { Active, Pending, Rejected, Expired, Unpublished }

/// <summary>
/// İlan yaşam döngüsü kuralları tek yerde. Onay akışı (approve/reject) da bunları kullanmalıdır:
/// onay anında yayın tarihi ve 14 günlük süre yazılır; düzenleme ilanı yeniden onaya gönderir.
/// </summary>
public static class ListingLifecycle
{
    /// <summary>Onay durumu önceliklidir; onaylanmamış ilanda süre işlemez (Listing.stateAt).</summary>
    public static ListingState StateAt(Listing l, DateTimeOffset now)
    {
        switch (l.Moderation)
        {
            case ModerationStatus.Pending:
                return ListingState.Pending;
            case ModerationStatus.Rejected:
                return ListingState.Rejected;
        }

        if (l.Status == ListingStatus.Unpublished)
        {
            return ListingState.Unpublished;
        }

        return l.ExpiresAt > now ? ListingState.Active : ListingState.Expired;
    }

    /// <summary>
    /// "Açık" ilan: kullanıcının aynı anda taşıyabileceği sayıya girer. Yayında olması gerekir (kullanıcının yayından kaldırdığı ilan,
    /// onay beklese de saymaz) ve ya onay beklemeli ya da onaylı ve süresi dolmamış olmalı. Reddedilen, süresi dolan ve
    /// kaldırılan ilan kotayı doldurmaz.
    /// </summary>
    public static bool IsOpen(Listing l, DateTimeOffset now) =>
        l.Status == ListingStatus.Published &&
        (l.Moderation == ModerationStatus.Pending ||
            (l.Moderation == ModerationStatus.Approved && l.ExpiresAt > now));

    /// <summary>
    /// Onaylar: yayın tarihi şimdi, süre şimdi + 14 gün, ret sebebi temizlenir. <paramref name="reviewerName"/> boşsa
    /// (yöneticinin kendi ilanı) karar bilgisi yazılmaz. Yayın tercihi (status) değişmez.
    /// </summary>
    public static void Approve(Listing l, DateTimeOffset now, Guid? reviewerId = null, string? reviewerName = null)
    {
        l.Moderation = ModerationStatus.Approved;
        l.PublishedAt = now;
        l.ExpiresAt = now + ListingRules.Lifetime;
        l.RejectionReason = null;
        l.ReviewedAt = reviewerName is null ? null : now;
        l.ReviewedByName = reviewerName;
        l.ReviewedById = reviewerName is null ? null : reviewerId;
    }

    /// <summary>İçerik değişti ya da reddedilen ilan yeniden gönderildi: onaya döner, karar bilgisi silinir, yayın tercihi "yayında" olur.</summary>
    public static void ResubmitForReview(Listing l, DateTimeOffset now)
    {
        l.Status = ListingStatus.Published;
        l.Moderation = ModerationStatus.Pending;
        l.RejectionReason = null;
        l.ReviewedAt = null;
        l.ReviewedByName = null;
        l.ReviewedById = null;
        l.SubmittedAt = now;
    }

    /// <summary><see cref="IsOpen"/> ile aynı tanım, sorgu olarak (sahibinin ilanları üzerinde kullanın).</summary>
    public static IQueryable<Listing> Open(this IQueryable<Listing> listings, DateTimeOffset now) =>
        listings.Where(l => l.Status == ListingStatus.Published &&
            (l.Moderation == ModerationStatus.Pending ||
                (l.Moderation == ModerationStatus.Approved && l.ExpiresAt > now)));

    /// <summary>
    /// Herkese açık listelerin ve aramanın tek tanımı: onaylı + yayında + süresi dolmamış + sahibi etkin kullanıcı
    /// (engellenen hesabın ilanı genel listelerden kalkar). Dolmuş ve yayından kaldırılmış ilan yalnızca sahibinde,
    /// favorilerde ve doğrudan adreste görünür.
    /// </summary>
    public static IQueryable<Listing> Public(this IQueryable<Listing> listings, DateTimeOffset now) =>
        listings.Where(l => l.Moderation == ModerationStatus.Approved &&
            l.Status == ListingStatus.Published &&
            l.ExpiresAt > now &&
            l.Owner!.Status == UserStatus.Active);

    /// <summary>Onaylı ve sahibi etkin ilan; yayın durumu ve süre aranmaz (detay, favori, şikâyet için).</summary>
    public static IQueryable<Listing> Approved(this IQueryable<Listing> listings) =>
        listings.Where(l => l.Moderation == ModerationStatus.Approved && l.Owner!.Status == UserStatus.Active);

    /// <summary>Bakanın engellediği kullanıcıların ilanları elenir (tek yönlü). Anonimde süzgeç yoktur.</summary>
    public static IQueryable<Listing> VisibleTo(this IQueryable<Listing> listings, AppDbContext db, Guid? viewerId) =>
        viewerId is { } viewer
            ? listings.Where(l => !db.UserBlocks.Any(b => b.BlockerId == viewer && b.BlockedId == l.OwnerId))
            : listings;

    /// <summary>En yeni yayınlanan önce (kararlı: eşit zamanda yeni kimlik önce).</summary>
    public static IOrderedQueryable<Listing> NewestFirst(this IQueryable<Listing> listings) =>
        listings.OrderByDescending(l => l.PublishedAt).ThenByDescending(l => l.Id);
}
