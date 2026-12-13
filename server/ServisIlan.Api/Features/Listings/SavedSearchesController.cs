using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ServisIlan.Api.Features.Listings;

/// <summary>Oturum sahibinin arama alarmları. POST ve DELETE'e "writes" hız sınırı otomatik uygulanır.</summary>
[ApiController]
[Route("api/saved-searches")]
[Authorize]
public sealed class SavedSearchesController(SavedSearchService searches) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<SavedSearchResponse>>> List(CancellationToken cancellationToken) =>
        await searches.ListAsync(cancellationToken);

    [HttpPost]
    public async Task<ActionResult<SavedSearchResponse>> Create(SavedSearchCriteria? criteria, CancellationToken cancellationToken) =>
        await searches.CreateAsync(criteria, cancellationToken);

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        await searches.DeleteAsync(id, cancellationToken);
        return NoContent();
    }
}
