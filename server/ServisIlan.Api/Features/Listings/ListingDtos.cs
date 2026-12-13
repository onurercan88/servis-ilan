using System.Text.Json;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Auth;

namespace ServisIlan.Api.Features.Listings;

// Giriş (istek) nesneleri: lib/models/listing.dart ListingInput.toJson() ile birebir. Tüm alanlar null olabilir; eksik alan
// 400 validation_error olarak ListingValidator'da yakalanır (model bağlama varsayılanları sessizce kabul edilmesin diye).
// İstemcinin fazladan gönderdiği alanlar (moderation, publishedAt, expiresAt, status, isFeatured, ownerId...) tanımlı DEĞİLDİR: yok sayılır.

public sealed record ListingRequest(
    string? Title,
    ServiceAreaInput? Area,
    ServiceAreaInput? Destination,
    string? RouteNote,
    List<WorkDay>? WorkDays,
    TimeOnly? StartTime,
    TimeOnly? EndTime,
    SalaryDto? Salary,
    string? Description,
    ListingContactDto? Contact,
    ListingDetailsInput? Details);

public sealed record SalaryDto(int? Min, int? Max);

public sealed record ListingContactDto(bool? AllowCall, bool? AllowWhatsApp);

/// <summary>
/// lib/models/listing_details.dart ListingDetails.toJson(): tip ayırıcısı "type"; alanlar tipe göre değişir. Tüm tiplerin
/// alanları tek kayıtta toplanır, her tipe ait olmayanlar yok sayılır (ListingValidator tipe göre denetler).
/// </summary>
public sealed record ListingDetailsInput(
    ListingType? Type,
    VehicleType? VehicleType,
    int? PassengerCapacity,
    DateOnly? StartDate,
    LicenseClass? LicenseClass,
    bool? SrcRequired,
    bool? PsychotechnicRequired,
    VehicleInput? Vehicle,
    List<LicenseClass>? LicenseClasses,
    bool? HasSrc,
    bool? HasPsychotechnic,
    Experience? Experience);

public sealed record ReportRequest(ReportReason? Reason, string? Note);

/// <summary>Engellenen kullanıcı. <paramref name="Name"/> ilanlarda görünen addır (firma adı ya da "Ad S."); telefon yoktur.</summary>
public sealed record BlockedUserResponse(Guid UserId, string Name, DateTimeOffset BlockedAt);

/// <summary>Arama alarmının süzgeci; adlar GET /api/search/listings parametreleriyle aynıdır (SearchFilter.toQuery).</summary>
public sealed record SavedSearchCriteria(
    string? Q,
    string? Type,
    string? Province,
    string[]? District,
    string? VehicleType,
    int? CapacityMin,
    int? CapacityMax,
    string? TimeBand,
    string? Experience,
    int? SalaryMin,
    int? SalaryMax);

public sealed record SavedSearchResponse(Guid Id, SavedSearchCriteria Criteria, DateTimeOffset CreatedAt);

// Çıkış (yanıt) nesneleri: lib/models/listing.dart Listing.fromJson ile birebir (README "Örnek ilan yanıtı").
// Telefon numarası HİÇBİR ilan yanıtında yoktur; yalnızca ContactInfoResponse'ta (GET .../contact) döner.

public sealed record ListingResponse(
    Guid Id,
    Guid OwnerId,
    string OwnerName,
    Guid? CompanyId,
    string? OwnerImageUrl,
    ListingStatus Status,
    bool IsFeatured,
    DateTimeOffset CreatedAt,
    DateTimeOffset PublishedAt,
    DateTimeOffset ExpiresAt,
    ModerationStatus Moderation,
    string? RejectionReason,
    DateTimeOffset SubmittedAt,
    DateTimeOffset? ReviewedAt,
    string? ReviewedByName,
    string Title,
    ServiceAreaResponse Area,
    ServiceAreaResponse? Destination,
    string RouteNote,
    IReadOnlyList<WorkDay> WorkDays,
    TimeOnly StartTime,
    TimeOnly EndTime,
    SalaryResponse? Salary,
    string Description,
    ListingContactResponse Contact,
    JsonElement Details);

public sealed record SalaryResponse(int? Min, int? Max);

public sealed record ListingContactResponse(bool AllowCall, bool AllowWhatsApp);

/// <summary>GET /api/listings/{id}/contact yanıtı (README "Veri biçimi"). Telefon 10 hane.</summary>
public sealed record ContactInfoResponse(string Phone, bool AllowCall, bool AllowWhatsApp);
