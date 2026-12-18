using Microsoft.Extensions.DependencyInjection;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Infrastructure.Auth;

namespace ServisIlan.Api.Tests.Infrastructure;

public static class TestData
{
    private static long phoneCounter = 100;

    /// <summary>Her çağrıda benzersiz ve geçerli bir cep telefonu (5XXXXXXXXX).</summary>
    public static string NewPhone() => $"5{Interlocked.Increment(ref phoneCounter):D9}";

    /// <summary>
    /// Veritabanına doğrudan kullanıcı + oturum anahtarı yazar (OTP akışı olmadan). Dönen anahtarı
    /// <see cref="HttpExtensions.WithToken"/> ile istemciye verin. Süre TestClock'a göredir.
    /// </summary>
    public static async Task<(Guid UserId, string Token)> SeedUserAsync(
        this ApiFactory factory,
        UserRole role = UserRole.Company,
        StaffRole staffRole = StaffRole.None,
        UserStatus status = UserStatus.Active,
        string? phone = null,
        string? fullName = null)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = factory.Clock.GetUtcNow();

        var user = new User
        {
            Phone = phone ?? NewPhone(),
            Role = role,
            StaffRole = staffRole,
            Status = status,
            FullName = fullName ?? "Test Kullanıcı",
            Province = "İstanbul",
            District = "Kadıköy",
            CreatedAt = now,
        };
        db.Users.Add(user);

        var token = TokenCodec.Generate();
        db.AuthTokens.Add(new AuthToken
        {
            TokenHash = TokenCodec.Hash(token),
            UserId = user.Id,
            CreatedAt = now,
            LastUsedAt = now,
            ExpiresAt = now + TimeSpan.FromDays(90),
        });
        await db.SaveChangesAsync();
        return (user.Id, token);
    }

    /// <summary>Kullanıcıya özgü kotaların sayaç öznesi (telefonun anahtarlı özeti; bkz. UserQuotaSubject).</summary>
    public static async Task<string> QuotaSubjectAsync(this ApiFactory factory, Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<UserQuotaSubject>().ForAsync(userId, CancellationToken.None);
    }

    /// <summary>Var olan kullanıcıya ek bir oturum anahtarı yazar (süresi dolmuş/iptal edilmiş senaryolar için).</summary>
    public static async Task<string> AddTokenAsync(
        this ApiFactory factory,
        Guid userId,
        TimeSpan? expiresIn = null,
        TimeSpan? lastUsedAgo = null,
        bool revoked = false,
        TimeSpan? createdAgo = null)
    {
        var now = factory.Clock.GetUtcNow();
        var token = TokenCodec.Generate();
        await factory.WithDbAsync(async db =>
        {
            db.AuthTokens.Add(new AuthToken
            {
                TokenHash = TokenCodec.Hash(token),
                UserId = userId,
                CreatedAt = now - (createdAgo ?? TimeSpan.FromDays(30)),
                LastUsedAt = now - (lastUsedAgo ?? TimeSpan.Zero),
                ExpiresAt = now + (expiresIn ?? TimeSpan.FromDays(90)),
                RevokedAt = revoked ? now - TimeSpan.FromMinutes(5) : null,
            });
            await db.SaveChangesAsync();
        });
        return token;
    }

    /// <summary>Geçerli, en az alanlı bir ilan. Alanları test ihtiyacına göre değiştirin.</summary>
    public static Listing NewListing(Guid ownerId, string ownerName = "Test Firma", ListingType type = ListingType.DriverWanted)
    {
        var now = new DateTimeOffset(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);
        return new Listing
        {
            OwnerId = ownerId,
            OwnerName = ownerName,
            Type = type,
            CreatedAt = now,
            SubmittedAt = now,
            Title = "Okul servisi şoförü aranıyor",
            RouteNote = "Kadıköy - Üsküdar",
            Description = "Sabah ve akşam servis şoförü aranıyor.",
            Province = "İstanbul",
            Districts = ["Kadıköy"],
            WorkDays = [WorkDay.Monday, WorkDay.Tuesday],
            StartTime = new TimeOnly(7, 0),
            EndTime = new TimeOnly(17, 0),
            TimeBand = TimeBand.Morning,
            SearchText = "okul servisi soforu araniyor",
        };
    }

    /// <summary>Ham SQL ile tek değer okur (şema/sütun denetimleri için; EF'i atlar).</summary>
    public static async Task<T?> ScalarAsync<T>(this ApiFactory factory, string sql)
    {
        await using var connection = new Npgsql.NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? default : (T)value;
    }

    /// <summary>Ham SQL ile ilk sütunu metin listesi olarak okur.</summary>
    public static async Task<List<string>> StringsAsync(this ApiFactory factory, string sql)
    {
        await using var connection = new Npgsql.NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var result = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            result.Add(reader.GetValue(0).ToString()!);
        }

        return result;
    }

    /// <summary>Test veritabanında kapsam açıp bir iş yapar.</summary>
    public static async Task<T> WithDbAsync<T>(this ApiFactory factory, Func<AppDbContext, Task<T>> action)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    public static async Task WithDbAsync(this ApiFactory factory, Func<AppDbContext, Task> action)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }
}
