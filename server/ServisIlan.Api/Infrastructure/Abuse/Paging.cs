using Microsoft.Extensions.Options;
using ServisIlan.Api.Infrastructure.Options;

namespace ServisIlan.Api.Infrastructure.Abuse;

/// <summary>
/// Liste uçlarında limit tavanı. Tüm liste uçları (ilanlar, arama, favoriler, bildirimler, yönetim) sonucu
/// <see cref="Clamp"/> ile sınırlamalıdır; istemci ne isterse istesin en çok Abuse:Http:MaxListLimit döner.
/// </summary>
public sealed class Paging(IOptions<AbuseOptions> options)
{
    /// <summary>Verilmemişse varsayılan, 1'den küçükse varsayılan, tavandan büyükse tavan.</summary>
    public int Clamp(int? requested)
    {
        var http = options.Value.Http;
        return requested switch
        {
            null or < 1 => http.DefaultListLimit,
            var value when value > http.MaxListLimit => http.MaxListLimit,
            var value => value.Value,
        };
    }
}
