using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ServisIlan.Api.Infrastructure.RateLimiting;

namespace ServisIlan.Api.Features.Listings;

/// <summary>
/// İlan uçları. Listeleme ve detay herkese açıktır (oturum varsa sahibi/yetkili için ek bilgi gelir); yazma ve telefon açma
/// oturum ister. Tüm yazan uçlara "writes" hız sınırı otomatik uygulanır; telefon açma ayrıca kendi sınırlarına sahiptir.
/// </summary>
[ApiController]
[Route("api/listings")]
public sealed class ListingsController(ListingService listings) : ControllerBase
{
    [HttpGet]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Browse)]
    public async Task<ActionResult<List<ListingResponse>>> List(
        [FromQuery] string? province,
        [FromQuery] bool? featured,
        [FromQuery] int? limit,
        CancellationToken cancellationToken) =>
        await listings.ListAsync(province, featured, limit, cancellationToken);

    [HttpGet("mine")]
    public async Task<ActionResult<List<ListingResponse>>> Mine(CancellationToken cancellationToken) =>
        await listings.MineAsync(cancellationToken);

    [HttpGet("{id:guid}")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Browse)]
    public async Task<ActionResult<ListingResponse>> Get(Guid id, CancellationToken cancellationToken) =>
        await listings.GetAsync(id, cancellationToken);

    [HttpPost]
    public async Task<ActionResult<ListingResponse>> Create([FromBody] ListingRequest request, CancellationToken cancellationToken)
    {
        var created = await listings.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<ListingResponse>> Update(Guid id, [FromBody] ListingRequest request, CancellationToken cancellationToken) =>
        await listings.UpdateAsync(id, request, cancellationToken);

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        await listings.DeleteAsync(id, cancellationToken);
        return NoContent();
    }

    [HttpPost("{id:guid}/unpublish")]
    public async Task<ActionResult<ListingResponse>> Unpublish(Guid id, CancellationToken cancellationToken) =>
        await listings.UnpublishAsync(id, cancellationToken);

    [HttpPost("{id:guid}/renew")]
    public async Task<ActionResult<ListingResponse>> Renew(Guid id, CancellationToken cancellationToken) =>
        await listings.RenewAsync(id, cancellationToken);

    [HttpPost("{id:guid}/reports")]
    public async Task<IActionResult> Report(Guid id, [FromBody] ReportRequest request, CancellationToken cancellationToken)
    {
        await listings.ReportAsync(id, request, cancellationToken);
        return NoContent();
    }

    /// <summary>Telefon yalnızca burada döner. HTTP düzeyinde ham istek sınırı (Contact) + iş kuralı düzeyinde farklı-ilan sınırları (ContactRevealGuard).</summary>
    [HttpGet("{id:guid}/contact")]
    [EnableRateLimiting(RateLimitPolicies.Contact)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<ContactInfoResponse>> Contact(Guid id, CancellationToken cancellationToken) =>
        await listings.ContactAsync(id, cancellationToken);
}
