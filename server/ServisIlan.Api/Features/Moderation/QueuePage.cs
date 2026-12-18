using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Infrastructure.Errors;

namespace ServisIlan.Api.Features.Moderation;

/// <summary>
/// Moderasyon kuyruklarının (onay bekleyen ilanlar, şikâyetli ilanlar) sayfalama sorgusu: <c>limit</c>, <c>offset</c>, <c>order</c>.
/// Hiçbiri verilmezse eski davranış sürer: en eskiden yeniye, en çok Abuse:Http:MaxListLimit satır. Geçersiz değer sessizce
/// düzeltilmez, 400 döner (negatif <c>offset</c>, 1'den küçük <c>limit</c>, bilinmeyen <c>order</c>); tavandan büyük
/// <c>limit</c> ise tüm liste uçlarındaki gibi <see cref="Paging.Clamp"/> ile tavana indirilir.
/// </summary>
/// <param name="Take">Bu istekte en çok kaç satır dönecek.</param>
/// <param name="Skip">Baştan atlanacak satır sayısı.</param>
/// <param name="Newest"><c>order=newest</c>: sıralama ters çevrilir; sayfalar <c>oldest</c> sıralamasının aynası olur.</param>
internal readonly record struct QueuePage(int Take, int Skip, bool Newest)
{
    public const string Oldest = "oldest";
    public const string NewestOrder = "newest";

    public static QueuePage From(Paging paging, int? limit, int? offset, string? order)
    {
        if (offset is < 0)
        {
            throw ApiException.Validation("offset sıfır ya da daha büyük olmalıdır.");
        }

        if (limit is < 1)
        {
            throw ApiException.Validation("limit en az 1 olmalıdır.");
        }

        var newest = false;
        if (!string.IsNullOrWhiteSpace(order))
        {
            if (string.Equals(order, NewestOrder, StringComparison.Ordinal))
            {
                newest = true;
            }
            else if (!string.Equals(order, Oldest, StringComparison.Ordinal))
            {
                throw ApiException.Validation("order yalnızca oldest ya da newest olabilir.");
            }
        }

        // limit verilmezse eski davranış: tavan kadar satır (bu uçta "varsayılan sayfa" yoktur, eski istemci kuyruğu tavana kadar bekler).
        var take = paging.Clamp(limit ?? int.MaxValue);
        return new QueuePage(take, offset ?? 0, newest);
    }
}
