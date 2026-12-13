using ServisIlan.Api.Domain;

namespace ServisIlan.Api.Features.Listings;

/// <summary>
/// Aramada kullanılan Türkçe etiketler (lib/models/enums.dart ListingType.label ve VehicleType.label ile aynı). İstemci mock aramasının
/// metin havuzuna tür etiketleri de girer ("şoför" yazınca "Şoför aranıyor" ilanları bulunur); sunucu aynı davranışı korur.
/// </summary>
public static class ListingLabels
{
    public static string Of(ListingType type) => type switch
    {
        ListingType.VehicleWanted => "Araç aranıyor",
        ListingType.DriverWanted => "Şoför aranıyor",
        ListingType.HostessWanted => "Hostes aranıyor",
        ListingType.VehicleSeeking => "Aracımla iş arıyorum",
        ListingType.DriverSeeking => "Şoförüm, iş arıyorum",
        ListingType.HostessSeeking => "Hostesim, iş arıyorum",
        _ => type.ToString(),
    };

    public static string Of(VehicleType type) => type switch
    {
        VehicleType.Minibus => "Minibüs",
        VehicleType.Midibus => "Midibüs",
        VehicleType.Bus => "Otobüs",
        VehicleType.Vip => "VIP",
        VehicleType.Car => "Otomobil",
        VehicleType.Other => "Diğer",
        _ => type.ToString(),
    };

    /// <summary>"İstanbul / Kadıköy, Ataşehir" ya da "İstanbul (tüm ilçeler)" (service_area.dart ServiceArea.full).</summary>
    public static string Area(string province, IReadOnlyCollection<string> districts) =>
        districts.Count == 0 ? $"{province} (tüm ilçeler)" : $"{province} / {string.Join(", ", districts)}";
}
