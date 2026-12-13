using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Moderation;
using ServisIlan.Api.Tests.Infrastructure;
using ServisIlan.Api.Tests.Listings;

namespace ServisIlan.Api.Tests.Moderation;

/// <summary>Onay ve bildirim testlerinin varsayılan sunucusu: ilan sınırları fiilen kapalı (ListingsApiFactory).</summary>
public class ModerationApiFactory : ListingsApiFactory
{
}

/// <summary>Yönetici araması saatte 3 ile sınırlı.</summary>
public sealed class AdminSearchLimitApiFactory : ModerationApiFactory
{
    protected override void ConfigureSettings(IDictionary<string, string?> settings)
    {
        base.ConfigureSettings(settings);
        settings["Abuse:Moderation:AdminSearchPerHour"] = "3";
    }
}

/// <summary>Bildirim işi en çok 2'şerli toplu çalışır; eski bildirimler silinmez.</summary>
public sealed class SmallBatchApiFactory : ModerationApiFactory
{
    protected override void ConfigureSettings(IDictionary<string, string?> settings)
    {
        base.ConfigureSettings(settings);
        settings["Notifications:ExpiryBatchSize"] = "2";
        settings["Notifications:RetentionDays"] = "0";
    }
}

public static class ModerationTestSupport
{
    public static Task<Actor> ModeratorAsync(this ApiFactory factory, string fullName = "Zeynep Arslan", UserRole role = UserRole.Driver) =>
        factory.ActorAsync(role, StaffRole.Moderator, fullName: fullName);

    public static Task<Actor> AdminAsync(this ApiFactory factory, string fullName = "Yılmaz Yönetici") =>
        factory.ActorAsync(UserRole.Company, StaffRole.Admin, fullName: fullName);

    /// <summary>Onay bekleyen (pending) ve yayında ilan; gerçek doğrulayıcıyla kurulur. SubmittedAt = şu anki test saati.</summary>
    public static Task<Guid> PendingListingAsync(this ApiFactory factory, Guid ownerId, Action<Listing>? entity = null, ListingType type = ListingType.DriverWanted) =>
        factory.SeedListingAsync(ownerId, type, entity: entity, approved: false);

    /// <summary>Sahibi, bekleyen ilanı ve ilana karar verebilecek bir moderatör.</summary>
    public static async Task<(CompanyActor Owner, Guid ListingId, Actor Moderator)> ReadyAsync(this ApiFactory factory)
    {
        var owner = await factory.CompanyAsync();
        var moderator = await factory.ModeratorAsync();
        var id = await factory.PendingListingAsync(owner.UserId);
        return (owner, id, moderator);
    }

    public static Task<HttpResponseMessage> ApproveAsync(this HttpClient client, Guid id) =>
        client.PostAsync($"/api/moderation/listings/{id}/approve", content: null);

    public static Task<HttpResponseMessage> RejectAsync(this HttpClient client, Guid id, string? reason) =>
        client.PostJsonAsync($"/api/moderation/listings/{id}/reject", new { reason });

    public static Task<List<Notification>> NotificationsOfAsync(this ApiFactory factory, Guid userId) =>
        factory.WithDbAsync(db => db.Notifications.AsNoTracking().Where(n => n.UserId == userId).OrderBy(n => n.CreatedAt).ThenBy(n => n.Id).ToListAsync());

    public static Task<List<AuditLog>> AuditOfAsync(this ApiFactory factory, Guid targetId) =>
        factory.WithDbAsync(db => db.AuditLogs.AsNoTracking().Where(a => a.TargetId == targetId.ToString()).OrderBy(a => a.At).ThenBy(a => a.Id).ToListAsync());

    /// <summary>Onay/yönetim testleri arasında yetkililer karışmasın diye bütün yetkileri sıfırlar (sınıf içi testler sıralıdır).</summary>
    public static Task ResetStaffAsync(this ApiFactory factory) =>
        factory.WithDbAsync(db => db.Users.Where(u => u.StaffRole != StaffRole.None).ExecuteUpdateAsync(s => s.SetProperty(u => u.StaffRole, StaffRole.None)));

    public static async Task<T> InScopeAsync<T>(this ApiFactory factory, Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    public static Task<ExpiryNotificationReport> RunExpiryJobAsync(this ApiFactory factory) =>
        factory.InScopeAsync(sp => sp.GetRequiredService<ExpiryNotificationJob>().RunAsync(CancellationToken.None));

    /// <summary>Ham gövdeli POST (içerik türü "application/json"; gövde boş olabilir).</summary>
    public static Task<HttpResponseMessage> PostRawAsync(this HttpClient client, string url, string body) =>
        client.SendRawJsonAsync(HttpMethod.Post, url, body);

    public static async Task<JsonElement> OkAsync(this HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadElementAsync();
    }

    public static async Task AssertErrorAsync(this HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var error = await response.ReadErrorAsync();
        Assert.Equal(code, error.Code);
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
    }

    /// <summary>
    /// Ayrı bir bağlantıda AÇIK bir işlem tutar: yazdığı satırlar kilitlenir, işlem bitene kadar başkası aynı satırı güncelleyemez.
    /// Yarış testlerinde "ikinci yetkili okuduktan sonra, ilk yetkili yazmadan önce" durumunu belirli kılar.
    /// </summary>
    public sealed class HeldTransaction : IAsyncDisposable
    {
        private readonly NpgsqlConnection connection;
        private NpgsqlTransaction? transaction;

        private HeldTransaction(NpgsqlConnection connection, NpgsqlTransaction transaction)
        {
            this.connection = connection;
            this.transaction = transaction;
        }

        public static async Task<HeldTransaction> BeginAsync(ApiFactory factory)
        {
            var connection = new NpgsqlConnection(factory.ConnectionString);
            await connection.OpenAsync();
            return new HeldTransaction(connection, await connection.BeginTransactionAsync());
        }

        public async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            await command.ExecuteNonQueryAsync();
        }

        public async Task CommitAsync()
        {
            await transaction!.CommitAsync();
            transaction = null;
        }

        public async ValueTask DisposeAsync()
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync();
            }

            await connection.DisposeAsync();
        }
    }

    /// <summary>Veritabanında bir sorgu kilit beklemeye başlayana kadar bekler (en çok 10 sn).</summary>
    public static async Task WaitForLockWaitAsync(this ApiFactory factory)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            var waiting = await factory.ScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'");
            if (waiting > 0)
            {
                return;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException("Hiçbir sorgu kilit beklemedi: istek henüz yazma aşamasına gelmedi ya da kilit oluşmadı.");
    }

    public static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");
}
