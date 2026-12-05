using DealDrop.Domain.Common;
using DealDrop.Domain.Payments;

namespace DealDrop.UnitTests.Payments;

public sealed class PaymentAttemptTests
{
    private static readonly Guid AttemptId = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid ReservationId = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid ChargeId = Guid.Parse("00000000-0000-0000-0000-000000000003");
    private static readonly DateTimeOffset CreatedAt = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset InitialDueAt = CreatedAt.AddMinutes(1);
    private const string ProviderKey = "00000000-0000-0000-0000-000000000004";

    [Fact]
    public void Create_StoresAPendingSnapshotWithAnInitialReconciliationTime()
    {
        var offset = TimeSpan.FromHours(5);
        var attempt = PaymentAttempt.Create(
            AttemptId, ReservationId, ProviderKey, 25.50m, "USD", "0007", "slow-checkout",
            CreatedAt.ToOffset(offset), InitialDueAt.ToOffset(offset));

        Assert.Equal(PaymentStatus.Pending, attempt.Status);
        Assert.Equal(AttemptId, attempt.Id);
        Assert.Equal(ReservationId, attempt.ReservationId);
        Assert.Equal(ProviderKey, attempt.ProviderKey);
        Assert.Equal(25.50m, attempt.Amount);
        Assert.Equal("USD", attempt.Currency);
        Assert.Equal("0007", attempt.CardLastFour);
        Assert.Equal("slow-checkout", attempt.MockScenario);
        Assert.Equal(CreatedAt, attempt.CreatedAt);
        Assert.Equal(TimeSpan.Zero, attempt.CreatedAt.Offset);
        Assert.Equal(CreatedAt, attempt.UpdatedAt);
        Assert.Equal(InitialDueAt, attempt.NextReconciliationAt);
        Assert.Equal(TimeSpan.Zero, attempt.NextReconciliationAt?.Offset);
        Assert.Equal(0, attempt.ReconciliationAttempts);
        Assert.Null(attempt.ProviderChargeId);
        Assert.Null(attempt.CompletedAt);
        Assert.Null(attempt.FailureReason);
    }

    [Fact]
    public void Timeout_KeepsTheAttemptPendingWithoutCountingAReconciliation()
    {
        var attempt = CreateAttempt();

        attempt.RecordTimeout(CreatedAt.AddSeconds(5), InitialDueAt);

        Assert.Equal(PaymentStatus.Pending, attempt.Status);
        Assert.Equal(ProviderKey, attempt.ProviderKey);
        Assert.Equal(0, attempt.ReconciliationAttempts);
        Assert.Equal(InitialDueAt, attempt.NextReconciliationAt);
        Assert.Equal(CreatedAt.AddSeconds(5), attempt.UpdatedAt);
        Assert.Null(attempt.CompletedAt);
        Assert.Null(attempt.FailureReason);
    }

    [Fact]
    public void Reconciliation_IncrementsTheCountAndSetsTheNextDueTime()
    {
        var attempt = CreateAttempt();
        var nextDueAt = InitialDueAt.AddMinutes(1);

        attempt.RecordReconciliationAttempt(InitialDueAt, nextDueAt);

        Assert.Equal(1, attempt.ReconciliationAttempts);
        Assert.Equal(nextDueAt, attempt.NextReconciliationAt);
        Assert.Equal(InitialDueAt, attempt.UpdatedAt);
        Assert.Equal(PaymentStatus.Pending, attempt.Status);
        Assert.Equal(ProviderKey, attempt.ProviderKey);
    }

    [Fact]
    public void ReconciliationWithADueTimeInThePast_LeavesTheAttemptUnchanged()
    {
        var attempt = CreateAttempt();

        Assert.Throws<DomainRuleException>(() => attempt.RecordReconciliationAttempt(InitialDueAt, CreatedAt));

        Assert.Equal(0, attempt.ReconciliationAttempts);
        Assert.Equal(InitialDueAt, attempt.NextReconciliationAt);
        Assert.Equal(CreatedAt, attempt.UpdatedAt);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Finalization_SetsTheResultAndClearsTheDueTime(bool approved)
    {
        var attempt = CreateAttempt();
        var completedAt = CreatedAt.AddMinutes(2);

        var changed = approved
            ? attempt.Approve(completedAt, ChargeId)
            : attempt.Decline(completedAt, ChargeId, "declined_by_provider");

        Assert.True(changed);
        Assert.Equal(approved ? PaymentStatus.Approved : PaymentStatus.Declined, attempt.Status);
        Assert.Equal(ChargeId, attempt.ProviderChargeId);
        Assert.Equal(approved ? null : "declined_by_provider", attempt.FailureReason);
        Assert.Equal(completedAt, attempt.CompletedAt);
        Assert.Equal(completedAt, attempt.UpdatedAt);
        Assert.Equal(ProviderKey, attempt.ProviderKey);
        Assert.Null(attempt.NextReconciliationAt);
        Assert.Throws<DomainRuleException>(() => attempt.RecordReconciliationAttempt(completedAt, completedAt));
        Assert.Throws<DomainRuleException>(() => attempt.RecordTimeout(completedAt, completedAt));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RepeatedFinalization_PreservesTheOriginalResultAndTimestamps(bool approved)
    {
        var attempt = CreateAttempt();
        var completedAt = InitialDueAt;
        var duplicateAt = completedAt.AddMinutes(3);
        if (approved)
        {
            Assert.True(attempt.Approve(completedAt, ChargeId));
            Assert.False(attempt.Approve(duplicateAt, ChargeId));
            Assert.False(attempt.Approve(duplicateAt));
        }
        else
        {
            Assert.True(attempt.Decline(completedAt, ChargeId, "declined_by_provider"));
            Assert.False(attempt.Decline(duplicateAt, ChargeId, "declined_by_provider"));
            Assert.False(attempt.Decline(duplicateAt));
        }

        Assert.Equal(completedAt, attempt.CompletedAt);
        Assert.Equal(completedAt, attempt.UpdatedAt);
        Assert.Equal(ChargeId, attempt.ProviderChargeId);
        Assert.Equal(approved ? null : "declined_by_provider", attempt.FailureReason);
        Assert.Equal(ProviderKey, attempt.ProviderKey);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConflictingFinalization_PreservesTheOriginalTerminalOutcome(bool approved)
    {
        var attempt = CreateAttempt();
        if (approved)
        {
            attempt.Approve(InitialDueAt, ChargeId);
            Assert.Throws<DomainRuleException>(() => attempt.Decline(InitialDueAt, ChargeId));
            Assert.Throws<DomainRuleException>(() => attempt.Approve(InitialDueAt, AttemptId));
        }
        else
        {
            attempt.Decline(InitialDueAt, ChargeId, "declined_by_provider");
            Assert.Throws<DomainRuleException>(() => attempt.Approve(InitialDueAt, ChargeId));
            Assert.Throws<DomainRuleException>(() => attempt.Decline(InitialDueAt, ChargeId, "changed_reason"));
        }

        Assert.Equal(approved ? PaymentStatus.Approved : PaymentStatus.Declined, attempt.Status);
        Assert.Equal(InitialDueAt, attempt.CompletedAt);
        Assert.Equal(ChargeId, attempt.ProviderChargeId);
    }

    [Fact]
    public void Decline_AllowsAnUnknownProviderChargeAndReason()
    {
        var attempt = CreateAttempt();

        Assert.True(attempt.Decline(InitialDueAt));

        Assert.Equal(PaymentStatus.Declined, attempt.Status);
        Assert.Null(attempt.ProviderChargeId);
        Assert.Null(attempt.FailureReason);
    }

    [Theory]
    [InlineData("")]
    [InlineData("123")]
    [InlineData("12345")]
    [InlineData("12ab")]
    [InlineData("１２３４")]
    [InlineData("1234567890123456")]
    public void Create_RejectsInvalidCardLastFour(string cardLastFour)
    {
        var error = Assert.Throws<ArgumentException>(() => CreateAttempt(cardLastFour));
        Assert.Equal(nameof(cardLastFour), error.ParamName);
    }

    [Theory]
    [InlineData("", "mockScenario")]
    [InlineData("slow response", "mockScenario")]
    [InlineData("slow-1234-5678-9012-3456", "mockScenario")]
    [InlineData("slow1234567890123456", "mockScenario")]
    [InlineData("1234 5678 9012 3456", "providerKey")]
    public void Create_RejectsInvalidOrCardBearingPaymentMetadata(string value, string parameterName)
    {
        var error = Assert.Throws<ArgumentException>(() => CreateAttempt(
            mockScenario: parameterName == "mockScenario" ? value : "slow-checkout",
            providerKey: parameterName == "providerKey" ? value : ProviderKey));

        Assert.Equal(parameterName, error.ParamName);
    }

    [Fact]
    public void Decline_RejectsCardBearingFailureTextBeforeFinalizing()
    {
        var attempt = CreateAttempt();
        const string unsafeReason = "provider received 1234-5678-9012-3456";

        var error = Assert.Throws<ArgumentException>(() => attempt.Decline(InitialDueAt, ChargeId, unsafeReason));

        Assert.DoesNotContain(unsafeReason, error.Message);
        Assert.Equal(PaymentStatus.Pending, attempt.Status);
        Assert.Equal(InitialDueAt, attempt.NextReconciliationAt);
        Assert.Null(attempt.CompletedAt);
        Assert.Null(attempt.ProviderChargeId);
    }

    [Fact]
    public void Create_RejectsAnAmountOutsideTheDomainPrecision()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateAttempt(amount: 0m));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateAttempt(amount: -0.01m));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateAttempt(amount: 0.001m));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateAttempt(amount: 10_000_000_000_000_000m));
    }

    private static PaymentAttempt CreateAttempt(
        string? cardLastFour = null,
        string mockScenario = "slow-checkout",
        string providerKey = ProviderKey,
        decimal amount = 25.50m)
    {
        return PaymentAttempt.Create(
            AttemptId, ReservationId, providerKey, amount, "USD", cardLastFour, mockScenario, CreatedAt, InitialDueAt);
    }
}
