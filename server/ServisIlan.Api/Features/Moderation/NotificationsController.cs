using Microsoft.AspNetCore.Mvc;

namespace ServisIlan.Api.Features.Moderation;

/// <summary>
/// Uygulama içi bildirimler (oturum şart; herkes yalnızca kendininkini görür). Yazan uçlara "writes" hız sınırı otomatik uygulanır.
/// </summary>
[ApiController]
[Route("api/notifications")]
public sealed class NotificationsController(NotificationFeedService notifications) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<NotificationResponse>>> List([FromQuery] int? limit, CancellationToken cancellationToken) =>
        await notifications.ListAsync(limit, cancellationToken);

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken cancellationToken)
    {
        await notifications.MarkReadAsync(id, cancellationToken);
        return NoContent();
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllRead(CancellationToken cancellationToken)
    {
        await notifications.MarkAllReadAsync(cancellationToken);
        return NoContent();
    }
}
