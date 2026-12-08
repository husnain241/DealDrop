using DealDrop.Application.Payments;
using DealDrop.Application.Reservations;

namespace DealDrop.UnitTests.Payments;

public sealed class PaymentServiceTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("4242")]
    [InlineData("4111111111111111")]
    public async Task UnsupportedCardFailsBeforeDatabaseOrProviderContact(string? card)
    {
        var service = new PaymentService(null!, null!);
        var exception = await Assert.ThrowsAsync<ReservationException>(() => service.PayAsync(Guid.NewGuid(),
            new PaymentInput(card), null!, "pay-key", "trace", CancellationToken.None));
        Assert.Equal((400, "INVALID_TEST_CARD"), (exception.Status, exception.Code));
    }
}
