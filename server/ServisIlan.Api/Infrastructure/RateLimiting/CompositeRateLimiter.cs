using System.Threading.RateLimiting;

namespace ServisIlan.Api.Infrastructure.RateLimiting;

/// <summary>
/// Aynı anahtar için birden çok pencereyi (ör. dakikada 10 VE saatte 60) birlikte uygular.
/// Hepsi izin verirse geçer; biri reddederse onun kira (Retry-After meta verisiyle) döner.
/// </summary>
internal sealed class CompositeRateLimiter(IReadOnlyList<RateLimiter> limiters) : RateLimiter
{
    public override TimeSpan? IdleDuration
    {
        get
        {
            TimeSpan? min = null;
            foreach (var limiter in limiters)
            {
                var idle = limiter.IdleDuration;
                if (idle is null)
                {
                    return null;
                }

                min = min is null || idle < min ? idle : min;
            }

            return min;
        }
    }

    public override RateLimiterStatistics? GetStatistics() => null;

    protected override RateLimitLease AttemptAcquireCore(int permitCount)
    {
        var acquired = new List<RateLimitLease>(limiters.Count);
        foreach (var limiter in limiters)
        {
            var lease = limiter.AttemptAcquire(permitCount);
            if (!lease.IsAcquired)
            {
                foreach (var previous in acquired)
                {
                    previous.Dispose();
                }

                return lease;
            }

            acquired.Add(lease);
        }

        return new CompositeLease(acquired);
    }

    protected override ValueTask<RateLimitLease> AcquireAsyncCore(int permitCount, CancellationToken cancellationToken) =>
        ValueTask.FromResult(AttemptAcquireCore(permitCount));

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var limiter in limiters)
            {
                limiter.Dispose();
            }
        }

        base.Dispose(disposing);
    }

    private sealed class CompositeLease(List<RateLimitLease> leases) : RateLimitLease
    {
        public override bool IsAcquired => true;

        public override IEnumerable<string> MetadataNames => [];

        public override bool TryGetMetadata(string metadataName, out object? metadata)
        {
            metadata = null;
            return false;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (var lease in leases)
                {
                    lease.Dispose();
                }
            }

            base.Dispose(disposing);
        }
    }
}
