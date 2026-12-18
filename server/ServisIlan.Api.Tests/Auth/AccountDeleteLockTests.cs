using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Listings;
using ServisIlan.Api.Infrastructure.Maintenance;
using ServisIlan.Api.Tests.Infrastructure;
using ServisIlan.Api.Tests.Listings;

namespace ServisIlan.Api.Tests.Auth;

/// <summary>
/// Hesap silme, ilan/favori/kayıtlı arama/engel yazan kodla AYNI kullanıcı kilitlerini alır (KVK-08, BIZ-08): eşzamanlı bir yazma
/// silmeden sonra yetim satır bırakamaz ve çift silme isteği tek denetim kaydı yazar. Profil güncelleme (<c>listing.write</c>) ve şikâyet
/// gönderme de aynı kilidi alır (silinmiş hesaba ad/il/ilçe ya da şikâyetçi kimliği yazılmaz). Kilitler dışarıdan tutularak yarış belirlenimli kılınır.
/// Kilitsiz kalan tek yol (silinen hesabı hedef alan engelleme) bakım işinin süpürmesiyle kapanır.
/// </summary>
public class AccountDeleteLockTests(ListingsApiFactory factory) : IClassFixture<ListingsApiFactory>
{
    /// <summary>Ayrı bir bağlantıda açık işlem + danışma kilidi: sunucunun kilidi bu işlem bitene kadar bekler.</summary>
    private async Task<NpgsqlTransaction> HoldAsync(NpgsqlConnection connection, string key)
    {
        await connection.OpenAsync();
        var holder = await connection.BeginTransactionAsync();
        await using var command = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended(@key, 0))", connection, holder);
        command.Parameters.AddWithValue("key", key);
        await command.ExecuteNonQueryAsync();
        return holder;
    }

    private async Task WaitForAdvisoryWaitersAsync(long count)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (await factory.ScalarAsync<long>(
                   "SELECT count(*) FROM pg_locks l JOIN pg_database d ON d.oid = l.database " +
                   "WHERE d.datname = current_database() AND l.locktype = 'advisory' AND NOT l.granted") < count)
        {
            Assert.True(DateTime.UtcNow < deadline, "İstekler kullanıcı kilidini beklemeye başlamadı.");
            await Task.Delay(25);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Account_delete_waits_for_each_of_the_four_user_write_locks_and_then_completes(int lockIndex)
    {
        var owner = await factory.ActorAsync(UserRole.Driver);
        var key = UserWriteLocks.DeleteOrder(owner.UserId)[lockIndex];
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await using var holder = await HoldAsync(connection, key);

        var delete = owner.Client.DeleteAsync("/api/users/me");
        await WaitForAdvisoryWaitersAsync(1);
        await Task.Delay(300);
        Assert.False(delete.IsCompleted, "Silme, yazma kilidi tutulurken tamamlanmamalı.");

        await holder.CommitAsync();
        using var response = await delete;

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(UserStatus.Deleted, await factory.WithDbAsync(db => db.Users.Where(u => u.Id == owner.UserId).Select(u => u.Status).SingleAsync()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_listing_create_racing_with_account_delete_never_leaves_a_listing_behind(bool deleteQueuesFirst)
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await using var holder = await HoldAsync(connection, UserWriteLocks.Listing(owner.UserId));

        Task<HttpResponseMessage> Delete() => owner.Client.DeleteAsync("/api/users/me");
        Task<HttpResponseMessage> Create() => owner.Client.PostJsonAsync("/api/listings", ListingTestSupport.Request(ListingType.DriverWanted, "Yarış " + ListingTestSupport.Unique()));

        // İki istek de kilidin önünde sıraya girer; sıra her iki yönde de denenir.
        var first = deleteQueuesFirst ? Delete() : Create();
        await WaitForAdvisoryWaitersAsync(1);
        var second = deleteQueuesFirst ? Create() : Delete();
        await WaitForAdvisoryWaitersAsync(2);
        await holder.CommitAsync();
        using var firstResponse = await first;
        using var secondResponse = await second;

        var delete = deleteQueuesFirst ? firstResponse : secondResponse;
        var create = deleteQueuesFirst ? secondResponse : firstResponse;
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        // Silme önce bittiyse hesap silinmiştir (401); ilan önce yazıldıysa 201 olur ve silme onu da siler.
        Assert.True(create.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Created, $"Beklenmeyen durum: {create.StatusCode}");
        Assert.Equal(0, await factory.WithDbAsync(db => db.Listings.CountAsync(l => l.OwnerId == owner.UserId)));
    }

    [Fact]
    public async Task Two_simultaneous_account_deletes_give_one_204_one_401_and_a_single_audit_record()
    {
        var owner = await factory.ActorAsync(UserRole.Driver);

        var responses = await Task.WhenAll(owner.Client.DeleteAsync("/api/users/me"), owner.Client.DeleteAsync("/api/users/me"));
        foreach (var response in responses)
        {
            response.Dispose();
        }

        Assert.Equal(
            [HttpStatusCode.NoContent, HttpStatusCode.Unauthorized],
            responses.Select(r => r.StatusCode).Order().ToArray());
        Assert.Equal(1, await factory.WithDbAsync(db => db.AuditLogs.CountAsync(a => a.Action == "user.delete" && a.TargetId == owner.Id)));
    }

    [Fact]
    public async Task A_favorite_that_waits_for_the_users_lock_while_the_account_is_deleted_is_not_written_for_the_deleted_account()
    {
        var owner = await factory.CompanyAsync();
        var fan = await factory.ActorAsync(UserRole.Driver);
        var listingId = await factory.SeedListingAsync(owner.UserId, ListingType.DriverWanted, approved: true);
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await using var holder = await HoldAsync(connection, UserWriteLocks.Favorite(fan.UserId));

        var favorite = fan.Client.PutAsync($"/api/favorites/{listingId}", null);
        await WaitForAdvisoryWaitersAsync(1);
        var delete = fan.Client.DeleteAsync("/api/users/me");
        await WaitForAdvisoryWaitersAsync(2);
        await holder.CommitAsync();
        using var favoriteResponse = await favorite;
        using var deleteResponse = await delete;

        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);
        Assert.True(favoriteResponse.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.Unauthorized, $"Beklenmeyen durum: {favoriteResponse.StatusCode}");
        Assert.Equal(0, await factory.WithDbAsync(db => db.Favorites.CountAsync(f => f.UserId == fan.UserId)));
    }

    // ---- Profil güncelleme ve şikâyet de silmeyle aynı kilidi alır (ESZ-01, ESZ-02) ----------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_profile_update_racing_with_account_delete_never_rewrites_the_deleted_account(bool deleteQueuesFirst)
    {
        var owner = await factory.ActorAsync(UserRole.Driver);
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await using var holder = await HoldAsync(connection, UserWriteLocks.Listing(owner.UserId));

        Task<HttpResponseMessage> Delete() => owner.Client.DeleteAsync("/api/users/me");
        Task<HttpResponseMessage> Update() => owner.Client.PutJsonAsync(
            "/api/users/me",
            new { user = new { fullName = "Yarış Sonrası", province = "İzmir", district = "Bornova" } });

        // İkisi de kilidin önünde sıraya girer (güncelleme kilitsiz olsaydı beklemez, sayaç hiç 2'ye ulaşmazdı); sıra her iki yönde denenir.
        var first = deleteQueuesFirst ? Delete() : Update();
        await WaitForAdvisoryWaitersAsync(1);
        var second = deleteQueuesFirst ? Update() : Delete();
        await WaitForAdvisoryWaitersAsync(2);
        await holder.CommitAsync();
        using var firstResponse = await first;
        using var secondResponse = await second;

        var delete = deleteQueuesFirst ? firstResponse : secondResponse;
        var update = deleteQueuesFirst ? secondResponse : firstResponse;
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        // Silme önce bittiyse hesap silinmiştir (401); güncelleme önce bittiyse 200 olur ve silme onu da boşaltır.
        Assert.Equal(deleteQueuesFirst ? HttpStatusCode.Unauthorized : HttpStatusCode.OK, update.StatusCode);
        var row = await factory.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == owner.UserId));
        Assert.Equal(UserStatus.Deleted, row.Status);
        Assert.Equal("", row.FullName);
        Assert.Equal("", row.Province);
        Assert.Equal("", row.District);
        Assert.Equal("", row.Phone);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_listing_create_and_a_company_rename_that_queue_on_the_same_lock_leave_the_listing_with_the_new_name(bool renameQueuesFirst)
    {
        var owner = await factory.CompanyAsync("Eski Firma Servis");
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await using var holder = await HoldAsync(connection, UserWriteLocks.Listing(owner.UserId));

        Task<HttpResponseMessage> Rename() => owner.Client.PutJsonAsync(
            "/api/users/me",
            new { user = new { fullName = "Ayşe Yıldız", province = "İstanbul", district = "Kadıköy" }, company = new { name = "Yeni Firma Servis" } });
        Task<HttpResponseMessage> Create() => owner.Client.PostJsonAsync(
            "/api/listings",
            ListingTestSupport.Request(ListingType.DriverWanted, "Yeniden adlandırma " + ListingTestSupport.Unique()));

        var first = renameQueuesFirst ? Rename() : Create();
        await WaitForAdvisoryWaitersAsync(1);
        var second = renameQueuesFirst ? Create() : Rename();
        await WaitForAdvisoryWaitersAsync(2);
        await holder.CommitAsync();
        using var firstResponse = await first;
        using var secondResponse = await second;

        Assert.Equal(HttpStatusCode.OK, (renameQueuesFirst ? firstResponse : secondResponse).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (renameQueuesFirst ? secondResponse : firstResponse).StatusCode);
        // Hangi sırayla olursa olsun ilan eski adla (ve eski arama metniyle) kalmaz: kilit, ilan oluşturmanın sahibi eski adla okuyup yazmasını önler.
        var listing = await factory.WithDbAsync(db => db.Listings.AsNoTracking().SingleAsync(l => l.OwnerId == owner.UserId));
        Assert.Equal("Yeni Firma Servis", listing.OwnerName);
        Assert.Equal(ServisIlan.Api.Infrastructure.Text.TurkishText.Fold("Yeni Firma Servis"), listing.OwnerSearch);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_report_racing_with_account_delete_never_leaves_the_deleted_accounts_identity_on_the_report(bool deleteQueuesFirst)
    {
        var owner = await factory.CompanyAsync();
        var reporter = await factory.ActorAsync(UserRole.Driver);
        var listingId = await factory.SeedListingAsync(owner.UserId, ListingType.DriverWanted, approved: true);
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await using var holder = await HoldAsync(connection, UserWriteLocks.Listing(reporter.UserId));

        Task<HttpResponseMessage> Delete() => reporter.Client.DeleteAsync("/api/users/me");
        Task<HttpResponseMessage> Report() => reporter.Client.PostJsonAsync($"/api/listings/{listingId}/reports", new { reason = "spam", note = "Şüpheli ilan" });

        var first = deleteQueuesFirst ? Delete() : Report();
        await WaitForAdvisoryWaitersAsync(1);
        var second = deleteQueuesFirst ? Report() : Delete();
        await WaitForAdvisoryWaitersAsync(2);
        await holder.CommitAsync();
        using var firstResponse = await first;
        using var secondResponse = await second;

        var delete = deleteQueuesFirst ? firstResponse : secondResponse;
        var report = deleteQueuesFirst ? secondResponse : firstResponse;
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(deleteQueuesFirst ? HttpStatusCode.Unauthorized : HttpStatusCode.NoContent, report.StatusCode);
        // Şikâyet önce yazıldıysa silme şikâyetçi kimliğini boşaltır; silme önce bittiyse şikâyet hiç yazılmaz.
        Assert.Equal(0, await factory.WithDbAsync(db => db.ListingReports.CountAsync(r => r.ReporterId == reporter.UserId)));
    }

    // ---- Kayıtlı arama ve engel: kilidin İÇİNDE hesap etkin mi denetlenir (TB-3) ----------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_saved_search_that_waits_for_the_users_lock_while_the_account_is_deleted_is_not_written_for_the_deleted_account(bool deleteQueuesFirst)
    {
        var fan = await factory.ActorAsync(UserRole.Driver);
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await using var holder = await HoldAsync(connection, UserWriteLocks.SavedSearch(fan.UserId));

        Task<HttpResponseMessage> Delete() => fan.Client.DeleteAsync("/api/users/me");
        Task<HttpResponseMessage> Create() => fan.Client.PostJsonAsync("/api/saved-searches", new { province = "Ankara" });

        var first = deleteQueuesFirst ? Delete() : Create();
        await WaitForAdvisoryWaitersAsync(1);
        var second = deleteQueuesFirst ? Create() : Delete();
        await WaitForAdvisoryWaitersAsync(2);
        await holder.CommitAsync();
        using var firstResponse = await first;
        using var secondResponse = await second;

        var delete = deleteQueuesFirst ? firstResponse : secondResponse;
        var create = deleteQueuesFirst ? secondResponse : firstResponse;
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        // Silme önce bittiyse hesap silinmiştir (401: kilidin içindeki etkin-kullanıcı denetimi); arama önce yazıldıysa 200 olur ve silme onu da siler.
        Assert.Equal(deleteQueuesFirst ? HttpStatusCode.Unauthorized : HttpStatusCode.OK, create.StatusCode);
        Assert.Equal(0, await factory.WithDbAsync(db => db.SavedSearches.CountAsync(s => s.UserId == fan.UserId)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_block_that_waits_for_the_users_lock_while_the_account_is_deleted_is_not_written_for_the_deleted_account(bool deleteQueuesFirst)
    {
        var blocker = await factory.ActorAsync(UserRole.Driver);
        var target = await factory.ActorAsync(UserRole.Driver);
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await using var holder = await HoldAsync(connection, UserWriteLocks.Block(blocker.UserId));

        Task<HttpResponseMessage> Delete() => blocker.Client.DeleteAsync("/api/users/me");
        Task<HttpResponseMessage> Block() => blocker.Client.PutAsync($"/api/blocks/{target.UserId}", null);

        var first = deleteQueuesFirst ? Delete() : Block();
        await WaitForAdvisoryWaitersAsync(1);
        var second = deleteQueuesFirst ? Block() : Delete();
        await WaitForAdvisoryWaitersAsync(2);
        await holder.CommitAsync();
        using var firstResponse = await first;
        using var secondResponse = await second;

        var delete = deleteQueuesFirst ? firstResponse : secondResponse;
        var block = deleteQueuesFirst ? secondResponse : firstResponse;
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(deleteQueuesFirst ? HttpStatusCode.Unauthorized : HttpStatusCode.NoContent, block.StatusCode);
        Assert.Equal(0, await factory.WithDbAsync(db => db.UserBlocks.CountAsync(b => b.BlockerId == blocker.UserId)));
    }

    [Fact]
    public async Task A_block_written_after_the_target_deleted_its_account_leaves_a_row_that_the_retention_sweep_removes()
    {
        var blocker = await factory.ActorAsync(UserRole.Driver);
        var target = await factory.ActorAsync(UserRole.Driver);
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await using var holder = await HoldAsync(connection, UserWriteLocks.Block(blocker.UserId));

        // Engelleme hedefin etkin olduğunu kilitten ÖNCE görür ve kilidi bekler; bu arada hedef hesabını siler (hedefin kilidi engelleyeninkinden
        // farklıdır: karşılıklı engellemede döngü olmasın diye hedef için kilit ALINMAZ). Satır yine de yazılır: bilinçli sınır, kalıntıyı bakım işi süpürür.
        var block = blocker.Client.PutAsync($"/api/blocks/{target.UserId}", null);
        await WaitForAdvisoryWaitersAsync(1);
        using (var deleted = await target.Client.DeleteAsync("/api/users/me"))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        await holder.CommitAsync();
        using var blockResponse = await block;
        Assert.Equal(HttpStatusCode.NoContent, blockResponse.StatusCode);
        Assert.Equal(1, await factory.WithDbAsync(db => db.UserBlocks.CountAsync(b => b.BlockerId == blocker.UserId && b.BlockedId == target.UserId)));

        RetentionReport report;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            report = await scope.ServiceProvider.GetRequiredService<DataRetentionJob>().RunAsync(CancellationToken.None);
        }

        Assert.True(report.DeletedUserLeftovers >= 1);
        Assert.Equal(0, await factory.WithDbAsync(db => db.UserBlocks.CountAsync(b => b.BlockerId == blocker.UserId || b.BlockedId == target.UserId)));
        // Engelleyen etkin hesap olduğu gibi kalır.
        Assert.Equal(UserStatus.Active, await factory.WithDbAsync(db => db.Users.Where(u => u.Id == blocker.UserId).Select(u => u.Status).SingleAsync()));
    }
}
