using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Listings;

namespace ServisIlan.Api.Features.Moderation;

// İstek gövdeleri. Tüm alanlar null olabilir: eksik/yanlış alan doğrulayıcıda 400 olur, model bağlama hatası değil.
// Gövde hiç gönderilmeyebilir (istemci approve'u gövdesiz çağırır).

/// <param name="SubmittedAt">
/// İSTEĞE BAĞLI: yetkilinin ekranda gördüğü <c>submittedAt</c>. Doluysa ve ilanın şu anki gönderim zamanından farklıysa
/// (sahibi siz incelerken içeriği değiştirdi) karar verilmez, 409 döner: yetkili görmediği içeriği onaylamasın.
/// </param>
public sealed record ApproveRequest(DateTimeOffset? SubmittedAt);

/// <param name="Reason">Red sebebi; kırpıldıktan sonra 5-300 karakter, telefon numarası içeremez.</param>
/// <param name="SubmittedAt"><see cref="ApproveRequest.SubmittedAt"/> ile aynı.</param>
public sealed record RejectRequest(string? Reason, DateTimeOffset? SubmittedAt);

/// <summary>GET /api/moderation/count yanıtı: { "count": 3 }.</summary>
public sealed record PendingCountResponse(int Count);

/// <summary>PUT /api/admin/users/{id}/moderator gövdesi: { "enabled": true }.</summary>
public sealed record SetModeratorRequest(bool? Enabled);

/// <summary>PUT /api/admin/users/{id}/blocked gövdesi: { "enabled": true } engeller, false engeli kaldırır.</summary>
public sealed record SetBlockedRequest(bool? Enabled);

/// <param name="Reason">Kaldırma sebebi; <see cref="RejectRequest.Reason"/> ile aynı kurallar. Sahibine bildirilir.</param>
/// <param name="SubmittedAt">
/// Yetkilinin ekranda gördüğü gönderim zamanı. İlan bu arada yeniden gönderilip onaylanmışsa 409 döner: görülmemiş içerik kaldırılmasın.
/// </param>
public sealed record RemoveRequest(string? Reason, DateTimeOffset? SubmittedAt);

/// <summary>Gövde isteğe bağlıdır.</summary>
/// <param name="Until">Yetkilinin ekranda gördüğü en yeni şikâyetin zamanı; doluysa sonradan gelen şikâyetler açık kalır.</param>
public sealed record DismissReportsRequest(DateTimeOffset? Until);

/// <summary>Şikâyet edenin kimliği bilerek yoktur.</summary>
public sealed record ReportItemResponse(ReportReason Reason, string Note, DateTimeOffset CreatedAt);

/// <param name="ReportCount">Açık şikâyet sayısı; <paramref name="Reports"/> en yeni 20 tanesini taşır.</param>
public sealed record ReportedListingResponse(ListingResponse Listing, int ReportCount, IReadOnlyList<ReportItemResponse> Reports);
