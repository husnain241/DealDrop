using DealDrop.Api.Security;
using DealDrop.Application.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DealDrop.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
public sealed class AuthController(AccountService accounts) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost("register")]
    [PublicCredentialRequest]
    [RequestSizeLimit(AuthAbuseLimits.RequestBytes)]
    public async Task<ActionResult<AccountDto>> Register(RegistrationRequest request, CancellationToken cancellationToken)
    {
        var limits = HttpContext.RequestServices.GetRequiredService<AuthAbuseLimits>();
        limits.CheckIdentifier(request.Email);
        using var slot = limits.AcquireHashSlot();
        var user = await accounts.RegisterAsync(request.FullName, request.Email, request.Password, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, user);
    }

    [AllowAnonymous]
    [HttpPost("login")]
    [PublicCredentialRequest]
    [RequestSizeLimit(AuthAbuseLimits.RequestBytes)]
    public async Task<ActionResult<AccountDto>> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        var limits = HttpContext.RequestServices.GetRequiredService<AuthAbuseLimits>();
        limits.CheckIdentifier(request.Email);
        using var slot = limits.AcquireHashSlot();
        var session = await accounts.LoginAsync(request.Email, request.Password, cancellationToken);
        SessionCookies.Append(Response, session);
        return Ok(session.User);
    }

    [Authorize]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        await accounts.LogoutAsync(SessionCookies.Read(Request), cancellationToken);
        SessionCookies.Clear(Response);
        return NoContent();
    }

    [Authorize]
    [HttpGet("me")]
    public ActionResult<AccountDto> Me() => Ok(HttpContext.Features.Get<ActiveSession>()!.User);

    [AllowAnonymous]
    [HttpGet("csrf")]
    public IActionResult Csrf()
    {
        HttpContext.RequestServices.GetRequiredService<BrowserAntiforgery>().Issue(HttpContext);
        return NoContent();
    }

    public sealed record RegistrationRequest(string? FullName, string? Email, string? Password);
    public sealed record LoginRequest(string? Email, string? Password);
}
