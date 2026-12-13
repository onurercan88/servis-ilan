using Microsoft.AspNetCore.Mvc;

namespace ServisIlan.Api.Features.Auth;

/// <summary>Oturum açmış kullanıcının kendi hesabı. PUT güncel hesabın TAMAMINI döndürür (204 değil).</summary>
[ApiController]
[Route("api/users/me")]
public sealed class UsersController(AccountService accounts) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<AccountResponse>> Get(CancellationToken cancellationToken) =>
        await accounts.GetAsync(cancellationToken);

    [HttpPut]
    public async Task<ActionResult<AccountResponse>> Put([FromBody] UpdateAccountRequest request, CancellationToken cancellationToken) =>
        await accounts.UpdateAsync(request, cancellationToken);

    /// <summary>KVKK: hesap ve kişisel veriler silinir (ayrıntı: AccountService.DeleteAsync).</summary>
    [HttpDelete]
    public async Task<IActionResult> Delete(CancellationToken cancellationToken)
    {
        await accounts.DeleteAsync(cancellationToken);
        return NoContent();
    }
}
