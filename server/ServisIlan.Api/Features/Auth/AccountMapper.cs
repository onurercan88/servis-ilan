using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;

namespace ServisIlan.Api.Features.Auth;

/// <summary>
/// Hesap (kullanıcı + türüne ait profil) → istemcinin okuduğu JSON (lib/models/account.dart ile birebir).
/// Firma hesabında kullanıcının photoUrl'ü null'dır; görsel company.logoUrl'dedir (istemci mock'uyla aynı).
/// Telefon, sahibinin kendi hesabında 10 haneli (5XXXXXXXXX) döner.
/// </summary>
internal static class AccountMapper
{
    public static IQueryable<User> WithProfile(this IQueryable<User> users) =>
        users.Include(u => u.Company).Include(u => u.Vehicle).Include(u => u.Driver).Include(u => u.Hostess);

    public static AccountResponse ToResponse(User user)
    {
        var isCompany = user.Role == UserRole.Company;
        return new AccountResponse(
            new UserResponse(
                user.Id,
                user.Role,
                user.FullName,
                user.Phone,
                user.Province,
                user.District,
                isCompany ? null : user.PhotoUrl,
                user.CreatedAt,
                user.StaffRole),
            isCompany && user.Company is { } company
                ? new CompanyResponse(company.Id, company.Name, company.ContactName, company.Province, company.District, company.LogoUrl)
                : null,
            user.Role == UserRole.Driver && user.Driver is { } driver
                ? new DriverResponse(
                    user.Vehicle is { } vehicle ? new VehicleResponse(vehicle.Type, vehicle.Capacity, vehicle.ModelYear) : null,
                    driver.LicenseClasses,
                    driver.HasSrc,
                    driver.HasPsychotechnic,
                    driver.Experience)
                : null,
            user.Role == UserRole.Hostess && user.Hostess is { } hostess
                ? new HostessResponse(
                    new ServiceAreaResponse(hostess.PreferredProvince, hostess.PreferredDistricts),
                    hostess.Experience,
                    hostess.StartTime,
                    hostess.EndTime)
                : null);
    }
}
