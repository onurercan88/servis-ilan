using ServisIlan.Api.Domain;

namespace ServisIlan.Api.Features.Auth;

// Giriş (istek) nesneleri. Tüm alanlar null olabilir: eksik alan 400 validation_error olarak doğrulayıcıda yakalanır
// (model bağlama varsayılanları, örn. rol için "Company", sessizce kabul edilmesin diye).

public sealed record OtpRequest(string? Phone);

public sealed record LoginRequest(string? Phone, string? Code);

/// <summary>lib/models/registration.dart RegistrationRequest.toJson() + code. staffRole gibi fazladan alanlar yok sayılır.</summary>
public sealed record RegisterRequest(
    UserRole? Role,
    string? FullName,
    string? Phone,
    string? Province,
    string? District,
    string? CompanyName,
    string? ImageUrl,
    DriverInput? Driver,
    HostessInput? Hostess,
    string? Code);

public sealed record DriverInput(VehicleInput? Vehicle, List<LicenseClass>? LicenseClasses, bool? HasSrc, bool? HasPsychotechnic, Experience? Experience);

public sealed record VehicleInput(VehicleType? Type, int? Capacity, int? ModelYear);

public sealed record HostessInput(ServiceAreaInput? PreferredArea, Experience? Experience, TimeOnly? StartTime, TimeOnly? EndTime);

public sealed record ServiceAreaInput(string? Province, List<string>? Districts);

/// <summary>
/// PUT /api/users/me gövdesi: istemci Account.toJson() gönderir. Yalnızca düzenlenebilir alanlar okunur;
/// id, role, phone, createdAt, staffRole (ve company.id) bilerek tanımlı DEĞİLDİR: gelse de yok sayılır.
/// </summary>
public sealed record UpdateAccountRequest(UserInput? User, CompanyInput? Company, DriverInput? Driver, HostessInput? Hostess);

public sealed record UserInput(string? FullName, string? Province, string? District, string? PhotoUrl);

public sealed record CompanyInput(string? Name, string? LogoUrl);

// Çıkış (yanıt) nesneleri: lib/models/account.dart Account.fromJson ile birebir.

public sealed record AuthResponse(string Token, AccountResponse Account);

public sealed record AccountResponse(UserResponse User, CompanyResponse? Company, DriverResponse? Driver, HostessResponse? Hostess);

public sealed record UserResponse(
    Guid Id,
    UserRole Role,
    string FullName,
    string Phone,
    string Province,
    string District,
    string? PhotoUrl,
    DateTimeOffset CreatedAt,
    StaffRole StaffRole);

public sealed record CompanyResponse(Guid Id, string Name, string ContactName, string Province, string District, string? LogoUrl);

public sealed record DriverResponse(
    VehicleResponse? Vehicle,
    IReadOnlyList<LicenseClass> LicenseClasses,
    bool HasSrc,
    bool HasPsychotechnic,
    Experience Experience);

public sealed record VehicleResponse(VehicleType Type, int Capacity, int ModelYear);

public sealed record HostessResponse(ServiceAreaResponse PreferredArea, Experience Experience, TimeOnly StartTime, TimeOnly EndTime);

public sealed record ServiceAreaResponse(string Province, IReadOnlyList<string> Districts);

public sealed record UploadResponse(string Url);
