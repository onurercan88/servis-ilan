using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.RateLimiting;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Tests.Infrastructure;

/// <summary>
/// YALNIZCA testlerde yüklenen uç noktalar (ApiFactory ekler): altyapının (hata biçimi, kimlik, yetki,
/// hız sınırı, JSON) gerçek HTTP hattından geçtiğini sınamak için. Üretim derlemesinde yoktur.
/// </summary>
[ApiController]
[Route("probe")]
public sealed class ProbeController(ICurrentUser currentUser, IClientNetwork network, ISmsDispatcher sms, IQuotaCounter quota) : ControllerBase
{
    // Record'larda doğrulama öznitelikleri KURUCU PARAMETRESİNE konur; [property: ...] MVC'de 500 (InvalidOperationException) verir.
    public sealed record ProbeInput(
        [Required] string Name,
        [StringLength(5)] string? Short,
        [Range(1, 10)] int Count);

    public sealed record JsonEcho(
        UserRole Role,
        DateTimeOffset At,
        DateOnly Day,
        TimeOnly Time,
        string? Nothing,
        ListingType[]? Types,
        int? Salary);

    [HttpGet("anonymous"), AllowAnonymous]
    public IActionResult Anonymous() => Ok(new { ok = true });

    // Öznitelik YOK: güvenli varsayılan (FallbackPolicy) oturum ister.
    [HttpGet("secured")]
    public IActionResult Secured() => Ok(new { userId = currentUser.UserId, role = currentUser.Role, staffRole = currentUser.StaffRole });

    [HttpGet("whoami"), AllowAnonymous]
    public IActionResult WhoAmI() => Ok(new
    {
        authenticated = currentUser.IsAuthenticated,
        userId = currentUser.UserId,
        role = currentUser.Role,
        staffRole = currentUser.StaffRole,
        isStaff = currentUser.IsStaff,
        isAdmin = currentUser.IsAdmin,
    });

    [HttpGet("staff"), Authorize(Policy = AuthPolicies.Staff)]
    public IActionResult Staff() => Ok(new { staffRole = currentUser.StaffRole });

    [HttpGet("admin"), Authorize(Policy = AuthPolicies.Admin)]
    public IActionResult Admin() => Ok(new { staffRole = currentUser.StaffRole });

    // İstemci "staffRole" gönderse bile yok sayılır: yalnızca veritabanındaki rol geçerlidir.
    [HttpPut("claim-staff"), Authorize]
    public IActionResult ClaimStaff([FromBody] ClaimBody body) => Ok(new { requested = body.StaffRole, effective = currentUser.StaffRole });

    public sealed record ClaimBody(StaffRole StaffRole);

    [HttpGet("api-exception"), AllowAnonymous]
    public IActionResult ThrowApi() => throw new ApiException(409, ErrorCodes.InvalidState, "İlan bu işlem için uygun durumda değil.");

    [HttpGet("crash"), AllowAnonymous]
    public IActionResult Crash() => throw new InvalidOperationException("gizli-iç-ayrıntı postgres şifresi");

    [HttpGet("concurrency"), AllowAnonymous]
    public IActionResult Concurrency() => throw new DbUpdateConcurrencyException("xmin uyuşmadı");

    // Hata işleyicisinin durum kodu ve günlük davranışı: PostgreSQL hatasını (doğrudan ve kayıt yazımındaki gibi sarılı) taklit eder.
    [HttpGet("pg-error"), AllowAnonymous]
    public IActionResult PgError([FromQuery] string state) => throw FakePostgresError(state);

    [HttpGet("db-update-error"), AllowAnonymous]
    public IActionResult DbUpdateError([FromQuery] string state) => throw new DbUpdateException("kayıt yazılamadı", FakePostgresError(state));

    [HttpGet("decoder-error"), AllowAnonymous]
    public IActionResult DecoderError() => throw new System.Text.DecoderFallbackException("geçersiz bayt dizisi");

    // Havuz/komut zaman aşımı: sorgu yolunda EF Core'un yeniden deneme sarmalayıcısı bunu InvalidOperationException içine alır (wrapped=true).
    [HttpGet("pool-timeout"), AllowAnonymous]
    public IActionResult PoolTimeout([FromQuery] bool wrapped)
    {
        var timeout = new Npgsql.NpgsqlException("The connection pool has been exhausted", new TimeoutException("Timeout while getting a connection from pool."));
        throw wrapped ? new InvalidOperationException("An exception has been raised that is likely due to a transient failure.", timeout) : timeout;
    }

    private static Npgsql.PostgresException FakePostgresError(string state) => new("hatalı değer", "ERROR", "ERROR", state);

    // GERÇEK veritabanı hataları (yalnızca ApiFactory ile): EF Core'un aynı hata için ek kayıt yazmadığını sınamak içindir.
    [HttpGet("db-nul"), AllowAnonymous]
    public async Task<IActionResult> DbNul([FromServices] AppDbContext db, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync($"SELECT {"a\0b"}", cancellationToken);
        return Ok();
    }

    [HttpGet("db-too-long"), AllowAnonymous]
    public async Task<IActionResult> DbTooLong([FromServices] AppDbContext db, CancellationToken cancellationToken)
    {
        // Atama dönüşümü sütuna yazmak gibi 22001 (value too long) verir; açık CAST sessizce keserdi.
        await db.Database.ExecuteSqlRawAsync("DO $$ DECLARE v varchar(2); BEGIN v := 'abc'; END $$", cancellationToken);
        return Ok();
    }

    [HttpGet("db-broken-sql"), AllowAnonymous]
    public async Task<IActionResult> DbBrokenSql([FromServices] AppDbContext db, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlRawAsync("SELEKT 1", cancellationToken);
        return Ok();
    }

    [HttpGet("empty-404"), AllowAnonymous]
    public IActionResult Empty404() => NotFound();

    [HttpPost("validate"), AllowAnonymous]
    public IActionResult Validate([FromBody] ProbeInput input) => Ok(input);

    [HttpPost("json"), AllowAnonymous]
    public IActionResult Json([FromBody] JsonEcho input) => Ok(input);

    [HttpGet("json-out"), AllowAnonymous]
    public IActionResult JsonOut() => Ok(new JsonEcho(
        UserRole.Driver,
        new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero),
        new DateOnly(2026, 12, 15),
        new TimeOnly(7, 0),
        null,
        [ListingType.VehicleWanted, ListingType.HostessSeeking],
        null));

    [HttpGet("network"), AllowAnonymous]
    public IActionResult Network() => Ok(new { key = network.Key });

    // Değiştiren uç, özniteliksiz: "writes" politikası otomatik eklenmeli.
    [HttpPost("write"), AllowAnonymous]
    public IActionResult Write() => Ok(new { ok = true });

    [HttpPost("otp"), AllowAnonymous, EnableRateLimiting(RateLimitPolicies.OtpRequest)]
    public IActionResult Otp([FromBody] PhoneBody body) => Ok(new { phone = body.Phone });

    public sealed record PhoneBody(string Phone);

    [HttpPost("verify"), AllowAnonymous, EnableRateLimiting(RateLimitPolicies.OtpVerify)]
    public IActionResult Verify() => Ok(new { ok = true });

    [HttpGet("contact"), EnableRateLimiting(RateLimitPolicies.Contact)]
    public IActionResult Contact() => Ok(new { ok = true });

    [HttpPost("upload"), AllowAnonymous, UploadEndpoint, EnableRateLimiting(RateLimitPolicies.Upload)]
    public async Task<IActionResult> Upload()
    {
        using var buffer = new MemoryStream();
        await Request.Body.CopyToAsync(buffer);
        return Ok(new { length = buffer.Length });
    }

    // Kimlik özelliğinin OTP ucunun yapacağı gibi: telefonu normalleştir, ISmsDispatcher'a ver, sınıra takılırsa 429.
    [HttpPost("sms"), AllowAnonymous]
    public async Task<IActionResult> SendSms([FromBody] PhoneBody body, CancellationToken cancellationToken)
    {
        var phone = PhoneNumber.Normalize(body.Phone) ?? throw ApiException.Validation("Geçerli bir cep telefonu girin.");
        var result = await sms.SendOtpAsync(phone, "123456", null, cancellationToken);
        return result.Status switch
        {
            SmsDispatchStatus.Sent => Ok(new { status = "sent" }),
            SmsDispatchStatus.Throttled => throw ApiException.RateLimited(result.RetryAfter),
            // Tavan, devre kesici ve sağlayıcı hatası: gerçek OTP ucuyla aynı yanıt.
            _ => throw new ApiException(503, ErrorCodes.SmsUnavailable, "SMS şu anda gönderilemiyor."),
        };
    }

    [HttpPost("quota"), AllowAnonymous]
    public async Task<IActionResult> Quota([FromQuery] string subject, [FromQuery] int limit, CancellationToken cancellationToken)
    {
        var result = await quota.TryConsumeAsync("probe", subject, TimeSpan.FromDays(1), limit, cancellationToken);
        return result.Allowed ? Ok(new { allowed = true }) : throw ApiException.RateLimited(result.RetryAfter);
    }

    // Zaman aşımı politikalarını sınamak için: istek iptal belirteci süre dolunca tetiklenir.
    [HttpGet("sleep"), AllowAnonymous]
    public async Task<IActionResult> Sleep([FromQuery] int ms)
    {
        await Task.Delay(ms, HttpContext.RequestAborted);
        return Ok(new { slept = ms });
    }

    [HttpGet("sleep-upload"), AllowAnonymous, RequestTimeout("upload")]
    public async Task<IActionResult> SleepUpload([FromQuery] int ms)
    {
        await Task.Delay(ms, HttpContext.RequestAborted);
        return Ok(new { slept = ms });
    }

    [HttpGet("slow-db"), AllowAnonymous]
    public async Task<IActionResult> SlowDatabase([FromServices] AppDbContext db, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlRawAsync("SELECT pg_sleep(10)", cancellationToken);
        return Ok();
    }

    [HttpGet("command-timeout"), AllowAnonymous]
    public IActionResult CommandTimeout([FromServices] AppDbContext db) => Ok(new { seconds = db.Database.GetCommandTimeout() });

    [HttpPost("size"), AllowAnonymous]
    public async Task<IActionResult> Size()
    {
        using var buffer = new MemoryStream();
        await Request.Body.CopyToAsync(buffer);
        return Ok(new { length = buffer.Length });
    }
}
