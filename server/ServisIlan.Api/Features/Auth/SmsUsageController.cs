using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Sms;

namespace ServisIlan.Api.Features.Auth;

/// <summary>Yönetici için SMS kullanım özeti: yalnızca sayılar; telefon, ağ ya da kod İÇERMEZ.</summary>
[ApiController]
[Route("api/admin/sms-usage")]
[Authorize(Policy = AuthPolicies.Admin)]
public sealed class SmsUsageController(ISmsUsageReporter reporter) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<SmsUsageSnapshot>> Get(CancellationToken cancellationToken) =>
        await reporter.GetAsync(cancellationToken);
}
