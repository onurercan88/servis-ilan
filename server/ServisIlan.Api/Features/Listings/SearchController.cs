using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ServisIlan.Api.Infrastructure.RateLimiting;

namespace ServisIlan.Api.Features.Listings;

/// <summary>Arama (herkese açık).</summary>
[ApiController]
[Route("api/search")]
public sealed class SearchController(ListingSearchService search) : ControllerBase
{
    /// <summary>Parametre adları lib/models/search_filter.dart SearchFilter.toQuery ile aynıdır; "district" tekrarlanır.</summary>
    [HttpGet("listings")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Browse)]
    public async Task<ActionResult<List<ListingResponse>>> Listings(
        [FromQuery] string? q,
        [FromQuery] string? type,
        [FromQuery] string? province,
        [FromQuery(Name = "district")] string[]? districts,
        [FromQuery] string? vehicleType,
        [FromQuery] int? capacityMin,
        [FromQuery] int? capacityMax,
        [FromQuery] string? timeBand,
        [FromQuery] string? experience,
        [FromQuery] bool? onlyNew,
        [FromQuery] int? salaryMin,
        [FromQuery] int? salaryMax,
        [FromQuery] int? limit,
        CancellationToken cancellationToken) =>
        await search.SearchAsync(
            new SearchCriteria(q, type, province, districts, vehicleType, capacityMin, capacityMax, timeBand, experience, onlyNew, salaryMin, salaryMax, limit),
            cancellationToken);
}
