using System.Collections.Concurrent;
using ServisIlan.Api.Infrastructure.Sms;

namespace ServisIlan.Api.Tests.Infrastructure;

/// <summary>Gerçek SMS göndermez; gönderilen kodları yakalar. Hata benzetimi için <see cref="FailWith"/>.</summary>
public sealed class FakeSmsSender : ISmsSender
{
    private readonly ConcurrentQueue<(string Phone, string Code)> sent = new();

    public IReadOnlyList<(string Phone, string Code)> Sent => sent.ToArray();

    public int Count => sent.Count;

    /// <summary>Doluysa her gönderim bu istisnayı fırlatır.</summary>
    public Exception? FailWith { get; set; }

    /// <summary>Doluysa gönderim sırasında (kayıttan önce) beklenir: "sağlayıcıya istek gitti, yanıt bekleniyor" anı.</summary>
    public Func<CancellationToken, Task>? WhileSending { get; set; }

    public async Task SendOtpAsync(string phone, string code, CancellationToken cancellationToken)
    {
        if (FailWith is not null)
        {
            throw FailWith;
        }

        if (WhileSending is { } wait)
        {
            await wait(cancellationToken);
        }

        sent.Enqueue((phone, code));
    }

    /// <summary>Telefona gönderilen son kod; yoksa null.</summary>
    public string? LastCodeFor(string phone) => sent.Where(s => s.Phone == phone).Select(s => s.Code).LastOrDefault();

    public void Clear() => sent.Clear();
}
