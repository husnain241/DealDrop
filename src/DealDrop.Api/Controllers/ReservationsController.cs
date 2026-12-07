using DealDrop.Api.Security;
using DealDrop.Application.Accounts;
using DealDrop.Application.Reservations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DealDrop.Api.Controllers;

[ApiController]
[Authorize(Policy = AccessPolicies.CustomerOnly)]
[Route("api/v1/reservations")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ReservationsController(ReservationService reservations) : ControllerBase
{
    private ActiveSession Session => HttpContext.Features.Get<ActiveSession>()!;

    [HttpPost("~/api/v1/deals/{dealId:guid}/reservations")]
    [RequestSizeLimit(4096)]
    public async Task<ActionResult<HoldReceipt>> Reserve(Guid dealId, ReserveInput input,
        [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken cancellationToken)
    {
        var receipt = await reservations.ReserveAsync(dealId, input, Session,
            Request.Headers["Idempotency-Key"].Count == 1 ? key : null, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = receipt.Id }, receipt);
    }

    [HttpGet("me")]
    public Task<ReservationPage<ReservationDto>> List(CancellationToken cancellationToken, int page = 1, int pageSize = 20) =>
        reservations.ListAsync(Session.User, page, pageSize, cancellationToken);

    [HttpGet("{id:guid}")]
    public Task<ReservationDto> Get(Guid id, CancellationToken cancellationToken) =>
        reservations.GetAsync(id, Session.User, cancellationToken);

    [HttpGet("{id:guid}/history")]
    public Task<ReservationPage<ReservationHistoryDto>> History(Guid id, CancellationToken cancellationToken,
        int page = 1, int pageSize = 20) =>
        reservations.HistoryAsync(id, Session.User, page, pageSize, cancellationToken);

    [HttpPost("{id:guid}/cancel")]
    public Task<ReservationDto> Cancel(Guid id, CancellationToken cancellationToken) =>
        reservations.CancelAsync(id, Session, cancellationToken);
}

[ApiController]
[Authorize(Policy = AccessPolicies.StaffOnly)]
[Route("api/v1/staff/reservations")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class StaffReservationsController(ReservationService reservations) : ControllerBase
{
    private AccountDto Actor => HttpContext.Features.Get<ActiveSession>()!.User;

    [HttpGet]
    public Task<ReservationPage<ReservationDto>> List(CancellationToken cancellationToken, int page = 1, int pageSize = 20) =>
        reservations.ListAsync(Actor, page, pageSize, cancellationToken);

    [HttpGet("{id:guid}")]
    public Task<ReservationDto> Get(Guid id, CancellationToken cancellationToken) =>
        reservations.GetAsync(id, Actor, cancellationToken);
}
