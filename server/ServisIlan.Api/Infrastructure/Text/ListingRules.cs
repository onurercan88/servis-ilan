namespace ServisIlan.Api.Infrastructure.Text;

/// <summary>İlanlarla ilgili sabit iş kuralları (istemcideki sabitlerle aynı).</summary>
public static class ListingRules
{
    /// <summary>İlan, onaylandığı andan itibaren bu süre yayında kalır.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(14);

    /// <summary>"Yeni" rozeti ve onlyNew süzgeci penceresi (search_filter.dart newListingWindow).</summary>
    public static readonly TimeSpan NewWindow = TimeSpan.FromDays(3);

    /// <summary>Red sebebi (kırpıldıktan sonra) uzunluk sınırları (validators.dart).</summary>
    public const int RejectionReasonMinLength = 5;
    public const int RejectionReasonMaxLength = 300;
}
