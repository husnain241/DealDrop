using DealDrop.Api.Security;
using DealDrop.Application.Accounts;
using DealDrop.Application.Deals;
using DealDrop.Application.Reservations;
using DealDrop.Application.Waitlist;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DealDrop.Api.Controllers;

[ApiController]
[Authorize(Policy = AccessPolicies.CustomerOnly)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/v1/waitlist")]
public sealed class WaitlistController(WaitlistService waitlist) : ControllerBase
{
    private ActiveSession Session => HttpContext.Features.Get<ActiveSession>()!;

    [HttpPost("~/api/v1/deals/{dealId:guid}/waitlist")]
    [RequestSizeLimit(4096)]
    [ProducesResponseType<WaitlistEntryDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<WaitlistEntryDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<WaitlistEntryDto>> Join(Guid dealId, [FromHeader(Name = "Idempotency-Key")] string? key,
        CancellationToken cancellationToken)
    {
        var result = await waitlist.JoinAsync(dealId, Session,
            Request.Headers["Idempotency-Key"].Count == 1 ? key : null, cancellationToken);
        return result.Created ? CreatedAtAction(nameof(Current), new { dealId }, result.Entry) : Ok(result.Entry);
    }

    [HttpGet("~/api/v1/deals/{dealId:guid}/waitlist")]
    public Task<WaitlistEntryDto> Current(Guid dealId, CancellationToken cancellationToken) =>
        waitlist.CurrentAsync(dealId, Session, cancellationToken);

    [HttpGet]
    public Task<ReservationPage<WaitlistEntryDto>> List(CancellationToken cancellationToken,
        int page = 1, int pageSize = 20, bool activeOnly = false) =>
        waitlist.ListAsync(Session, page, pageSize, activeOnly, cancellationToken);

    [HttpGet("offers")]
    public Task<ActiveWaitlistOffers> ActiveOffers(CancellationToken cancellationToken) =>
        waitlist.ActiveOffersAsync(Session, cancellationToken);

    [HttpPost("{id:guid}/claim")]
    [RequestSizeLimit(4096)]
    [ProducesResponseType<ReservationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ReservationDto> Claim(Guid id, CancellationToken cancellationToken) => waitlist.ClaimAsync(id, Session, cancellationToken);

    [HttpDelete("{id:guid}")]
    [ProducesResponseType<WaitlistEntryDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<WaitlistEntryDto> Leave(Guid id, CancellationToken cancellationToken) => waitlist.LeaveAsync(id, Session, cancellationToken);
}

[ApiController]
[Authorize(Policy = AccessPolicies.StaffOnly)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/v1/staff/deals/{dealId:guid}/waitlist")]
public sealed class StaffWaitlistController(WaitlistService waitlist) : ControllerBase
{
    [HttpGet]
    public Task<ReservationPage<WaitlistEntryDto>> List(Guid dealId, CancellationToken cancellationToken,
        int page = 1, int pageSize = 20)
    {
        var session = HttpContext.Features.Get<ActiveSession>()!;
        var actor = new DealActor(session.User.Id, session.SessionId, session.User.Role);
        return waitlist.StaffListAsync(dealId, actor, page, pageSize, cancellationToken);
    }
}
