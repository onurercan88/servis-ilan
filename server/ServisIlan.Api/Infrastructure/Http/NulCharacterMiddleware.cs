using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.RateLimiting;

namespace ServisIlan.Api.Infrastructure.Http;

/// <summary>
/// Adreste (yol ve sorgu dizesi) U+0000 (NUL) karakteri varsa isteği veritabanına inmeden 400 yapar. PostgreSQL metne NUL
/// yazamaz ve karşılaştıramaz (22021); arama, liste ve yönetici sorgusu parametreleri bu yüzden 500 verirdi. Gövdedeki metinler
/// <see cref="Json.NoNulStringConverter"/> ile aynı kuralı taşır.
/// Görsel sunma ucu (<c>/uploads/{ad}</c>, Media politikası) KAPSAM DIŞIDIR: veritabanına inmez, sorgu dizesini hiç kullanmaz ve ad
/// geçersizse (NUL dahil) kendisi 404 verir; burada 400 yazılsaydı istek hız sınırlayıcıya ulaşmadan biter ve (erken sınır bu ucu
/// saymadığından) hiçbir sayaca yazılmazdı.
/// </summary>
public sealed class NulCharacterMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.GetEndpoint().IsMediaEndpoint() && HasNul(context.Request))
        {
            await ErrorResponses.WriteAsync(context, 400, new ApiError(ErrorCodes.ValidationError, ValidationResponses.InvalidCharacters));
            return;
        }

        await next(context);
    }

    // Kestrel yolu ve sorgu değerlerini yüzde çözümlemesinden sonra verir: %00 burada '\0' olarak görünür.
    private static bool HasNul(HttpRequest request)
    {
        if (request.Path.HasValue && request.Path.Value!.Contains('\0'))
        {
            return true;
        }

        foreach (var (key, values) in request.Query)
        {
            if (key.Contains('\0'))
            {
                return true;
            }

            foreach (var value in values)
            {
                if (value is not null && value.Contains('\0'))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
