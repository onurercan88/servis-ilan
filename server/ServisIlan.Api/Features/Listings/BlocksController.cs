using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ServisIlan.Api.Features.Listings;

/// <summary>Oturum sahibinin engellediği kullanıcılar. PUT ve DELETE'e "writes" hız sınırı otomatik uygulanır.</summary>
[ApiController]
[Route("api/blocks")]
[Authorize]
public sealed class BlocksController(UserBlockService blocks) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<BlockedUserResponse>>> List(CancellationToken cancellationToken) =>
        await blocks.ListAsync(cancellationToken);

    [HttpPut("{userId:guid}")]
    public async Task<IActionResult> Block(Guid userId, CancellationToken cancellationToken)
    {
        await blocks.BlockAsync(userId, cancellationToken);
        return NoContent();
    }

    [HttpDelete("{userId:guid}")]
    public async Task<IActionResult> Unblock(Guid userId, CancellationToken cancellationToken)
    {
        await blocks.UnblockAsync(userId, cancellationToken);
        return NoContent();
    }
}
