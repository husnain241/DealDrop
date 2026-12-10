using DealDrop.Api.Security;
using DealDrop.Application.Accounts;
using DealDrop.Application.Payments;
using DealDrop.Application.Reservations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DealDrop.Api.Controllers;

[ApiController]
[Authorize(Policy = AccessPolicies.CustomerOnly)]
[Route("api/v1")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PaymentsController(PaymentService payments) : ControllerBase
{
    private ActiveSession Session => HttpContext.Features.Get<ActiveSession>()!;

    [HttpPost("reservations/{id:guid}/payments")]
    [RequestSizeLimit(4096)]
    public async Task<IActionResult> Pay(Guid id, PaymentInput input,
        [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken cancellationToken)
    {
        var result = await payments.PayAsync(id, input, Session,
            Request.Headers["Idempotency-Key"].Count == 1 ? key : null, HttpContext.TraceIdentifier, cancellationToken);
        return result.StatusCode switch
        {
            200 => Ok(result.Payment),
            202 => AcceptedAtAction(nameof(GetPayment), new { id = result.Payment.Id }, result.Payment),
            422 => ApiProblems.Result(HttpContext, 422, "PAYMENT_DECLINED", "The mock payment was declined.", result.TraceId),
            _ => throw new InvalidOperationException("The stored payment response status is unsupported.")
        };
    }

    [HttpGet("reservations/{id:guid}/payments")]
    public Task<ReservationPage<PaymentDto>> ListPayments(Guid id, CancellationToken cancellationToken,
        int page = 1, int pageSize = 20) => payments.ListPaymentsAsync(id, Session.User, page, pageSize, cancellationToken);

    [HttpGet("payments/{id:guid}")]
    public Task<PaymentDto> GetPayment(Guid id, CancellationToken cancellationToken) =>
        payments.GetPaymentAsync(id, Session.User, cancellationToken);

    [HttpGet("orders/me")]
    public Task<ReservationPage<OrderDto>> ListOrders(CancellationToken cancellationToken, int page = 1, int pageSize = 20) =>
        payments.ListOrdersAsync(Session.User, page, pageSize, cancellationToken);

    [HttpGet("orders/{id:guid}")]
    public Task<OrderDto> GetOrder(Guid id, CancellationToken cancellationToken) =>
        payments.GetOrderAsync(id, Session.User, cancellationToken);
}
