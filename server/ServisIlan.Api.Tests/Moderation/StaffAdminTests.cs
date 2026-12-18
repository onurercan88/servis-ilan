using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Auth;
using ServisIlan.Api.Tests.Infrastructure;
using ServisIlan.Api.Tests.Listings;

namespace ServisIlan.Api.Tests.Moderation;

/// <summary>Yönetici uçları: yetkili listesi, kullanıcı arama, moderatör yetkisi verme/alma (README "Gerçek API'ye geçiş").</summary>
public class StaffAdminTests(ModerationApiFactory factory) : IClassFixture<ModerationApiFactory>
{
    private static string Prop(JsonElement element, string name) => element.GetProperty(name).GetString()!;

    private static List<string> Names(JsonElement array) => array.EnumerateArray().Select(a => Prop(a.GetProperty("user"), "fullName")).ToList();

    private async Task<Guid> SeedAsync(string fullName, string? phone = null, UserRole role = UserRole.Driver, UserStatus status = UserStatus.Active, StaffRole staff = StaffRole.None) =>
        (await factory.SeedUserAsync(role, staff, status, phone, fullName)).UserId;

    private async Task<List<Guid>> SearchIdsAsync(HttpClient admin, string query)
    {
        using var response = await admin.GetAsync($"/api/admin/users?query={Uri.EscapeDataString(query)}");
        var body = await response.OkAsync();
        return body.EnumerateArray().Select(a => Guid.Parse(Prop(a.GetProperty("user"), "id"))).ToList();
    }

    // ---- Yetkili listesi -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Moderators_lists_admins_first_then_moderators_by_turkish_name_with_unmasked_phones()
    {
        await factory.ResetStaffAsync();
        var admin = await factory.AdminAsync("Yasemin Yönetici");
        var secondAdmin = await SeedAsync("Bora Yönetici", staff: StaffRole.Admin);
        var charlotte = await SeedAsync("Çağla Yıldız", staff: StaffRole.Moderator);
        var ahmet = await SeedAsync("Ahmet Kaya", staff: StaffRole.Moderator);
        var zeynep = await SeedAsync("Zeynep Arslan", staff: StaffRole.Moderator);
        var ismail = await SeedAsync("İsmail Demir", staff: StaffRole.Moderator);
        var blocked = await SeedAsync("Mehmet Engelli", status: UserStatus.Blocked, staff: StaffRole.Moderator);
        var deleted = await SeedAsync("Silinen Kişi", status: UserStatus.Deleted, staff: StaffRole.Moderator);
        await SeedAsync("Sıradan Kullanıcı");

        using var response = await admin.Client.GetAsync("/api/admin/moderators");

        var list = await response.OkAsync();
        var ids = list.EnumerateArray().Select(u => Guid.Parse(Prop(u, "id"))).ToList();
        // Yöneticiler önce (ada göre), sonra moderatörler Türkçe sırayla (a < ç < i < m < z; "İsmail" i ile sıralanır).
        Assert.Equal([secondAdmin, admin.UserId, ahmet, charlotte, ismail, blocked, zeynep], ids);
        Assert.DoesNotContain(deleted, ids);

        var first = list[0];
        Assert.Equal(
            ["id", "role", "fullName", "phone", "province", "district", "photoUrl", "createdAt", "staffRole"],
            first.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal("admin", Prop(first, "staffRole"));
        Assert.Equal("moderator", Prop(list[2], "staffRole"));
        foreach (var user in list.EnumerateArray())
        {
            // Telefon maskesiz: 10 hane.
            Assert.Matches("^5[0-9]{9}$", Prop(user, "phone"));
        }
    }

    // ---- Kullanıcı arama -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Search_finds_a_user_by_phone_in_every_common_spelling_and_by_a_fragment()
    {
        var admin = await factory.AdminAsync();
        var target = await SeedAsync("Telefonla Bulunan", phone: "5321110001");
        await SeedAsync("Başka Kişi", phone: "5329990002");

        foreach (var query in new[] { "5321110001", "05321110001", "0 532 111 00 01", "+90 532 111 00 01", "+905321110001", "905321110001", "0090 532 111 00 01", "(0532) 111-00-01" })
        {
            Assert.Contains(target, await SearchIdsAsync(admin.Client, query));
        }

        // Parça: baştan, ortadan, sondan; başında 0 ve +90 olan kısa parçalar da.
        foreach (var query in new[] { "532111", "11100", "1110001", "0532 111", "+90 532 1" })
        {
            var ids = await SearchIdsAsync(admin.Client, query);
            Assert.Contains(target, ids);
        }

        Assert.DoesNotContain(target, await SearchIdsAsync(admin.Client, "532999"));
        Assert.Empty(await SearchIdsAsync(admin.Client, "5321110099"));
    }

    [Fact]
    public async Task Search_finds_by_name_or_company_name_ignoring_case_and_turkish_letters()
    {
        var admin = await factory.AdminAsync();
        var sebnem = await SeedAsync("Şebnem Öztürk");
        var ismail = await SeedAsync("İsmail IŞIK");
        var companyId = (await factory.CompanyAsync("Yıldız Turizm Ltd.", "Ayşe Çelik")).UserId;

        // Büyük/küçük harf ve aksan duyarsız, parça eşleşmesi.
        foreach (var query in new[] { "şebnem", "SEBNEM", "ŞEBNEM", "ebnem ozt", "öztürk", "OZTURK" })
        {
            Assert.Contains(sebnem, await SearchIdsAsync(admin.Client, query));
        }

        // "İ" ve "I" Türkçe kurala göre: İsmail IŞIK -> "ismail isik".
        foreach (var query in new[] { "ismail", "İSMAİL", "ısmaıl", "isik", "IŞIK", "ismail isik" })
        {
            Assert.Contains(ismail, await SearchIdsAsync(admin.Client, query));
        }

        // Firma hesabı firma adıyla ya da yetkili adıyla bulunur.
        foreach (var query in new[] { "yildiz turizm", "YILDIZ", "ltd", "ayse celik", "AYŞE" })
        {
            Assert.Contains(companyId, await SearchIdsAsync(admin.Client, query));
        }

        Assert.DoesNotContain(sebnem, await SearchIdsAsync(admin.Client, "ismail"));
        Assert.DoesNotContain(ismail, await SearchIdsAsync(admin.Client, "sebnem"));
    }

    [Fact]
    public async Task Search_results_are_complete_accounts_with_staff_roles_visible()
    {
        var admin = await factory.AdminAsync();
        var company = await factory.CompanyAsync("Gösterge Servis", "Ayşe Yıldız");
        await factory.WithDbAsync(db => db.Users.Where(u => u.Id == company.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.StaffRole, StaffRole.Moderator)));
        var otherAdmin = await SeedAsync("Gösterge Yönetici", staff: StaffRole.Admin);

        using var response = await admin.Client.GetAsync("/api/admin/users?query=g%C3%B6sterge");

        var body = await response.OkAsync();
        var byId = body.EnumerateArray().ToDictionary(a => Guid.Parse(Prop(a.GetProperty("user"), "id")));
        var companyAccount = byId[company.UserId];
        Assert.Equal(["user", "company", "driver", "hostess"], companyAccount.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal("moderator", Prop(companyAccount.GetProperty("user"), "staffRole"));
        Assert.Equal("Gösterge Servis", Prop(companyAccount.GetProperty("company"), "name"));
        // Ad aramasında telefon maskelidir (tam numara yalnızca 10 haneli numara aramasında açılır).
        Assert.Matches(@"^5\*\* \*\*\* \*\* [0-9]{2}$", Prop(companyAccount.GetProperty("user"), "phone"));
        Assert.Equal("admin", Prop(byId[otherAdmin].GetProperty("user"), "staffRole"));
    }

    [Fact]
    public async Task Search_returns_at_most_twenty_and_skips_blocked_and_deleted_accounts()
    {
        var admin = await factory.AdminAsync();
        for (var i = 0; i < 25; i++)
        {
            await SeedAsync($"Kalabalık Kişi {i:D2}");
        }

        var blocked = await SeedAsync("Kalabalık Engelli", status: UserStatus.Blocked);
        var deleted = await SeedAsync("Kalabalık Silinmiş", status: UserStatus.Deleted);

        var ids = await SearchIdsAsync(admin.Client, "kalabalik");

        Assert.Equal(20, ids.Count);
        Assert.DoesNotContain(blocked, ids);
        Assert.DoesNotContain(deleted, ids);
    }

    [Fact]
    public async Task Wildcard_characters_are_searched_as_plain_text()
    {
        var admin = await factory.AdminAsync();
        var percent = await SeedAsync("Joker 100% Kişi");
        var underscore = await SeedAsync("Joker a_b Kişi");
        var plainAxb = await SeedAsync("Joker aXb Kişi");
        var slash = await SeedAsync(@"Joker a\b Kişi");
        var plainAb = await SeedAsync("Joker ab Kişi");

        Assert.Equal([percent], await SearchIdsAsync(admin.Client, "100% kişi"));
        // "%" her şeyle eşleşmez: "joker %i" yalnızca gerçekten '%' içereni arar.
        Assert.Empty(await SearchIdsAsync(admin.Client, "joker %i"));
        Assert.Equal([underscore], await SearchIdsAsync(admin.Client, "a_b"));
        Assert.DoesNotContain(plainAxb, await SearchIdsAsync(admin.Client, "a_b"));
        Assert.Equal([slash], await SearchIdsAsync(admin.Client, @"a\b"));
        Assert.DoesNotContain(plainAb, await SearchIdsAsync(admin.Client, @"a\b"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("%")]
    [InlineData("___")]
    [InlineData("+")]
    [InlineData("--")]
    public async Task Empty_or_symbol_only_queries_return_an_empty_list(string query)
    {
        var admin = await factory.AdminAsync();

        Assert.Empty(await SearchIdsAsync(admin.Client, query));
    }

    [Fact]
    public async Task A_missing_query_returns_an_empty_list_and_a_too_long_query_is_400()
    {
        var admin = await factory.AdminAsync();

        using var missing = await admin.Client.GetAsync("/api/admin/users");
        Assert.Empty((await missing.OkAsync()).EnumerateArray());

        using var tooLong = await admin.Client.GetAsync("/api/admin/users?query=" + new string('a', 101));
        await tooLong.AssertErrorAsync(HttpStatusCode.BadRequest, ErrorCodes.ValidationError);
        using var longest = await admin.Client.GetAsync("/api/admin/users?query=" + new string('a', 100));
        Assert.Equal(HttpStatusCode.OK, longest.StatusCode);
    }

    // ---- Arama: telefon maskesi ve denetim kaydı ------------------------------------------------------------------------

    private static async Task<Dictionary<Guid, string>> SearchPhonesAsync(HttpClient admin, string query)
    {
        using var response = await admin.GetAsync($"/api/admin/users?query={Uri.EscapeDataString(query)}");
        var body = await response.OkAsync();
        return body.EnumerateArray().ToDictionary(a => Guid.Parse(Prop(a.GetProperty("user"), "id")), a => Prop(a.GetProperty("user"), "phone"));
    }

    private Task<List<AuditLog>> SearchAuditsOfAsync(Guid adminId) =>
        factory.WithDbAsync(db => db.AuditLogs.AsNoTracking()
            .Where(a => a.ActorId == adminId && a.Action == "admin.user_search").OrderBy(a => a.At).ThenBy(a => a.Id).ToListAsync());

    [Fact]
    public async Task Search_by_name_or_by_a_phone_fragment_returns_masked_phones()
    {
        var admin = await factory.AdminAsync();
        var target = await SeedAsync("Maskeli Hedef", phone: "5321110067");

        foreach (var query in new[] { "maskeli hedef", "MASKELİ", "532111", "0532 111", "1110067", "321110067" })
        {
            var phones = await SearchPhonesAsync(admin.Client, query);
            Assert.Equal("5** *** ** 67", phones[target]);
        }
    }

    [Theory]
    [InlineData("5324440001", "5324440001")]
    [InlineData("5324440002", "05324440002")]
    [InlineData("5324440003", "0 532 444 00 03")]
    [InlineData("5324440004", "+90 532 444 00 04")]
    [InlineData("5324440005", "905324440005")]
    [InlineData("5324440006", "0090 532 444 00 06")]
    public async Task Search_returns_the_phone_unmasked_only_when_the_query_is_one_full_ten_digit_number(string phone, string query)
    {
        var admin = await factory.AdminAsync();
        var target = await SeedAsync("Tam Numara Hedefi", phone: phone);

        var phones = await SearchPhonesAsync(admin.Client, query);

        Assert.Equal(phone, phones[target]);
    }

    [Fact]
    public async Task A_nine_digit_phone_query_that_matches_the_number_is_still_masked()
    {
        var admin = await factory.AdminAsync();
        var target = await SeedAsync("Dokuz Haneli Parça", phone: "5322220098");

        var phones = await SearchPhonesAsync(admin.Client, "532222009");

        Assert.Equal("5** *** ** 98", phones[target]);
    }

    [Fact]
    public async Task Every_real_search_is_audited_with_length_and_count_but_never_the_query_text()
    {
        var admin = await factory.AdminAsync();
        var target = await SeedAsync("Denetimli Kişi", phone: "5323330044");

        await SearchIdsAsync(admin.Client, "Denetimli Kişi");
        await SearchIdsAsync(admin.Client, "5323330044");
        await SearchIdsAsync(admin.Client, "bu isimde kimse yok");

        var audits = await SearchAuditsOfAsync(admin.UserId);
        Assert.Equal(3, audits.Count);
        Assert.All(audits, a =>
        {
            Assert.Equal("user", a.TargetType);
            Assert.Null(a.TargetId);
            Assert.Equal(admin.UserId, a.ActorId);
            Assert.Equal(factory.Clock.GetUtcNow(), a.At);
        });

        var details = audits.Select(a => JsonDocument.Parse(a.Detail!).RootElement).ToList();
        Assert.Equal([14, 10, 19], details.Select(d => d.GetProperty("queryLength").GetInt32()).ToArray());
        Assert.Equal([1, 1, 0], details.Select(d => d.GetProperty("resultCount").GetInt32()).ToArray());
        // Yalnızca bu iki alan vardır; sorgu metni, aranan kişinin adı ve telefonu hiçbir biçimde yazılmaz.
        Assert.All(details, d => Assert.Equal(["queryLength", "resultCount"], d.EnumerateObject().Select(p => p.Name).ToArray()));
        var all = string.Join('|', audits.Select(a => a.Detail));
        Assert.DoesNotContain("Denetimli", all, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("5323330044", all);
        Assert.DoesNotContain("yok", all, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Empty_symbol_only_and_too_long_queries_leave_no_search_audit()
    {
        var admin = await factory.AdminAsync();

        await SearchIdsAsync(admin.Client, "");
        await SearchIdsAsync(admin.Client, "%");
        await SearchIdsAsync(admin.Client, "--");
        using var tooLong = await admin.Client.GetAsync("/api/admin/users?query=" + new string('a', 101));
        await tooLong.AssertErrorAsync(HttpStatusCode.BadRequest, ErrorCodes.ValidationError);

        Assert.Empty(await SearchAuditsOfAsync(admin.UserId));
    }

    // ---- Moderatör yetkisi ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Granting_moderator_returns_the_updated_user_notifies_and_audits_without_personal_data()
    {
        var admin = await factory.AdminAsync();
        var target = await factory.ActorAsync(UserRole.Driver, fullName: "Yeni Moderatör");
        var phone = await factory.PhoneOfAsync(target.UserId);

        using var response = await admin.Client.PutJsonAsync($"/api/admin/users/{target.UserId}/moderator", new { enabled = true });

        var user = await response.OkAsync();
        Assert.Equal(target.Id, Prop(user, "id"));
        Assert.Equal("moderator", Prop(user, "staffRole"));
        Assert.Equal(phone, Prop(user, "phone"));
        Assert.Equal(StaffRole.Moderator, await factory.WithDbAsync(db => db.Users.Where(u => u.Id == target.UserId).Select(u => u.StaffRole).SingleAsync()));

        var notification = Assert.Single(await factory.NotificationsOfAsync(target.UserId));
        Assert.Equal(NotificationType.StaffRoleChanged, notification.Type);
        Assert.Equal("Moderatör yetkisi verildi", notification.Title);
        Assert.Equal("Artık bekleyen ilanları onaylayabilir ya da reddedebilirsiniz. Hesabım ekranında Yönetim bölümü açıldı.", notification.Body);
        Assert.Null(notification.ListingId);
        Assert.False(notification.IsRead);

        var audit = Assert.Single(await factory.AuditOfAsync(target.UserId));
        Assert.Equal("user.staff_role_changed", audit.Action);
        Assert.Equal("user", audit.TargetType);
        Assert.Equal(admin.UserId, audit.ActorId);
        Assert.Equal(factory.Clock.GetUtcNow(), audit.At);
        using var detail = JsonDocument.Parse(audit.Detail!);
        Assert.Equal("none", Prop(detail.RootElement, "from"));
        Assert.Equal("moderator", Prop(detail.RootElement, "to"));
        Assert.DoesNotContain(phone, audit.Detail!);
        Assert.DoesNotContain("Yeni Moderatör", audit.Detail!);
    }

    [Fact]
    public async Task Revoking_moderator_notifies_with_the_readme_text()
    {
        var admin = await factory.AdminAsync();
        var target = await factory.ModeratorAsync("Eski Moderatör");

        using var response = await admin.Client.PutJsonAsync($"/api/admin/users/{target.UserId}/moderator", new { enabled = false });

        Assert.Equal("none", Prop(await response.OkAsync(), "staffRole"));
        var notification = Assert.Single(await factory.NotificationsOfAsync(target.UserId));
        Assert.Equal(NotificationType.StaffRoleChanged, notification.Type);
        Assert.Equal("Moderatör yetkiniz kaldırıldı", notification.Title);
        Assert.Equal("Hesabınızdaki moderatör yetkisi bir yönetici tarafından kaldırıldı.", notification.Body);
        var audit = Assert.Single(await factory.AuditOfAsync(target.UserId));
        using var detail = JsonDocument.Parse(audit.Detail!);
        Assert.Equal("moderator", Prop(detail.RootElement, "from"));
        Assert.Equal("none", Prop(detail.RootElement, "to"));
    }

    [Fact]
    public async Task Repeating_the_same_change_does_nothing_no_second_notification_no_second_audit_entry()
    {
        var admin = await factory.AdminAsync();
        var target = await factory.ActorAsync(UserRole.Hostess);
        var url = $"/api/admin/users/{target.UserId}/moderator";

        // Zaten yetkisiz birini yetkisiz yapmak da bir şey yapmaz.
        using var noop = await admin.Client.PutJsonAsync(url, new { enabled = false });
        Assert.Equal("none", Prop(await noop.OkAsync(), "staffRole"));
        Assert.Empty(await factory.NotificationsOfAsync(target.UserId));
        Assert.Empty(await factory.AuditOfAsync(target.UserId));

        (await admin.Client.PutJsonAsync(url, new { enabled = true })).Dispose();
        using var again = await admin.Client.PutJsonAsync(url, new { enabled = true });
        Assert.Equal("moderator", Prop(await again.OkAsync(), "staffRole"));
        Assert.Single(await factory.NotificationsOfAsync(target.UserId));
        Assert.Single(await factory.AuditOfAsync(target.UserId));

        (await admin.Client.PutJsonAsync(url, new { enabled = false })).Dispose();
        using var revokedAgain = await admin.Client.PutJsonAsync(url, new { enabled = false });
        Assert.Equal("none", Prop(await revokedAgain.OkAsync(), "staffRole"));
        Assert.Equal(2, (await factory.NotificationsOfAsync(target.UserId)).Count);
        Assert.Equal(2, (await factory.AuditOfAsync(target.UserId)).Count);
    }

    [Fact]
    public async Task The_no_change_answers_of_the_moderator_and_blocked_endpoints_mask_the_phone_and_leave_no_audit_or_notification()
    {
        var admin = await factory.AdminAsync();
        var plain = await SeedAsync("Düz Kullanıcı", phone: "5324440067");
        var moderator = await SeedAsync("Zaten Moderatör", phone: "5324440068", staff: StaffRole.Moderator);
        var blockedUser = await SeedAsync("Zaten Engelli", phone: "5324440069", status: UserStatus.Blocked);

        // Değişiklik yok: denetim kaydı ve bildirim yok, bu yüzden bu yanıtlar telefon okumanın denetimsiz yolu OLMAMALI (arama maskesini boşa çıkarırdı).
        async Task<JsonElement> NoChangeAsync(string url, Guid id, bool enabled)
        {
            using var response = await admin.Client.PutJsonAsync($"/api/admin/users/{id}/{url}", new { enabled });
            return await response.OkAsync();
        }

        var cases = new (JsonElement Answer, string Masked, string Raw)[]
        {
            (await NoChangeAsync("moderator", plain, false), "5** *** ** 67", "5324440067"),
            (await NoChangeAsync("blocked", plain, false), "5** *** ** 67", "5324440067"),
            (await NoChangeAsync("moderator", moderator, true), "5** *** ** 68", "5324440068"),
            (await NoChangeAsync("blocked", blockedUser, true), "5** *** ** 69", "5324440069"),
        };
        foreach (var (answer, masked, raw) in cases)
        {
            Assert.Equal(masked, Prop(answer, "phone"));
            Assert.DoesNotContain(raw, answer.GetRawText());
        }

        foreach (var id in new[] { plain, moderator, blockedUser })
        {
            Assert.Empty(await factory.AuditOfAsync(id));
            Assert.Empty(await factory.NotificationsOfAsync(id));
        }
    }

    [Fact]
    public async Task The_new_role_takes_effect_on_existing_sessions_immediately_and_so_does_the_revocation()
    {
        var admin = await factory.AdminAsync();
        var target = await factory.ActorAsync(UserRole.Driver);
        var url = $"/api/admin/users/{target.UserId}/moderator";

        using (var before = await target.Client.GetAsync("/api/moderation/count"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, before.StatusCode);
        }

        (await admin.Client.PutJsonAsync(url, new { enabled = true })).Dispose();
        // Aynı oturum anahtarı: yeniden giriş gerekmez.
        using var count = await target.Client.GetAsync("/api/moderation/count");
        Assert.Equal(HttpStatusCode.OK, count.StatusCode);
        var me = await target.Client.GetOkAsync("/api/users/me");
        Assert.Equal("moderator", Prop(me.GetProperty("user"), "staffRole"));
        using var adminOnly = await target.Client.GetAsync("/api/admin/moderators");
        Assert.Equal(HttpStatusCode.Forbidden, adminOnly.StatusCode);

        (await admin.Client.PutJsonAsync(url, new { enabled = false })).Dispose();
        using var denied = await target.Client.GetAsync("/api/moderation/count");
        await denied.AssertErrorAsync(HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        // Oturum geçerli kalır: yalnızca yetki gitti.
        using var stillSignedIn = await target.Client.GetAsync("/api/users/me");
        Assert.Equal(HttpStatusCode.OK, stillSignedIn.StatusCode);
    }

    [Fact]
    public async Task An_admin_account_cannot_be_changed_and_an_unknown_or_deleted_user_is_404()
    {
        var admin = await factory.AdminAsync();
        var otherAdmin = await SeedAsync("Başka Yönetici", staff: StaffRole.Admin);
        var deleted = await SeedAsync("Silinen", status: UserStatus.Deleted);

        foreach (var enabled in new[] { true, false })
        {
            using var onAdmin = await admin.Client.PutJsonAsync($"/api/admin/users/{otherAdmin}/moderator", new { enabled });
            await onAdmin.AssertErrorAsync(HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
            using var onSelf = await admin.Client.PutJsonAsync($"/api/admin/users/{admin.UserId}/moderator", new { enabled });
            await onSelf.AssertErrorAsync(HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        }

        Assert.Equal(StaffRole.Admin, await factory.WithDbAsync(db => db.Users.Where(u => u.Id == otherAdmin).Select(u => u.StaffRole).SingleAsync()));
        Assert.Empty(await factory.NotificationsOfAsync(otherAdmin));
        Assert.Empty(await factory.AuditOfAsync(otherAdmin));

        using var unknown = await admin.Client.PutJsonAsync($"/api/admin/users/{Guid.CreateVersion7()}/moderator", new { enabled = true });
        await unknown.AssertErrorAsync(HttpStatusCode.NotFound, ErrorCodes.NotFound);
        using var gone = await admin.Client.PutJsonAsync($"/api/admin/users/{deleted}/moderator", new { enabled = true });
        await gone.AssertErrorAsync(HttpStatusCode.NotFound, ErrorCodes.NotFound);
    }

    [Fact]
    public async Task A_blocked_account_cannot_be_promoted_but_a_blocked_moderator_can_be_demoted()
    {
        var admin = await factory.AdminAsync();
        var blockedUser = await SeedAsync("Engelli Kullanıcı", status: UserStatus.Blocked);
        var blockedModerator = await SeedAsync("Engelli Moderatör", status: UserStatus.Blocked, staff: StaffRole.Moderator);

        using var promote = await admin.Client.PutJsonAsync($"/api/admin/users/{blockedUser}/moderator", new { enabled = true });
        await promote.AssertErrorAsync(HttpStatusCode.Conflict, ErrorCodes.InvalidState);
        Assert.Empty(await factory.NotificationsOfAsync(blockedUser));

        using var demote = await admin.Client.PutJsonAsync($"/api/admin/users/{blockedModerator}/moderator", new { enabled = false });
        Assert.Equal("none", Prop(await demote.OkAsync(), "staffRole"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("""{"enabled":null}""")]
    [InlineData("""{"enabled":"yes"}""")]
    [InlineData("""{"enabled":1}""")]
    [InlineData("not json")]
    public async Task A_missing_or_invalid_enabled_flag_is_400_and_changes_nothing(string body)
    {
        var admin = await factory.AdminAsync();
        var target = await factory.ActorAsync(UserRole.Driver);

        using var response = await admin.Client.SendRawJsonAsync(HttpMethod.Put, $"/api/admin/users/{target.UserId}/moderator", body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await response.ReadErrorAsync();
        Assert.Empty(await factory.NotificationsOfAsync(target.UserId));
        Assert.Empty(await factory.AuditOfAsync(target.UserId));
    }

    [Fact]
    public async Task Simultaneous_grants_for_the_same_user_produce_one_notification_and_one_audit_entry()
    {
        var admin = await factory.AdminAsync();
        var secondAdmin = await factory.AdminAsync("Öteki Yönetici");
        var target = await factory.ActorAsync(UserRole.Company);
        var url = $"/api/admin/users/{target.UserId}/moderator";

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(() =>
            (i % 2 == 0 ? admin : secondAdmin).Client.PutJsonAsync(url, new { enabled = true }))));

        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            response.Dispose();
        }

        Assert.Single(await factory.NotificationsOfAsync(target.UserId));
        Assert.Single(await factory.AuditOfAsync(target.UserId));
        Assert.Equal(StaffRole.Moderator, await factory.WithDbAsync(db => db.Users.Where(u => u.Id == target.UserId).Select(u => u.StaffRole).SingleAsync()));
    }

    [Fact]
    public async Task A_client_supplied_staff_role_on_registration_style_calls_is_not_how_roles_are_granted()
    {
        // Yetki yalnızca bu uçla verilir: kendi hesabını güncelleyen kullanıcı staffRole gönderse de yok sayılır.
        var user = await factory.ActorAsync(UserRole.Driver);
        var account = await user.Client.GetOkAsync("/api/users/me");
        var body = JsonSerializer.Deserialize<Dictionary<string, object?>>(account.GetRawText())!;
        var userNode = JsonSerializer.Deserialize<Dictionary<string, object?>>(account.GetProperty("user").GetRawText())!;
        userNode["staffRole"] = "admin";
        body["user"] = userNode;

        (await user.Client.PutJsonAsync("/api/users/me", body)).Dispose();

        Assert.Equal(StaffRole.None, await factory.WithDbAsync(db => db.Users.Where(u => u.Id == user.UserId).Select(u => u.StaffRole).SingleAsync()));
    }
}

