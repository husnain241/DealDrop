using DealDrop.Api.Security;
using DealDrop.Application.Accounts;
using DealDrop.Application.Deals;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DealDrop.Api.Controllers;

[ApiController]
[Authorize(Policy = AccessPolicies.StaffOnly)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/v1/staff/deals")]
[RequestSizeLimit(32 * 1024)]
public sealed class StaffDealsController(DealService deals, ILogger<StaffDealsController> logger) : ControllerBase
{
    [HttpGet]
    public Task<DealPage<StaffDealDto>> List(CancellationToken cancellationToken, int page = 1, int pageSize = 20) =>
        deals.ListStaffAsync(Actor, page, pageSize, cancellationToken);

    [HttpGet("{id:guid}")]
    public Task<StaffDealDto> Get(Guid id, CancellationToken cancellationToken) =>
        deals.GetStaffAsync(id, Actor, cancellationToken);

    [HttpPost]
    public async Task<ActionResult<StaffDealDto>> Create(CreateDealInput input, CancellationToken cancellationToken)
    {
        var deal = await deals.CreateAsync(input, Actor, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = deal.Deal.Id }, deal);
    }

    [HttpPut("{id:guid}")]
    public Task<StaffDealDto> Edit(Guid id, DealInput input, CancellationToken cancellationToken) =>
        deals.EditAsync(id, input, Actor, cancellationToken);

    [HttpPost("{id:guid}/schedule")]
    public Task<StaffDealDto> Schedule(Guid id, CancellationToken cancellationToken) =>
        deals.ScheduleAsync(id, Actor, cancellationToken);

    [HttpPost("{id:guid}/stock-adjustments")]
    [Authorize(Policy = AccessPolicies.AdminOnly)]
    public Task<StaffDealDto> Adjust(Guid id, StockAdjustmentInput input, CancellationToken cancellationToken) =>
        deals.AdjustAsync(id, input, Actor, cancellationToken);

    [HttpGet("{id:guid}/inventory")]
    public Task<InventoryDto> Inventory(Guid id, CancellationToken cancellationToken) =>
        deals.GetInventoryAsync(id, Actor, cancellationToken);

    [HttpGet("{id:guid}/ledger")]
    public Task<LedgerPageDto> Ledger(Guid id, CancellationToken cancellationToken, int page = 1,
        int pageSize = 20) => deals.GetLedgerAsync(id, Actor, page, pageSize, cancellationToken);

    [HttpGet("{id:guid}/inventory/reconciliation")]
    [HttpGet("{id:guid}/reconciliation")]
    [ProducesResponseType<InventoryReconciliationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<InventoryReconciliationDto> ReconcileInventory(Guid id, CancellationToken cancellationToken)
    {
        var result = await deals.ReconcileInventoryAsync(id, Actor, cancellationToken);
        if (!result.IsConsistent)
        {
            logger.LogWarning("Inventory discrepancies for deal {DealId} at {ReconciledAt}: {Discrepancies}",
                id, result.ReconciledAt, string.Join(" ", result.Discrepancies));
        }

        return result;
    }

    private DealActor Actor
    {
        get
        {
            var session = HttpContext.Features.Get<ActiveSession>()!;
            return new DealActor(session.User.Id, session.SessionId, session.User.Role);
        }
    }
}
