using System.Security.Claims;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Json;

namespace ServisIlan.Api.Infrastructure.Auth;

public static class AppClaims
{
    public const string Role = "app_role";
    public const string StaffRole = "staff_role";
    public const string Scheme = "Bearer";
}

public static class AuthPolicies
{
    /// <summary>Moderatör veya yönetici.</summary>
    public const string Staff = "Staff";

    /// <summary>Yalnızca yönetici.</summary>
    public const string Admin = "Admin";
}

/// <summary>
/// İstekteki oturum açmış kullanıcı. Bilgi, BU İSTEKTE veritabanından okunmuş kayıttan gelir
/// (kimlik işleyicisi istek başına bir kez okur); istemcinin gönderdiği hiçbir alan güvenilmez.
/// </summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    /// <summary>Oturum yoksa null.</summary>
    Guid? UserId { get; }

    /// <summary>Oturum yoksa 401 fırlatır; [Authorize] arkasındaki kodda kullanın.</summary>
    Guid RequiredUserId { get; }

    UserRole? Role { get; }
    StaffRole StaffRole { get; }

    bool IsStaff { get; }
    bool IsAdmin { get; }
}

internal sealed class CurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public Guid? UserId => IsAuthenticated && Guid.TryParse(Principal!.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public Guid RequiredUserId => UserId ?? throw ApiException.Unauthorized();

    public UserRole? Role => IsAuthenticated && EnumNames<UserRole>.TryParse(Principal!.FindFirstValue(AppClaims.Role), out var role) ? role : null;

    public StaffRole StaffRole => IsAuthenticated && EnumNames<StaffRole>.TryParse(Principal!.FindFirstValue(AppClaims.StaffRole), out var role) ? role : StaffRole.None;

    public bool IsStaff => StaffRole.CanModerate();

    public bool IsAdmin => StaffRole.IsAdmin();
}
