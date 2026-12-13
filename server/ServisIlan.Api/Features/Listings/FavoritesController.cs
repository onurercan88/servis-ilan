using Microsoft.AspNetCore.Mvc;

namespace ServisIlan.Api.Features.Listings;

/// <summary>Favoriler (oturum sahibine özel).</summary>
[ApiController]
[Route("api/favorites")]
public sealed class FavoritesController(FavoritesService favorites) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<ListingResponse>>> List(CancellationToken cancellationToken) =>
        await favorites.ListAsync(cancellationToken);

    [HttpGet("ids")]
    public async Task<ActionResult<List<Guid>>> Ids(CancellationToken cancellationToken) =>
        await favorites.IdsAsync(cancellationToken);

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Add(Guid id, CancellationToken cancellationToken)
    {
        await favorites.AddAsync(id, cancellationToken);
        return NoContent();
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Remove(Guid id, CancellationToken cancellationToken)
    {
        await favorites.RemoveAsync(id, cancellationToken);
        return NoContent();
    }
}
