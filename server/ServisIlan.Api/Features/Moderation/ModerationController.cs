using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using ServisIlan.Api.Features.Listings;
using ServisIlan.Api.Infrastructure.Auth;

namespace ServisIlan.Api.Features.Moderation;

/// <summary>
/// Onay kuyruğu (moderatör ve yönetici). Yetki politikası yanında servis de yetkiyi denetler; rol her istekte veritabanından okunur.
/// POST uçlarına "writes" hız sınırı otomatik uygulanır.
/// </summary>
[ApiController]
[Route("api/moderation")]
[Authorize(Policy = AuthPolicies.Staff)]
public sealed class ModerationController(ModerationService moderation) : ControllerBase
{
    /// <summary>Onay bekleyen ilanlar, en eskiden yeniye. <c>status</c> yoksa ya da <c>pending</c> ise; başka değer 400.</summary>
    [HttpGet("listings")]
    public async Task<ActionResult<List<ListingResponse>>> List([FromQuery] string? status, CancellationToken cancellationToken) =>
        await moderation.PendingAsync(status, cancellationToken);

    [HttpGet("count")]
    public async Task<ActionResult<PendingCountResponse>> Count(CancellationToken cancellationToken) =>
        await moderation.CountAsync(cancellationToken);

    /// <summary>Gövde isteğe bağlıdır (istemci göndermez); yalnızca "submittedAt" okunur.</summary>
    [HttpPost("listings/{id:guid}/approve")]
    public async Task<ActionResult<ListingResponse>> Approve(
        Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ApproveRequest? request,
        CancellationToken cancellationToken) =>
        await moderation.ApproveAsync(id, request, cancellationToken);

    [HttpPost("listings/{id:guid}/reject")]
    public async Task<ActionResult<ListingResponse>> Reject(
        Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RejectRequest? request,
        CancellationToken cancellationToken) =>
        await moderation.RejectAsync(id, request, cancellationToken);
}
