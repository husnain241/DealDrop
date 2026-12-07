using System.Security.Claims;
using DealDrop.Api.Security;
using DealDrop.Application.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DealDrop.Api.Controllers;

[ApiController]
[Route("api/v1/users")]
[Authorize(Policy = AccessPolicies.AdminOnly)]
public sealed class UsersController(AccountService accounts) : ControllerBase
{
    private Guid ActorId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public Task<AccountPage> List(CancellationToken cancellationToken, int page = 1, int pageSize = 20,
        string? role = null, bool? isActive = null) => accounts.ListAsync(page, pageSize, role, isActive, cancellationToken);

    [HttpGet("{id:guid}")]
    public Task<AccountDto> Get(Guid id, CancellationToken cancellationToken) => accounts.GetAsync(id, cancellationToken);

    [HttpPost("staff")]
    [RequestSizeLimit(AuthAbuseLimits.RequestBytes)]
    public async Task<ActionResult<AccountDto>> CreateStaff(StaffRequest request, CancellationToken cancellationToken)
    {
        using var slot = HttpContext.RequestServices.GetRequiredService<AuthAbuseLimits>().AcquireHashSlot();
        var user = await accounts.CreateStaffAsync(ActorId, request.FullName, request.Email, request.Password, request.Role,
            cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = user.Id }, user);
    }

    [HttpPatch("{id:guid}/role")]
    public Task<AccountDto> SetRole(Guid id, RoleRequest request, CancellationToken cancellationToken) =>
        accounts.SetRoleAsync(ActorId, id, request.Role, cancellationToken);

    [HttpPatch("{id:guid}/status")]
    public Task<AccountDto> SetStatus(Guid id, StatusRequest request, CancellationToken cancellationToken) =>
        accounts.SetStatusAsync(ActorId, id, request.IsActive ?? throw AccountValidation.Invalid("Specify isActive."),
            cancellationToken);

    public sealed record StaffRequest(string? FullName, string? Email, string? Password, string? Role);
    public sealed record RoleRequest(string? Role);
    public sealed record StatusRequest(bool? IsActive);
}
