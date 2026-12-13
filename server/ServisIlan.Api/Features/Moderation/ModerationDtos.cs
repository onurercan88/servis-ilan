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
