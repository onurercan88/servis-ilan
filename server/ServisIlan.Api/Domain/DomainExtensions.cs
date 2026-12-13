namespace ServisIlan.Api.Domain;

public static class ListingTypeExtensions
{
    /// <summary>Eleman/araç arayan ilan mı (firma ilanı)?</summary>
    public static bool IsWanted(this ListingType type) =>
        type is ListingType.VehicleWanted or ListingType.DriverWanted or ListingType.HostessWanted;

    /// <summary>Araç bilgisi içeren ilan mı?</summary>
    public static bool HasVehicle(this ListingType type) =>
        type is ListingType.VehicleWanted or ListingType.VehicleSeeking;

    /// <summary>Hesap türüne göre açılabilecek ilan tipleri (ListingType.allowedFor).</summary>
    public static IReadOnlyList<ListingType> AllowedFor(UserRole role) => role switch
    {
        UserRole.Company => [ListingType.VehicleWanted, ListingType.DriverWanted, ListingType.HostessWanted],
        UserRole.Driver => [ListingType.VehicleSeeking, ListingType.DriverSeeking],
        UserRole.Hostess => [ListingType.HostessSeeking],
        _ => [],
    };
}

public static class StaffRoleExtensions
{
    /// <summary>İlan onaylayıp reddedebilir (moderatör ve yönetici).</summary>
    public static bool CanModerate(this StaffRole role) => role is StaffRole.Moderator or StaffRole.Admin;

    public static bool IsAdmin(this StaffRole role) => role == StaffRole.Admin;
}

public static class TimeBands
{
    /// <summary>Başlangıç saatinin dilimi: 05-09 sabah, 09-16 gündüz, 16-22 akşam, 22-05 gece.</summary>
    public static TimeBand FromStart(TimeOnly start)
    {
        var minute = start.Hour * 60 + start.Minute;
        return minute switch
        {
            >= 5 * 60 and < 9 * 60 => TimeBand.Morning,
            >= 9 * 60 and < 16 * 60 => TimeBand.Day,
            >= 16 * 60 and < 22 * 60 => TimeBand.Evening,
            _ => TimeBand.Night,
        };
    }
}
