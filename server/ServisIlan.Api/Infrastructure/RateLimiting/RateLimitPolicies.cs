using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.ActionConstraints;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Options;

namespace ServisIlan.Api.Infrastructure.RateLimiting;

/// <summary>
/// Adlandırılmış HTTP hız sınırı politikaları. Uçta <c>[EnableRateLimiting(RateLimitPolicies.Contact)]</c> ile seçilir.
/// Değiştiren (POST/PUT/PATCH/DELETE) her uç, kendi politikası yoksa otomatik "writes" alır
/// (<see cref="WritesRateLimitConvention"/>). Sayaçlar bellektedir (örnek başına); SMS maliyet korumasının
/// asıl kaynağı PostgreSQL sayaçlarıdır (IUsageLimiter).
/// </summary>
public static class RateLimitPolicies
{
    public const string OtpRequest = "otp-request";
    public const string OtpVerify = "otp-verify";
    public const string Contact = "contact";
    public const string Upload = "upload";
    public const string Writes = "writes";

    /// <summary>Herkese açık okuma uçları (liste, detay, arama, firma): IP başına dakikada 120.</summary>
    public const string Browse = "browse";

    /// <summary>
    /// Yüklenen görselleri sunan uç (GET/HEAD /uploads/{ad}): IP başına dakikada 600. Bilerek GEVŞEKTİR (bir ana sayfa onlarca görsel
    /// çeker, mobil operatörlerde çok kişi aynı IP'yi paylaşır); amaç tek makineden sınırsız akışı kapatmaktır. Genel IP sınırına
    /// SAYILMAZ (<see cref="EarlyRateLimitMiddleware"/>): görseller diğer uçların hakkını yemesin.
    /// </summary>
    public const string Media = "media";

    /// <summary>
    /// Uç görsel sunma politikasını (<see cref="Media"/>) taşıyor mu? Bu uçların sayacı yalnızca UseRateLimiter'da işler (en sonda);
    /// <see cref="EarlyRateLimitMiddleware"/> bu yüzden onları genel sayaca yazmaz, <c>NulCharacterMiddleware</c> da bu yüzden onlara
    /// dokunmaz: aksi halde sayaca ulaşmadan yazılan bir 400 isteği hiçbir sınıra saydırmazdı. İkisi aynı tanımı kullanır.
    /// </summary>
    internal static bool IsMediaEndpoint(this Endpoint? endpoint) =>
        endpoint?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName == Media;

    internal static void Configure(RateLimiterOptions limiter)
    {
        limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        limiter.OnRejected = (context, _) => Reject(context.HttpContext, context.Lease);

        limiter.AddPolicy(OtpRequest, http => ByIp(http, o => [(o.OtpRequest.IpPerHour, TimeSpan.FromHours(1))]));
        limiter.AddPolicy(OtpVerify, http => ByIp(http, o => [(o.OtpVerify.IpPerMinute, TimeSpan.FromMinutes(1))]));
        limiter.AddPolicy(Upload, http => ByIp(http, o => [(o.Upload.IpPerMinute, TimeSpan.FromMinutes(1))]));
        limiter.AddPolicy(Contact, http => ByUser(http, o => [(o.Contact.UserPerMinute, TimeSpan.FromMinutes(1)), (o.Contact.UserPerHour, TimeSpan.FromHours(1))]));
        limiter.AddPolicy(Writes, http => ByUser(http, o => [(o.Writes.UserPerMinute, TimeSpan.FromMinutes(1))]));
        limiter.AddPolicy(Browse, http => ByIp(http, o => [(o.Browse.IpPerMinute, TimeSpan.FromMinutes(1))]));
        limiter.AddPolicy(Media, http => ByIp(http, o => [(o.Media.IpPerMinute, TimeSpan.FromMinutes(1))]));
    }

    internal static ValueTask Reject(HttpContext http, RateLimitLease? lease)
    {
        TimeSpan? retry = lease is not null && lease.TryGetMetadata(MetadataName.RetryAfter, out var value) ? value : null;
        return new ValueTask(ErrorResponses.WriteAsync(http, 429, ErrorDefaults.For(429), retry ?? TimeSpan.FromMinutes(1)));
    }

    /// <summary>Kimliği doğrulanmışsa kullanıcı, değilse ağ anahtarı.</summary>
    internal static string UserKey(HttpContext http) =>
        http.User.Identity?.IsAuthenticated == true && http.User.FindFirstValue(ClaimTypes.NameIdentifier) is { } id
            ? $"u:{id}"
            : $"ip:{ClientNetwork.KeyOf(http)}";

    internal static FixedWindowRateLimiter Fixed(int permits, TimeSpan window) => new(new FixedWindowRateLimiterOptions
    {
        PermitLimit = permits,
        Window = window,
        QueueLimit = 0,
        AutoReplenishment = true,
    });

    private static RateLimitPartition<string> ByIp(HttpContext http, Func<RateLimitOptions, (int Permits, TimeSpan Window)[]> windows) =>
        Partition(http, $"ip:{ClientNetwork.KeyOf(http)}", windows);

    private static RateLimitPartition<string> ByUser(HttpContext http, Func<RateLimitOptions, (int Permits, TimeSpan Window)[]> windows) =>
        Partition(http, UserKey(http), windows);

    private static RateLimitPartition<string> Partition(HttpContext http, string key, Func<RateLimitOptions, (int Permits, TimeSpan Window)[]> windows)
    {
        var options = http.RequestServices.GetRequiredService<IOptions<RateLimitOptions>>().Value;
        if (!options.Enabled)
        {
            return RateLimitPartition.GetNoLimiter(key);
        }

        var configured = windows(options);
        return RateLimitPartition.Get<string>(
            key,
            _ => new CompositeRateLimiter(configured.Select(w => (RateLimiter)Fixed(w.Permits, w.Window)).ToArray()));
    }
}

/// <summary>Dosya yükleme ucunu işaretler: gövde sınırı Uploads:MaxBytes + zarf payına çıkar (öbür uçlarda 1 MB).</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class UploadEndpointAttribute : Attribute;

/// <summary>Değiştiren uçlara, kendi hız politikası yoksa "writes" politikasını ekler (unutulamaz).</summary>
internal sealed class WritesRateLimitConvention : IApplicationModelConvention
{
    private static readonly string[] WriteMethods = ["POST", "PUT", "PATCH", "DELETE"];

    public void Apply(ApplicationModel application)
    {
        foreach (var controller in application.Controllers)
        {
            foreach (var action in controller.Actions)
            {
                Apply(controller, action);
            }
        }
    }

    private static void Apply(ControllerModel controller, ActionModel action)
    {
        var attributes = action.Attributes.Concat(controller.Attributes);
        if (attributes.Any(a => a is EnableRateLimitingAttribute or DisableRateLimitingAttribute))
        {
            return;
        }

        foreach (var selector in action.Selectors)
        {
            var methods = selector.ActionConstraints.OfType<HttpMethodActionConstraint>().SelectMany(c => c.HttpMethods);
            if (methods.Any(m => WriteMethods.Contains(m, StringComparer.OrdinalIgnoreCase)))
            {
                selector.EndpointMetadata.Add(new EnableRateLimitingAttribute(RateLimitPolicies.Writes));
            }
        }
    }
}
