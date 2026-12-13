using System.Net;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Infrastructure;
using ServisIlan.Api.Tests.Listings;

namespace ServisIlan.Api.Tests.Moderation;

/// <summary>
/// Eşzamanlı çift karar: yalnızca biri kazanır, diğeri 409 alır ve hiçbir yan etki bırakmaz (bildirim, denetim kaydı).
/// İlanın xmin sürümü eşzamanlılık belirtecidir; belirli yarışlar (AYRI bir işlemde tutulan satır kilidiyle) belirli kılınır.
/// </summary>
public class ModerationConcurrencyTests(ModerationApiFactory factory) : IClassFixture<ModerationApiFactory>
{
    /// <summary>
    /// İsteği başlatır, sunucu yazmak için satır kilidinde beklemeye başlayana kadar bekler, sonra "öteki yetkili"nin işlemini bitirir.
    /// İstek okumayı kilitten ÖNCE yaptığı için eski sürümü görür: tam olarak "iki yetkili aynı anda" durumu.
    /// </summary>
    private async Task<HttpResponseMessage> DecideWhileAnotherWriterHoldsTheRowAsync(Func<Task<HttpResponseMessage>> request, string otherWriterSql, Guid listingId)
    {
        await using var other = await ModerationTestSupport.HeldTransaction.BeginAsync(factory);
        await other.ExecuteAsync(otherWriterSql, ("id", listingId));

        var pending = Task.Run(request);
        await factory.WaitForLockWaitAsync();
        Assert.False(pending.IsCompleted);
        await other.CommitAsync();
        return await pending;
    }

    [Theory]
    [InlineData("approve")]
    [InlineData("reject")]
    public async Task When_another_staff_member_decides_between_the_read_and_the_write_the_second_decision_is_409_invalid_state_and_leaves_nothing_behind(string action)
    {
        var (owner, id, moderator) = await factory.ReadyAsync();

        using var response = await DecideWhileAnotherWriterHoldsTheRowAsync(
            () => action == "approve" ? moderator.Client.ApproveAsync(id) : moderator.Client.RejectAsync(id, "İkinci yetkilinin sebebi"),
            "UPDATE listings SET moderation = 'rejected', rejection_reason = 'Birinci yetkilinin sebebi', reviewed_at = now() WHERE id = @id",
            id);

        await response.AssertErrorAsync(HttpStatusCode.Conflict, ErrorCodes.InvalidState);
        var stored = await factory.ReadListingAsync(id);
        Assert.Equal(ModerationStatus.Rejected, stored.Moderation);
        Assert.Equal("Birinci yetkilinin sebebi", stored.RejectionReason);
        // Kaybedenin işlemi tümden geri alındı: bildirim ve denetim kaydı yok, karar bilgisi ezilmedi.
        Assert.Empty(await factory.NotificationsOfAsync(owner.UserId));
        Assert.Empty(await factory.AuditOfAsync(id));
        Assert.Null(stored.ReviewedById);
    }

    [Fact]
    public async Task When_the_owner_edits_the_listing_during_review_the_decision_is_409_conflict_and_the_listing_stays_pending()
    {
        var (owner, id, moderator) = await factory.ReadyAsync();

        using var response = await DecideWhileAnotherWriterHoldsTheRowAsync(
            () => moderator.Client.ApproveAsync(id),
            "UPDATE listings SET title = 'Sahibi değiştirdi', submitted_at = submitted_at + interval '1 minute' WHERE id = @id",
            id);

        await response.AssertErrorAsync(HttpStatusCode.Conflict, ErrorCodes.Conflict);
        var stored = await factory.ReadListingAsync(id);
        Assert.Equal(ModerationStatus.Pending, stored.Moderation);
        Assert.Equal("Sahibi değiştirdi", stored.Title);
        Assert.Empty(await factory.NotificationsOfAsync(owner.UserId));
        Assert.Empty(await factory.AuditOfAsync(id));
    }

    [Fact]
    public async Task When_the_owner_deletes_the_listing_during_review_the_decision_is_404()
    {
        var (_, id, moderator) = await factory.ReadyAsync();

        using var response = await DecideWhileAnotherWriterHoldsTheRowAsync(
            () => moderator.Client.RejectAsync(id, "Eksik bilgi var"),
            "DELETE FROM listings WHERE id = @id",
            id);

        await response.AssertErrorAsync(HttpStatusCode.NotFound, ErrorCodes.NotFound);
        Assert.Empty(await factory.AuditOfAsync(id));
    }

    [Fact]
    public async Task Many_simultaneous_decisions_by_two_staff_members_produce_exactly_one_winner_per_listing()
    {
        var owner = await factory.CompanyAsync();
        var first = await factory.ModeratorAsync("Ali Veli");
        var second = await factory.AdminAsync();

        for (var round = 0; round < 6; round++)
        {
            var id = await factory.PendingListingAsync(owner.UserId);
            var tasks = new List<Task<HttpResponseMessage>>();
            for (var i = 0; i < 4; i++)
            {
                var client = i % 2 == 0 ? first.Client : second.Client;
                tasks.Add(Task.Run(() => client.ApproveAsync(id)));
                tasks.Add(Task.Run(() => client.RejectAsync(id, "Aynı anda gelen red")));
            }

            var responses = await Task.WhenAll(tasks);
            try
            {
                var winners = responses.Count(r => r.StatusCode == HttpStatusCode.OK);
                var losers = responses.Count(r => r.StatusCode == HttpStatusCode.Conflict);
                Assert.Equal(1, winners);
                Assert.Equal(responses.Length - 1, losers);

                var stored = await factory.ReadListingAsync(id);
                var notifications = (await factory.NotificationsOfAsync(owner.UserId)).Where(n => n.ListingId == id).ToList();
                var audit = await factory.AuditOfAsync(id);
                Assert.Single(notifications);
                Assert.Single(audit);
                Assert.Equal(stored.Moderation == ModerationStatus.Approved ? NotificationType.ListingApproved : NotificationType.ListingRejected, notifications[0].Type);
                Assert.Equal(stored.Moderation == ModerationStatus.Approved ? "listing.approve" : "listing.reject", audit[0].Action);
                Assert.Equal(audit[0].ActorId, stored.ReviewedById);
            }
            finally
            {
                foreach (var response in responses)
                {
                    response.Dispose();
                }
            }
        }
    }
}
