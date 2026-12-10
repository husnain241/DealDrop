using DealDrop.Api.Security;
using DealDrop.Application.Accounts;
using DealDrop.Application.Analytics;
using DealDrop.Application.Deals;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DealDrop.Api.Controllers;

[ApiController]
[Authorize(Policy = AccessPolicies.StaffOnly)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<AnalyticsReport>(StatusCodes.Status200OK)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
[Route("api/v1/staff")]
public sealed class StaffAnalyticsController(AnalyticsService analytics) : ControllerBase
{
    [HttpGet("analytics/overview")]
    public Task<AnalyticsReport> Overview([FromQuery] AnalyticsRequest request, CancellationToken cancellationToken) =>
        ReadAsync(request, null, cancellationToken);

    [HttpGet("deals/{id:guid}/analytics")]
    public Task<AnalyticsReport> Deal(Guid id, [FromQuery] AnalyticsRequest request, CancellationToken cancellationToken) =>
        ReadAsync(request, id, cancellationToken);

    private Task<AnalyticsReport> ReadAsync(AnalyticsRequest request, Guid? id, CancellationToken cancellationToken)
    {
        var session = HttpContext.Features.Get<ActiveSession>()!;
        var actor = new DealActor(session.User.Id, session.SessionId, session.User.Role);
        return analytics.ReadAsync(request, id, actor, cancellationToken);
    }
}
