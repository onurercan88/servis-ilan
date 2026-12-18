using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using ServisIlan.Api.Features.Listings;
using ServisIlan.Api.Infrastructure.Auth;

namespace ServisIlan.Api.Features.Moderation;

/// <summary>
/// Onay kuyruğu, şikâyetler ve yayından kaldırma (moderatör ve yönetici). Yetki politikası yanında servis de yetkiyi denetler; rol her istekte veritabanından okunur.
/// POST uçlarına "writes" hız sınırı otomatik uygulanır.
/// </summary>
[ApiController]
[Route("api/moderation")]
[Authorize(Policy = AuthPolicies.Staff)]
public sealed class ModerationController(ModerationService moderation, ReportReviewService reports) : ControllerBase
{
    /// <summary>
    /// Onay bekleyen ilanlar, varsayılan en eskiden yeniye. <c>status</c> yoksa ya da <c>pending</c> ise; başka değer 400.
    /// İsteğe bağlı sayfalama: <c>limit</c> (en çok 200), <c>offset</c>, <c>order=oldest|newest</c>; verilmezse yanıt değişmez.
    /// </summary>
    [HttpGet("listings")]
    public async Task<ActionResult<List<ListingResponse>>> List(
        [FromQuery] string? status,
        [FromQuery] int? limit,
        [FromQuery] int? offset,
        [FromQuery] string? order,
        CancellationToken cancellationToken) =>
        await moderation.PendingAsync(status, limit, offset, order, cancellationToken);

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

    /// <summary>Onaylı ilanı yayından kaldırır: ilan "rejected" olur, sebep sahibine bildirilir, açık şikâyetleri kapanır.</summary>
    [HttpPost("listings/{id:guid}/remove")]
    public async Task<ActionResult<ListingResponse>> Remove(
        Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RemoveRequest? request,
        CancellationToken cancellationToken) =>
        await moderation.RemoveAsync(id, request, cancellationToken);

    /// <summary>
    /// Açık şikâyeti olan yayınlanmış ilanlar; varsayılan en uzun süredir bekleyen önce. İsteğe bağlı sayfalama:
    /// <c>limit</c> (en çok 200), <c>offset</c>, <c>order=oldest|newest</c>; verilmezse yanıt değişmez.
    /// </summary>
    [HttpGet("reports")]
    public async Task<ActionResult<List<ReportedListingResponse>>> Reports(
        [FromQuery] int? limit,
        [FromQuery] int? offset,
        [FromQuery] string? order,
        CancellationToken cancellationToken) =>
        await reports.OpenAsync(limit, offset, order, cancellationToken);

    /// <summary>Açık şikâyeti olan ilan sayısı: { "count": 2 }.</summary>
    [HttpGet("reports/count")]
    public async Task<ActionResult<PendingCountResponse>> ReportCount(CancellationToken cancellationToken) =>
        await reports.CountAsync(cancellationToken);

    [HttpPost("listings/{id:guid}/reports/dismiss")]
    public async Task<IActionResult> DismissReports(
        Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] DismissReportsRequest? request,
        CancellationToken cancellationToken)
    {
        await reports.DismissAsync(id, request, cancellationToken);
        return NoContent();
    }
}
