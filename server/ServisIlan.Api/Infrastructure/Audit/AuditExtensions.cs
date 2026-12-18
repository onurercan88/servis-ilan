using System.Text.Json;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Json;

namespace ServisIlan.Api.Infrastructure.Audit;

/// <summary>
/// Denetim kaydı yardımcısı. Kayıt bağlama EKLENİR, kaydedilmez: iş değişikliğiyle AYNI SaveChanges'te yazılsın
/// (karar verildi ama denetim kaydı yok ya da tersi olmasın). Telefon, kod, anahtar gibi sırları detaya yazmayın.
/// Eylem adları noktalıdır: "listing.approve", "listing.reject", "user.staff_role_changed", "user.public_identity_changed", "admin.assigned",
/// "auth.logout_all", "admin.user_search" (sorgu metni YAZILMAZ: yalnızca uzunluk ve sonuç sayısı).
/// </summary>
public static class AuditExtensions
{
    private const int MaxDetailChars = 4000;

    /// <param name="actorId">İşlemi yapan kullanıcı; sistem işlemlerinde null.</param>
    /// <param name="targetId">Hedefin kimliği (Guid ya da metin).</param>
    /// <param name="detail">İsteğe bağlı ayrıntı nesnesi; camelCase JSON olarak jsonb sütuna yazılır.</param>
    public static AuditLog Audit(
        this AppDbContext db,
        TimeProvider clock,
        Guid? actorId,
        string action,
        string targetType,
        object? targetId = null,
        object? detail = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetType);
        if (action.Length > 80 || targetType.Length > 40)
        {
            throw new ArgumentException("Denetim eylem adı en çok 80, hedef türü en çok 40 karakter olabilir.");
        }

        var target = targetId switch
        {
            null => null,
            Guid id => id.ToString("D"),
            var other => other.ToString(),
        };
        if (target is { Length: > 64 })
        {
            throw new ArgumentException("Denetim hedef kimliği en çok 64 karakter olabilir.", nameof(targetId));
        }

        string? json = null;
        if (detail is not null)
        {
            json = JsonSerializer.Serialize(detail, JsonDefaults.Options);
            if (json.Length > MaxDetailChars)
            {
                // Denetim ayrıntısı büyük veri çöplüğü olmasın; kısaltmak yerine geçerli bir JSON bırak.
                json = JsonSerializer.Serialize(new { truncated = true }, JsonDefaults.Options);
            }
        }

        var entry = new AuditLog
        {
            ActorId = actorId,
            Action = action,
            TargetType = targetType,
            TargetId = target,
            At = clock.GetUtcNow(),
            Detail = json,
        };
        db.AuditLogs.Add(entry);
        return entry;
    }
}
