using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Infrastructure.Options;

namespace ServisIlan.Api.Infrastructure.RateLimiting;

/// <summary>
/// Kimlik denetiminden ÖNCE çalışan ucuz savunma: IP başına genel sınır. Kimlik işleyicisi veritabanına gittiği için
/// tarama/sel saldırıları ona ulaşmadan kesilir. Adlandırılmış (kullanıcıya özgü) politikalar kimlik denetiminden sonra
/// UseRateLimiter'da uygulanır.
///
/// Burada telefon başına sayaç YOKTUR: yalnızca numarayı bilen biri, SMS harcamadan (bozuk ya da IP sınırına takılan
/// istekle) o numaranın hakkını her ağdan bitirebilirdi. Numara başına sınır yalnızca gerçekten SMS isteğine dönüşen
/// işlemde, PostgreSQL'de uygulanır (ISmsDispatcher).
/// </summary>
public sealed class EarlyRateLimitMiddleware(RequestDelegate next, IOptions<RateLimitOptions> options)
{
    private readonly PartitionedRateLimiter<string> general = PartitionedRateLimiter.Create<string, string>(
        key => RateLimitPartition.Get(key, _ => RateLimitPolicies.Fixed(options.Value.General.IpPerMinute, TimeSpan.FromMinutes(1))));

    public async Task InvokeAsync(HttpContext context)
    {
        var endpoint = context.GetEndpoint();
        // Muaf uç (sağlık) ve kendi geniş sınırı olan görsel ucu (Media) genel IP sınırına sayılmaz.
        if (!options.Value.Enabled ||
            endpoint?.Metadata.GetMetadata<DisableRateLimitingAttribute>() is not null ||
            endpoint.IsMediaEndpoint())
        {
            await next(context);
            return;
        }

        using (var lease = general.AttemptAcquire(ClientNetwork.KeyOf(context)))
        {
            if (!lease.IsAcquired)
            {
                await RateLimitPolicies.Reject(context, lease);
                return;
            }
        }

        await next(context);
    }
}
