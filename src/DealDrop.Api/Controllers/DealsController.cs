using DealDrop.Application.Deals;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DealDrop.Api.Controllers;

[ApiController]
[AllowAnonymous]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/v1/deals")]
public sealed class DealsController(DealService deals) : ControllerBase
{
    [HttpGet]
    public Task<DealPage<DealDto>> List(CancellationToken cancellationToken, int page = 1, int pageSize = 20) =>
        deals.ListPublicAsync(page, pageSize, cancellationToken);

    [HttpGet("{id:guid}")]
    public Task<DealDto> Get(Guid id, CancellationToken cancellationToken) =>
        deals.GetPublicAsync(id, cancellationToken);
}
