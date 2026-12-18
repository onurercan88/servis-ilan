using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.RateLimiting;

namespace ServisIlan.Api.Features.Auth;

/// <summary>
/// Kimlik uçları. otp: her zaman 204 (hesabın varlığı sızmaz). login/register: kodu doğrular, { token, account } döner.
/// Hız sınırları: otp IP başına saatte 30; login/register IP başına dakikada 20.
/// Numara başına sınırı ve SMS maliyetini asıl koruyan PostgreSQL sayaçlarıdır (OtpService -> ISmsDispatcher).
/// </summary>
[ApiController]
[Route("api/auth")]
public sealed class AuthController(OtpService otp, AuthService auth, ICurrentUser current) : ControllerBase
{
    [HttpPost("otp")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.OtpRequest)]
    public async Task<IActionResult> RequestOtp([FromBody] OtpRequest request, CancellationToken cancellationToken)
    {
        await otp.RequestAsync(request.Phone, cancellationToken);
        return NoContent();
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.OtpVerify)]
    public async Task<ActionResult<AuthResponse>> Login([FromBody] LoginRequest request, CancellationToken cancellationToken) =>
        await auth.LoginAsync(request, cancellationToken);

    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.OtpVerify)]
    public async Task<ActionResult<AuthResponse>> Register([FromBody] RegisterRequest request, CancellationToken cancellationToken) =>
        await auth.RegisterAsync(request, cancellationToken);

    /// <summary>Yalnızca bu isteğin anahtarını iptal eder (başka cihazlar oturumda kalır).</summary>
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        var header = Request.Headers.Authorization.ToString();
        const string prefix = "Bearer ";
        var token = header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? header[prefix.Length..].Trim() : null;
        await auth.LogoutAsync(token, cancellationToken);
        return NoContent();
    }

    /// <summary>Kullanıcının tüm cihazlardaki açık oturumlarını (bu istek dahil) iptal eder.</summary>
    [HttpPost("logout-all")]
    public async Task<IActionResult> LogoutAll(CancellationToken cancellationToken)
    {
        await auth.LogoutAllAsync(current.RequiredUserId, cancellationToken);
        return NoContent();
    }
}
