using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Json;
using ServisIlan.Api.Infrastructure.Options;

namespace ServisIlan.Api.Infrastructure.Auth;

/// <summary>
/// "Authorization: Bearer &lt;token&gt;" doğrulaması. Anahtar opaktır; SHA-256 özetiyle veritabanında aranır.
/// Geçersiz: biçim bozuk, kayıt yok, iptal edilmiş, süresi dolmuş, kullanıcı silinmiş/engellenmiş -> 401.
/// Süre kayandır: günde en çok bir kez güncellenir. Rol/yetki HER İSTEKTE veritabanından okunur ve
/// kimliğe yazılır; böylece yetki değişikliği (yönetici moderatörü alınca) anında etkili olur.
/// </summary>
public sealed class BearerTokenHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    AppDbContext db,
    TimeProvider clock,
    IOptions<AuthOptions> authOptions) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    private const string FailedKey = "auth.failed";

    /// <summary>Kayan sürenin en sık güncellenme aralığı.</summary>
    internal static readonly TimeSpan SlideInterval = TimeSpan.FromDays(1);

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("Authorization", out var header) || header.Count == 0)
        {
            return AuthenticateResult.NoResult();
        }

        Context.Items[FailedKey] = true;

        if (!AuthenticationHeaderValue.TryParse(header.ToString(), out var value) ||
            !string.Equals(value.Scheme, AppClaims.Scheme, StringComparison.OrdinalIgnoreCase) ||
            !TokenCodec.LooksValid(value.Parameter))
        {
            return AuthenticateResult.Fail("Anahtar biçimi geçersiz.");
        }

        var hash = TokenCodec.Hash(value.Parameter!);
        var row = await db.AuthTokens.AsNoTracking()
            .Where(t => t.TokenHash == hash)
            .Select(t => new
            {
                t.Id,
                t.UserId,
                t.ExpiresAt,
                t.RevokedAt,
                t.LastUsedAt,
                t.User!.Role,
                t.User.StaffRole,
                t.User.Status,
            })
            .FirstOrDefaultAsync(Context.RequestAborted);

        var now = clock.GetUtcNow();
        if (row is null || row.RevokedAt is not null || row.ExpiresAt <= now || row.Status != UserStatus.Active)
        {
            return AuthenticateResult.Fail("Anahtar geçersiz.");
        }

        if (now - row.LastUsedAt >= SlideInterval)
        {
            var expires = now + authOptions.Value.TokenLifetime;
            await db.AuthTokens.Where(t => t.Id == row.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.LastUsedAt, now).SetProperty(t => t.ExpiresAt, expires), Context.RequestAborted);
        }

        Context.Items.Remove(FailedKey);
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, row.UserId.ToString("D")),
                new Claim(AppClaims.Role, EnumNames<UserRole>.ToName(row.Role)),
                new Claim(AppClaims.StaffRole, EnumNames<StaffRole>.ToName(row.StaffRole)),
            ],
            Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        var message = Context.Items.ContainsKey(FailedKey)
            ? "Oturumunuz geçersiz ya da süresi dolmuş. Lütfen tekrar giriş yapın."
            : ErrorDefaults.For(401).Message;
        await ErrorResponses.WriteAsync(Context, 401, new ApiError(ErrorCodes.Unauthorized, message), null, headers => headers.WWWAuthenticate = AppClaims.Scheme);
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties) =>
        ErrorResponses.WriteAsync(Context, 403);
}
