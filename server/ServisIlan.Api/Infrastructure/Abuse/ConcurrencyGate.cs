namespace ServisIlan.Api.Infrastructure.Abuse;

/// <summary>
/// Aynı anda çalışabilecek işlem sayısını sınırlayan kapı. Kapı doluysa çağıran BAĞLANTI YA DA KİLİT TUTMADAN, bellekte
/// bekler; bekleyen sayısı da <c>maxWaiting</c>'e ulaştıysa ya da bekleme süresi dolduysa BEKLETİLMEDEN reddedilir. Böylece tek bir
/// kilitte sıralanan bir iş (ör. OTP sınır denetimi) için gelen sel, veritabanı havuzunu doldurmaz.
/// Kullanım: <c>if (await gate.TryEnterAsync(...)) { try { ... } finally { gate.Exit(); } }</c>
/// </summary>
internal sealed class ConcurrencyGate(int capacity, int maxWaiting)
{
    private readonly SemaphoreSlim slots = new(capacity, capacity);
    private int waiting;

    /// <summary>İçeride çalışan sayısı (test ve izleme için).</summary>
    public int Running => capacity - slots.CurrentCount;

    /// <summary>Kapıda bekleyen sayısı (test ve izleme için).</summary>
    public int Waiting => Volatile.Read(ref waiting);

    /// <returns>true: kapıdan geçildi, iş bitince <see cref="Exit"/> çağrılmalı. false: kuyruk dolu ya da süre doldu.</returns>
    /// <exception cref="OperationCanceledException">Çağıranın iptal belirteci beklerken tetiklenirse.</exception>
    public async Task<bool> TryEnterAsync(TimeSpan maxWait, CancellationToken cancellationToken)
    {
        if (slots.Wait(0, CancellationToken.None))
        {
            return true;
        }

        if (Interlocked.Increment(ref waiting) > maxWaiting)
        {
            Interlocked.Decrement(ref waiting);
            return false;
        }

        try
        {
            return await slots.WaitAsync(maxWait, cancellationToken);
        }
        finally
        {
            Interlocked.Decrement(ref waiting);
        }
    }

    public void Exit() => slots.Release();
}
