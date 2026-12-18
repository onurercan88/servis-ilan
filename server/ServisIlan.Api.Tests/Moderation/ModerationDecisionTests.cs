using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Infrastructure;
using ServisIlan.Api.Tests.Listings;

namespace ServisIlan.Api.Tests.Moderation;

/// <summary>Onay kuyruğu, onay ve red: yaşam döngüsü, yan etkiler, hata kodları (README "Onay akışı" ve "Sunucuda zorunlu kurallar").</summary>
public class ModerationDecisionTests(ModerationApiFactory factory) : IClassFixture<ModerationApiFactory>
{
    private static readonly TimeSpan Fourteen = TimeSpan.FromDays(14);

    private static string Prop(JsonElement element, string name) => element.GetProperty(name).GetString()!;

    private static List<Guid> Ids(JsonElement array) => array.EnumerateArray().Select(ListingTestSupport.IdOf).ToList();

    // ---- Kuyruk --------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_queue_lists_pending_published_listings_oldest_first_without_the_reviewers_own_and_the_count_matches()
    {
        await factory.ClearListingsAsync();
        var now = factory.Clock.GetUtcNow();
        var owner = await factory.CompanyAsync();
        var moderator = await factory.ModeratorAsync();
        var admin = await factory.AdminAsync();
        var blockedOwner = await factory.ActorAsync(UserRole.Company, status: UserStatus.Blocked);

        var newest = await factory.PendingListingAsync(owner.UserId, l => l.SubmittedAt = now);
        var oldest = await factory.PendingListingAsync(owner.UserId, l => l.SubmittedAt = now - TimeSpan.FromDays(3));
        var middle = await factory.PendingListingAsync(owner.UserId, l => l.SubmittedAt = now - TimeSpan.FromDays(1));
        var moderatorsOwn = await factory.PendingListingAsync(moderator.UserId, l => l.SubmittedAt = now - TimeSpan.FromDays(2));
        // Kuyrukta olmayanlar: onaylı, reddedilmiş, kullanıcının yayından kaldırdığı, engelli sahibin.
        await factory.SeedListingAsync(owner.UserId, approved: true);
        await factory.SeedListingAsync(owner.UserId, approved: false, entity: l => l.Moderation = ModerationStatus.Rejected);
        await factory.PendingListingAsync(owner.UserId, l => l.Status = ListingStatus.Unpublished);
        await factory.PendingListingAsync(blockedOwner.UserId);

        // Moderatör kendi ilanını görmez.
        using var forModerator = await moderator.Client.GetAsync("/api/moderation/listings?status=pending");
        Assert.Equal([oldest, middle, newest], Ids(await forModerator.OkAsync()));
        Assert.Equal(3, (await (await moderator.Client.GetAsync("/api/moderation/count")).OkAsync()).GetProperty("count").GetInt32());

        // Yönetici moderatörün ilanını görür, kendi (olmayan) ilanı hariç; sıra en eskiden yeniye.
        using var forAdmin = await admin.Client.GetAsync("/api/moderation/listings");
        Assert.Equal([oldest, moderatorsOwn, middle, newest], Ids(await forAdmin.OkAsync()));
        Assert.Equal(4, (await (await admin.Client.GetAsync("/api/moderation/count")).OkAsync()).GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task Queue_items_use_the_listing_json_shape_without_any_phone_number()
    {
        await factory.ClearListingsAsync();
        var owner = await factory.CompanyAsync();
        var moderator = await factory.ModeratorAsync();
        var id = await factory.PendingListingAsync(owner.UserId);

        var list = await (await moderator.Client.GetAsync("/api/moderation/listings")).OkAsync();
        var item = Assert.Single(list.EnumerateArray());
        var detail = await moderator.Client.GetOkAsync($"/api/listings/{id}");

        // Yetkili için detayla aynı anahtarlar ve değerler (aynı eşleyici); telefon HİÇBİR yerde yok.
        Assert.Equal(detail.EnumerateObject().Select(p => p.Name), item.EnumerateObject().Select(p => p.Name));
        Assert.Equal("pending", Prop(item, "moderation"));
        Assert.DoesNotContain("phone", item.EnumerateObject().Select(p => p.Name));
        Assert.DoesNotContain(await factory.PhoneOfAsync(owner.UserId), item.GetRawText());
    }

    [Fact]
    public async Task The_queue_returns_at_most_200_oldest_first_while_the_count_stays_exact()
    {
        await factory.ClearListingsAsync();
        var owner = await factory.CompanyAsync();
        var moderator = await factory.ModeratorAsync();
        var start = factory.Clock.GetUtcNow() - TimeSpan.FromDays(10);
        await factory.WithDbAsync(async db =>
        {
            for (var i = 0; i < 205; i++)
            {
                var listing = TestData.NewListing(owner.UserId, "Test Firma");
                listing.Moderation = ModerationStatus.Pending;
                listing.CreatedAt = start;
                listing.SubmittedAt = start.AddMinutes(i);
                listing.Title = $"Toplu ilan {i:D3}";
                db.Listings.Add(listing);
            }

            await db.SaveChangesAsync();
        });

        var list = await (await moderator.Client.GetAsync("/api/moderation/listings")).OkAsync();
        var titles = list.EnumerateArray().Select(l => Prop(l, "title")).ToList();
        Assert.Equal(200, titles.Count);
        Assert.Equal("Toplu ilan 000", titles[0]);
        Assert.Equal("Toplu ilan 199", titles[^1]);
        Assert.Equal(205, (await (await moderator.Client.GetAsync("/api/moderation/count")).OkAsync()).GetProperty("count").GetInt32());
    }

    [Theory]
    [InlineData("approved")]
    [InlineData("rejected")]
    [InlineData("PENDING")]
    [InlineData("1")]
    public async Task Only_the_pending_status_is_listed_other_values_are_rejected_instead_of_silently_ignored(string status)
    {
        var moderator = await factory.ModeratorAsync();
        using var response = await moderator.Client.GetAsync($"/api/moderation/listings?status={status}");
        await response.AssertErrorAsync(HttpStatusCode.BadRequest, ErrorCodes.ValidationError);
    }

    // ---- Onay ----------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Approving_publishes_for_fourteen_days_from_now_and_records_who_decided()
    {
        await factory.ClearListingsAsync();
        var (owner, id, moderator) = await factory.ReadyAsync();
        var submittedAt = (await factory.ReadListingAsync(id)).SubmittedAt;
        Assert.DoesNotContain(id, await factory.Anonymous().GetIdsAsync("/api/listings"));
        using (var hidden = await factory.Anonymous().GetAsync($"/api/listings/{id}"))
        {
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        }

        factory.Clock.Advance(TimeSpan.FromHours(5));   // bekleme süresi 14 günü yemez
        var now = factory.Clock.GetUtcNow();

        using var response = await moderator.Client.ApproveAsync(id);
        var approved = await response.OkAsync();

        Assert.Equal("approved", Prop(approved, "moderation"));
        Assert.Equal("published", Prop(approved, "status"));
        Assert.Equal(now, approved.GetProperty("publishedAt").GetDateTimeOffset());
        Assert.Equal(now + Fourteen, approved.GetProperty("expiresAt").GetDateTimeOffset());
        Assert.Equal(JsonValueKind.Null, approved.GetProperty("rejectionReason").ValueKind);
        Assert.Equal(now, approved.GetProperty("reviewedAt").GetDateTimeOffset());
        Assert.Equal("Zeynep A.", Prop(approved, "reviewedByName"));
        Assert.Equal(submittedAt, approved.GetProperty("submittedAt").GetDateTimeOffset());

        var stored = await factory.ReadListingAsync(id);
        Assert.Equal(moderator.UserId, stored.ReviewedById);
        Assert.Equal(ModerationStatus.Approved, stored.Moderation);

        // Artık herkese açık; karar veren yetkilinin adı yalnızca sahibine ve yetkililere gider.
        Assert.Contains(id, await factory.Anonymous().GetIdsAsync("/api/listings"));
        var anonymous = await factory.Anonymous().GetOkAsync($"/api/listings/{id}");
        Assert.Equal(JsonValueKind.Null, anonymous.GetProperty("reviewedByName").ValueKind);
        var forOwner = await owner.Client.GetOkAsync($"/api/listings/{id}");
        Assert.Equal("Zeynep A.", Prop(forOwner, "reviewedByName"));
    }

    [Fact]
    public async Task The_reviewer_name_is_the_short_public_name_with_turkish_capitalisation()
    {
        var owner = await factory.CompanyAsync();
        var moderator = await factory.ModeratorAsync("Ahmet ışık");
        var id = await factory.PendingListingAsync(owner.UserId);

        using var response = await moderator.Client.ApproveAsync(id);

        Assert.Equal("Ahmet I.", Prop(await response.OkAsync(), "reviewedByName"));
    }

    [Fact]
    public async Task An_admin_can_approve_too()
    {
        var owner = await factory.CompanyAsync();
        var admin = await factory.AdminAsync("Yılmaz Yönetici");
        var id = await factory.PendingListingAsync(owner.UserId);

        using var response = await admin.Client.ApproveAsync(id);

        var approved = await response.OkAsync();
        Assert.Equal("approved", Prop(approved, "moderation"));
        Assert.Equal("Yılmaz Y.", Prop(approved, "reviewedByName"));
    }

    [Fact]
    public async Task Approve_accepts_no_body_an_empty_body_and_an_empty_object()
    {
        var owner = await factory.CompanyAsync();
        var moderator = await factory.ModeratorAsync();
        var noBody = await factory.PendingListingAsync(owner.UserId);
        var emptyBody = await factory.PendingListingAsync(owner.UserId);
        var emptyObject = await factory.PendingListingAsync(owner.UserId);

        using var first = await moderator.Client.ApproveAsync(noBody);
        using var second = await moderator.Client.PostRawAsync($"/api/moderation/listings/{emptyBody}/approve", "");
        using var third = await moderator.Client.PostRawAsync($"/api/moderation/listings/{emptyObject}/approve", "{}");

        Assert.Equal("approved", Prop(await first.OkAsync(), "moderation"));
        Assert.Equal("approved", Prop(await second.OkAsync(), "moderation"));
        Assert.Equal("approved", Prop(await third.OkAsync(), "moderation"));
    }

    [Fact]
    public async Task Approving_an_unpublished_pending_listing_keeps_the_owners_choice_and_the_notification_says_so()
    {
        var owner = await factory.CompanyAsync();
        var moderator = await factory.ModeratorAsync();
        var id = await factory.PendingListingAsync(owner.UserId, l => l.Status = ListingStatus.Unpublished);

        using var response = await moderator.Client.ApproveAsync(id);

        var approved = await response.OkAsync();
        Assert.Equal("approved", Prop(approved, "moderation"));
        Assert.Equal("unpublished", Prop(approved, "status"));
        var notification = Assert.Single(await factory.NotificationsOfAsync(owner.UserId));
        Assert.DoesNotContain("yayına alındı", notification.Body);
        Assert.Contains("yayından kaldırılmış", notification.Body);
        // Yayında olmadığı için herkese açık listede yine yok.
        Assert.DoesNotContain(id, await factory.Anonymous().GetIdsAsync("/api/listings"));
    }

    [Fact]
    public async Task Approval_of_a_changed_listing_is_refused_when_the_reviewer_saw_an_older_version()
    {
        var (owner, id, moderator) = await factory.ReadyAsync();
        var seen = (await factory.ReadListingAsync(id)).SubmittedAt;
        // Yetkili ekranı açtıktan sonra sahibi içeriği değiştirip yeniden gönderdi.
        factory.Clock.Advance(TimeSpan.FromMinutes(7));
        await factory.ModifyAsync(id, l => { l.Title = "Sonradan değişen başlık"; l.SubmittedAt = factory.Clock.GetUtcNow(); });

        using var stale = await moderator.Client.PostJsonAsync($"/api/moderation/listings/{id}/approve", new { submittedAt = seen });
        await stale.AssertErrorAsync(HttpStatusCode.Conflict, ErrorCodes.Conflict);
        Assert.Equal(ModerationStatus.Pending, (await factory.ReadListingAsync(id)).Moderation);
        Assert.Empty(await factory.NotificationsOfAsync(owner.UserId));

        var current = (await factory.ReadListingAsync(id)).SubmittedAt;
        using var fresh = await moderator.Client.PostJsonAsync($"/api/moderation/listings/{id}/approve", new { submittedAt = current });
        Assert.Equal("approved", Prop(await fresh.OkAsync(), "moderation"));
    }

    [Fact]
    public async Task A_client_that_sends_no_version_still_cannot_approve_content_the_reviewer_did_not_see()
    {
        // Yayındaki uygulama submittedAt göndermez: sunucu yetkilinin son açtığı sürümü hatırlar.
        var (owner, id, moderator) = await factory.ReadyAsync();
        using var opened = await moderator.Client.GetAsync($"/api/listings/{id}");
        Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
        factory.Clock.Advance(TimeSpan.FromMinutes(7));
        await factory.ModifyAsync(id, l => { l.Title = "Sonradan değişen başlık"; l.SubmittedAt = factory.Clock.GetUtcNow(); });

        using var stale = await moderator.Client.ApproveAsync(id);
        await stale.AssertErrorAsync(HttpStatusCode.Conflict, ErrorCodes.Conflict);
        using var staleReject = await moderator.Client.RejectAsync(id, "Eksik bilgi var");
        await staleReject.AssertErrorAsync(HttpStatusCode.Conflict, ErrorCodes.Conflict);
        Assert.Equal(ModerationStatus.Pending, (await factory.ReadListingAsync(id)).Moderation);
        Assert.Empty(await factory.NotificationsOfAsync(owner.UserId));

        // Yeni sürümü açtıktan sonra karar verebilir; karar kaydı siler.
        using var reopened = await moderator.Client.GetAsync($"/api/listings/{id}");
        Assert.Equal(HttpStatusCode.OK, reopened.StatusCode);
        using var fresh = await moderator.Client.ApproveAsync(id);
        Assert.Equal("approved", Prop(await fresh.OkAsync(), "moderation"));
        Assert.Equal(0, await factory.WithDbAsync(db => db.ReviewSightings.CountAsync(s => s.ListingId == id)));
    }

    [Fact]
    public async Task Rejection_also_checks_the_version_the_reviewer_saw()
    {
        var (owner, id, moderator) = await factory.ReadyAsync();
        var seen = (await factory.ReadListingAsync(id)).SubmittedAt - TimeSpan.FromMinutes(1);

        using var stale = await moderator.Client.PostJsonAsync($"/api/moderation/listings/{id}/reject", new { reason = "Eksik bilgi var", submittedAt = seen });

        await stale.AssertErrorAsync(HttpStatusCode.Conflict, ErrorCodes.Conflict);
        Assert.Equal(ModerationStatus.Pending, (await factory.ReadListingAsync(id)).Moderation);
        Assert.Empty(await factory.NotificationsOfAsync(owner.UserId));
    }

    // ---- Red -----------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Rejecting_trims_the_reason_hides_the_listing_and_lets_the_owner_resubmit()
    {
        await factory.ClearListingsAsync();
        var owner = await factory.CompanyAsync();
        var moderator = await factory.ModeratorAsync();
        var body = ListingTestSupport.Request(ListingType.DriverWanted);
        var created = await owner.Client.CreateOkAsync(body);
        var id = created.IdOf();
        var submittedAt = created.GetProperty("submittedAt").GetDateTimeOffset();
        factory.Clock.Advance(TimeSpan.FromHours(1));
        var now = factory.Clock.GetUtcNow();

        using var response = await moderator.Client.RejectAsync(id, "  Telefon numarası içeriyor  ");

        var rejected = await response.OkAsync();
        Assert.Equal("rejected", Prop(rejected, "moderation"));
        Assert.Equal("Telefon numarası içeriyor", Prop(rejected, "rejectionReason"));
        Assert.Equal(now, rejected.GetProperty("reviewedAt").GetDateTimeOffset());
        Assert.Equal("Zeynep A.", Prop(rejected, "reviewedByName"));
        Assert.Equal(submittedAt, rejected.GetProperty("submittedAt").GetDateTimeOffset());
        Assert.Equal("published", Prop(rejected, "status"));
        Assert.Equal((await factory.ReadListingAsync(id)).ReviewedById, moderator.UserId);

        // Hiçbir genel listede ve doğrudan adreste görünmez; sahibi sebebi görür.
        Assert.DoesNotContain(id, await factory.Anonymous().GetIdsAsync("/api/listings"));
        using (var hidden = await factory.Anonymous().GetAsync($"/api/listings/{id}"))
        {
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        }

        var mine = await owner.Client.GetOkAsync("/api/listings/mine");
        var own = Assert.Single(mine.EnumerateArray(), l => l.IdOf() == id);
        Assert.Equal("Telefon numarası içeriyor", Prop(own, "rejectionReason"));
        using (var queue = await moderator.Client.GetAsync("/api/moderation/listings"))
        {
            Assert.DoesNotContain(id, Ids(await queue.OkAsync()));
        }

        // Sahibi düzenleyip yeniden gönderince yeniden onay bekler ve kuyruğa döner; eski karar bilgisi silinir.
        factory.Clock.Advance(TimeSpan.FromHours(2));
        body["description"] = "Düzeltilmiş açıklama";
        var resubmitted = await (await owner.Client.PutJsonAsync($"/api/listings/{id}", body)).OkAsync();
        Assert.Equal("pending", Prop(resubmitted, "moderation"));
        Assert.Equal(JsonValueKind.Null, resubmitted.GetProperty("rejectionReason").ValueKind);
        using (var queue = await moderator.Client.GetAsync("/api/moderation/listings"))
        {
            Assert.Contains(id, Ids(await queue.OkAsync()));
        }

        // ...ve yeniden karar verilebilir.
        using var approval = await moderator.Client.ApproveAsync(id);
        Assert.Equal("approved", Prop(await approval.OkAsync(), "moderation"));
    }

    [Theory]
    [InlineData("abcd", false)]           // 4
    [InlineData("abcde", true)]           // 5
    [InlineData("  abcde  ", true)]       // boşluklar sayılmaz: 5
    [InlineData("    abcd    ", false)]   // boşluklar sayılmaz: 4
    [InlineData("     ", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("Telefon numarası içeriyor", true)]
    [InlineData("5 gün içinde düzeltin lütfen", true)]
    [InlineData("Numara 0532 123 45 67 yazılmış", false)]
    [InlineData("sıfır beş üç iki bir iki üç dört beş altı yedi", false)]
    public async Task The_reason_is_trimmed_and_must_be_5_to_300_characters_without_a_phone_number(string? reason, bool accepted)
    {
        var (owner, id, moderator) = await factory.ReadyAsync();

        using var response = await moderator.Client.RejectAsync(id, reason);

        var stored = await factory.ReadListingAsync(id);
        if (accepted)
        {
            var rejected = await response.OkAsync();
            Assert.Equal(reason!.Trim(), Prop(rejected, "rejectionReason"));
            Assert.Equal(ModerationStatus.Rejected, stored.Moderation);
        }
        else
        {
            await response.AssertErrorAsync(HttpStatusCode.BadRequest, ErrorCodes.InvalidReason);
            Assert.Equal(ModerationStatus.Pending, stored.Moderation);
            Assert.Empty(await factory.NotificationsOfAsync(owner.UserId));
        }
    }

    [Theory]
    [InlineData(300, true)]
    [InlineData(301, false)]
    public async Task The_upper_bound_is_300_characters(int length, bool accepted)
    {
        var (_, id, moderator) = await factory.ReadyAsync();

        using var response = await moderator.Client.RejectAsync(id, new string('a', length));

        if (accepted)
        {
            Assert.Equal(300, Prop(await response.OkAsync(), "rejectionReason").Length);
        }
        else
        {
            await response.AssertErrorAsync(HttpStatusCode.BadRequest, ErrorCodes.InvalidReason);
        }
    }

    [Fact]
    public async Task The_limit_is_measured_after_normalisation_so_a_reason_cannot_outgrow_the_300_character_column()
    {
        var (owner, id, moderator) = await factory.ReadyAsync();

        // 151 x U+0958 normalleşince 302 karakter olur (sütun 300): eskiden veritabanı 22001 verir, istek 500 olurdu.
        using var response = await moderator.Client.RejectAsync(id, new string('क़', 151));

        await response.AssertErrorAsync(HttpStatusCode.BadRequest, ErrorCodes.InvalidReason);
        Assert.Equal(ModerationStatus.Pending, (await factory.ReadListingAsync(id)).Moderation);
        Assert.Empty(await factory.NotificationsOfAsync(owner.UserId));
    }

    [Fact]
    public async Task A_nul_character_in_the_reason_is_a_400_not_a_server_error()
    {
        var (_, id, moderator) = await factory.ReadyAsync();

        using var response = await moderator.Client.RejectAsync(id, "Eksik bilgi\0 var");

        await response.AssertErrorAsync(HttpStatusCode.BadRequest, ErrorCodes.ValidationError);
        Assert.Equal(ModerationStatus.Pending, (await factory.ReadListingAsync(id)).Moderation);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("""{"reason":null}""")]
    public async Task A_missing_reason_is_invalid_reason_not_a_server_error(string body)
    {
        var (_, id, moderator) = await factory.ReadyAsync();

        using var response = await moderator.Client.PostRawAsync($"/api/moderation/listings/{id}/reject", body);

        await response.AssertErrorAsync(HttpStatusCode.BadRequest, ErrorCodes.InvalidReason);
    }

    [Fact]
    public async Task An_invalid_reason_wins_over_a_wrong_state_like_the_client_mock()
    {
        var (_, id, moderator) = await factory.ReadyAsync();
        (await moderator.Client.ApproveAsync(id)).Dispose();

        using var response = await moderator.Client.RejectAsync(id, "abc");

        await response.AssertErrorAsync(HttpStatusCode.BadRequest, ErrorCodes.InvalidReason);
    }

    // ---- Kısıtlar ------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_moderator_cannot_decide_on_their_own_listing_and_nothing_is_written()
    {
        var moderator = await factory.ModeratorAsync();
        var id = await factory.PendingListingAsync(moderator.UserId);

        using var approve = await moderator.Client.ApproveAsync(id);
        await approve.AssertErrorAsync(HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        using var reject = await moderator.Client.RejectAsync(id, "Kendi ilanım ama reddedeyim");
        await reject.AssertErrorAsync(HttpStatusCode.Forbidden, ErrorCodes.Forbidden);

        Assert.Equal(ModerationStatus.Pending, (await factory.ReadListingAsync(id)).Moderation);
        Assert.Empty(await factory.NotificationsOfAsync(moderator.UserId));
        Assert.Empty(await factory.AuditOfAsync(id));
    }

    [Fact]
    public async Task An_admin_cannot_decide_on_their_own_pending_listing_either_but_another_staff_member_can()
    {
        var admin = await factory.AdminAsync();
        var moderator = await factory.ModeratorAsync();
        var id = await factory.PendingListingAsync(admin.UserId);

        using var own = await admin.Client.ApproveAsync(id);
        await own.AssertErrorAsync(HttpStatusCode.Forbidden, ErrorCodes.Forbidden);

        using var other = await moderator.Client.ApproveAsync(id);
        Assert.Equal("approved", Prop(await other.OkAsync(), "moderation"));
    }

    [Fact]
    public async Task A_listing_can_be_decided_only_once_afterwards_it_is_409_invalid_state()
    {
        var (owner, id, moderator) = await factory.ReadyAsync();
        (await moderator.Client.ApproveAsync(id)).Dispose();

        using var again = await moderator.Client.ApproveAsync(id);
        await again.AssertErrorAsync(HttpStatusCode.Conflict, ErrorCodes.InvalidState);
        using var reject = await moderator.Client.RejectAsync(id, "Artık reddedemezsiniz");
        await reject.AssertErrorAsync(HttpStatusCode.Conflict, ErrorCodes.InvalidState);

        // Yalnızca ilk kararın bildirimi ve denetim kaydı var.
        Assert.Single(await factory.NotificationsOfAsync(owner.UserId));
        Assert.Single(await factory.AuditOfAsync(id));
        Assert.Equal(ModerationStatus.Approved, (await factory.ReadListingAsync(id)).Moderation);
    }

    [Fact]
    public async Task A_rejected_listing_cannot_be_approved_until_the_owner_resubmits()
    {
        var (_, id, moderator) = await factory.ReadyAsync();
        (await moderator.Client.RejectAsync(id, "Eksik bilgi var")).Dispose();

        using var approve = await moderator.Client.ApproveAsync(id);
        await approve.AssertErrorAsync(HttpStatusCode.Conflict, ErrorCodes.InvalidState);
        using var reject = await moderator.Client.RejectAsync(id, "Yine eksik bilgi var");
        await reject.AssertErrorAsync(HttpStatusCode.Conflict, ErrorCodes.InvalidState);
    }

    [Fact]
    public async Task An_unknown_listing_is_404_for_both_decisions()
    {
        var moderator = await factory.ModeratorAsync();
        var unknown = Guid.CreateVersion7();

        using var approve = await moderator.Client.ApproveAsync(unknown);
        await approve.AssertErrorAsync(HttpStatusCode.NotFound, ErrorCodes.NotFound);
        using var reject = await moderator.Client.RejectAsync(unknown, "Eksik bilgi var");
        await reject.AssertErrorAsync(HttpStatusCode.NotFound, ErrorCodes.NotFound);
    }

    [Fact]
    public async Task The_owner_cannot_approve_through_the_moderation_endpoints_and_a_demoted_moderator_loses_access_at_once()
    {
        var (owner, id, moderator) = await factory.ReadyAsync();

        using var asOwner = await owner.Client.ApproveAsync(id);
        await asOwner.AssertErrorAsync(HttpStatusCode.Forbidden, ErrorCodes.Forbidden);

        // Rol veritabanından okunur: yetki alındığı anda aynı oturum anahtarı artık karar veremez.
        await factory.WithDbAsync(db => db.Users.Where(u => u.Id == moderator.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.StaffRole, StaffRole.None)));
        using var demoted = await moderator.Client.ApproveAsync(id);
        await demoted.AssertErrorAsync(HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        Assert.Equal(ModerationStatus.Pending, (await factory.ReadListingAsync(id)).Moderation);
    }

    // ---- Bildirim ve denetim -------------------------------------------------------------------------------------------

    [Fact]
    public async Task Approval_notifies_only_the_owner_with_the_readme_text_in_the_same_transaction()
    {
        var owner = await factory.CompanyAsync();
        var other = await factory.ActorAsync(UserRole.Driver);
        var moderator = await factory.ModeratorAsync();
        var id = await factory.PendingListingAsync(owner.UserId);
        var title = (await factory.ReadListingAsync(id)).Title;
        factory.Clock.Advance(TimeSpan.FromMinutes(30));

        (await moderator.Client.ApproveAsync(id)).Dispose();

        var notification = Assert.Single(await factory.NotificationsOfAsync(owner.UserId));
        Assert.Equal(NotificationType.ListingApproved, notification.Type);
        Assert.Equal("İlanınız onaylandı", notification.Title);
        Assert.Equal($"“{title}” ilanınız yayına alındı. 14 gün görünecek.", notification.Body);
        Assert.Equal(id, notification.ListingId);
        Assert.False(notification.IsRead);
        Assert.Equal(factory.Clock.GetUtcNow(), notification.CreatedAt);
        Assert.Empty(await factory.NotificationsOfAsync(other.UserId));
        Assert.Empty(await factory.NotificationsOfAsync(moderator.UserId));

        // Sahibi uygulamada görür.
        var list = await (await owner.Client.GetAsync("/api/notifications")).OkAsync();
        var item = Assert.Single(list.EnumerateArray());
        Assert.Equal("listingApproved", Prop(item, "type"));
        Assert.Equal(id.ToString(), Prop(item, "listingId"));
    }

    [Fact]
    public async Task Rejection_notifies_the_owner_with_the_reason()
    {
        var (owner, id, moderator) = await factory.ReadyAsync();
        var title = (await factory.ReadListingAsync(id)).Title;

        (await moderator.Client.RejectAsync(id, "  Açıklama yanıltıcı  ")).Dispose();

        var notification = Assert.Single(await factory.NotificationsOfAsync(owner.UserId));
        Assert.Equal(NotificationType.ListingRejected, notification.Type);
        Assert.Equal("İlanınız onaylanmadı", notification.Title);
        Assert.Equal($"“{title}” ilanınız onaylanmadı. Sebep: Açıklama yanıltıcı", notification.Body);
        Assert.Equal(id, notification.ListingId);
    }

    [Fact]
    public async Task Every_decision_is_audited_with_who_what_which_listing_and_the_reason_but_no_personal_data()
    {
        var (owner, approvedId, moderator) = await factory.ReadyAsync();
        var rejectedId = await factory.PendingListingAsync(owner.UserId);
        var now = factory.Clock.GetUtcNow();

        (await moderator.Client.ApproveAsync(approvedId)).Dispose();
        (await moderator.Client.RejectAsync(rejectedId, "Eksik bilgi var")).Dispose();

        var approve = Assert.Single(await factory.AuditOfAsync(approvedId));
        Assert.Equal("listing.approve", approve.Action);
        Assert.Equal("listing", approve.TargetType);
        Assert.Equal(moderator.UserId, approve.ActorId);
        Assert.Equal(now, approve.At);
        var reject = Assert.Single(await factory.AuditOfAsync(rejectedId));
        Assert.Equal("listing.reject", reject.Action);
        Assert.Equal(moderator.UserId, reject.ActorId);
        using var detail = JsonDocument.Parse(reject.Detail!);
        Assert.Equal("Eksik bilgi var", detail.RootElement.GetProperty("reason").GetString());
        Assert.Equal(owner.UserId.ToString(), detail.RootElement.GetProperty("ownerId").GetString());

        foreach (var entry in new[] { approve, reject })
        {
            Assert.DoesNotContain(await factory.PhoneOfAsync(owner.UserId), entry.Detail ?? "");
            Assert.DoesNotContain(await factory.PhoneOfAsync(moderator.UserId), entry.Detail ?? "");
        }
    }

    [Fact]
    public async Task A_failed_decision_leaves_no_notification_and_no_audit_entry()
    {
        var (owner, id, moderator) = await factory.ReadyAsync();

        using var response = await moderator.Client.RejectAsync(id, "abc");   // geçersiz sebep

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await factory.NotificationsOfAsync(owner.UserId));
        Assert.Empty(await factory.AuditOfAsync(id));
    }

    [Fact]
    public async Task Decision_responses_and_the_count_use_the_documented_json_shapes()
    {
        var (_, id, moderator) = await factory.ReadyAsync();

        var count = await (await moderator.Client.GetAsync("/api/moderation/count")).OkAsync();
        Assert.Equal(["count"], count.EnumerateObject().Select(p => p.Name).ToArray());

        var approved = await (await moderator.Client.ApproveAsync(id)).OkAsync();
        var detail = await moderator.Client.GetOkAsync($"/api/listings/{id}");
        Assert.Equal(detail.EnumerateObject().Select(p => p.Name), approved.EnumerateObject().Select(p => p.Name));
        Assert.DoesNotContain("phone", approved.EnumerateObject().Select(p => p.Name));
    }
}
