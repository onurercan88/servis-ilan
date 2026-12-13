using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ServisIlan.Api.Features.Auth;
using ServisIlan.Api.Infrastructure.Auth;

namespace ServisIlan.Api.Features.Moderation;

/// <summary>Yönetici uçları (yalnızca yönetici). PUT'a "writes" hız sınırı otomatik uygulanır; arama ayrıca saatlik kotaya tabidir.</summary>
[ApiController]
[Route("api/admin")]
[Authorize(Policy = AuthPolicies.Admin)]
public sealed class AdminController(StaffAdminService admin) : ControllerBase
{
    [HttpGet("moderators")]
    public async Task<ActionResult<List<UserResponse>>> Moderators(CancellationToken cancellationToken) =>
        await admin.ModeratorsAsync(cancellationToken);

    [HttpGet("users")]
    public async Task<ActionResult<List<AccountResponse>>> Users([FromQuery] string? query, CancellationToken cancellationToken) =>
        await admin.SearchUsersAsync(query, cancellationToken);

    [HttpPut("users/{id:guid}/moderator")]
    public async Task<ActionResult<UserResponse>> SetModerator(Guid id, [FromBody] SetModeratorRequest? request, CancellationToken cancellationToken) =>
        await admin.SetModeratorAsync(id, request, cancellationToken);
}
