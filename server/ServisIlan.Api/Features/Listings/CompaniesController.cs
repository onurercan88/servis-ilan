using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ServisIlan.Api.Features.Auth;
using ServisIlan.Api.Infrastructure.RateLimiting;

namespace ServisIlan.Api.Features.Listings;

/// <summary>Herkese açık firma profili ve ilanları.</summary>
[ApiController]
[Route("api/companies")]
[AllowAnonymous]
[EnableRateLimiting(RateLimitPolicies.Browse)]
public sealed class CompaniesController(CompanyService companies) : ControllerBase
{
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<CompanyResponse>> Get(Guid id, CancellationToken cancellationToken) =>
        await companies.GetAsync(id, cancellationToken);

    [HttpGet("{id:guid}/listings")]
    public async Task<ActionResult<List<ListingResponse>>> Listings(Guid id, [FromQuery] int? limit, CancellationToken cancellationToken) =>
        await companies.ListingsAsync(id, limit, cancellationToken);
}
