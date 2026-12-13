using Microsoft.EntityFrameworkCore;
using Npgsql;
using ServisIlan.Api.Data;

namespace ServisIlan.Api.Features.Moderation;

/// <summary>
/// "Yetkili bu ilanı en son hangi sürümüyle gördü?" kaydı. Yayındaki uygulama onay/red isteğinde submittedAt göndermiyor;
/// kayıt olmasaydı yetkili, ekranı açtıktan sonra sahibinin değiştirdiği (hiç görmediği) içeriği onaylayabilirdi.
/// İlan detayı yetkiliye verilirken yazılır; karar sırasında submittedAt gelmemişse bununla karşılaştırılır.
/// </summary>
public sealed class ReviewSightings(AppDbContext db)
{
    public async Task RecordAsync(Guid reviewerId, Guid listingId, DateTimeOffset submittedAt, CancellationToken cancellationToken)
    {
        try
        {
            await db.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO review_sightings (reviewer_id, listing_id, submitted_at)
                 VALUES ({reviewerId}, {listingId}, {submittedAt})
                 ON CONFLICT (reviewer_id, listing_id) DO UPDATE SET submitted_at = EXCLUDED.submitted_at
                 """,
                cancellationToken);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            // İlan bu sırada silindi: kaydedilecek bir şey kalmadı.
        }
    }

    public Task<DateTimeOffset?> LastSeenAsync(Guid reviewerId, Guid listingId, CancellationToken cancellationToken) =>
        db.ReviewSightings.AsNoTracking()
            .Where(s => s.ReviewerId == reviewerId && s.ListingId == listingId)
            .Select(s => (DateTimeOffset?)s.SubmittedAt)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>Karar verildi: ilan sonra yeniden onaya gelirse eski kayıt yanlış çakışma üretmesin.</summary>
    public Task ForgetAsync(Guid listingId, CancellationToken cancellationToken) =>
        db.ReviewSightings.Where(s => s.ListingId == listingId).ExecuteDeleteAsync(cancellationToken);
}
