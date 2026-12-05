using DealDrop.Domain.Common;
using DealDrop.Domain.Inventory;

namespace DealDrop.UnitTests.Inventory;

public sealed class DealInventoryTests
{
    private static readonly Guid DealId = Guid.Parse("00000000-0000-0000-0000-000000000010");
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Later = Now.AddMinutes(1);

    [Theory]
    [InlineData(0)]
    [InlineData(12)]
    [InlineData(int.MaxValue)]
    public void InitializeSetsTotalAndAvailableStock(int quantity)
    {
        var (inventory, delta) = DealInventory.Initialize(DealId, quantity, Now);

        Assert.Equal(DealId, inventory.DealId);
        Assert.Equal(Now, inventory.UpdatedAt);
        Assert.Equal(new InventoryDelta(quantity, quantity, 0, 0), delta);
        AssertBalances(inventory, quantity, quantity, 0, 0);
    }

    [Fact]
    public void InitializeRejectsNegativeStock()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DealInventory.Initialize(DealId, -1, Now));
    }

    [Fact]
    public void ReserveMovesAvailableStockIntoHeldStock()
    {
        var (inventory, _) = DealInventory.Initialize(DealId, 12, Now);

        var delta = inventory.Reserve(3, Later);

        Assert.Equal(new InventoryDelta(0, -3, 3, 0), delta);
        Assert.Equal(Later, inventory.UpdatedAt);
        AssertBalances(inventory, 12, 9, 3, 0);
    }

    [Fact]
    public void ReserveRejectsRequestsThatExceedAvailableStock()
    {
        var (inventory, _) = DealInventory.Initialize(DealId, 12, Now);

        Assert.Throws<DomainRuleException>(() => inventory.Reserve(13, Later));

        Assert.Equal(Now, inventory.UpdatedAt);
        AssertBalances(inventory, 12, 12, 0, 0);
    }

    [Fact]
    public void ReleaseMovesHeldStockBackIntoAvailableStock()
    {
        var (inventory, _) = DealInventory.Initialize(DealId, 12, Now);
        inventory.Reserve(4, Now);

        var delta = inventory.Release(3, Later);

        Assert.Equal(new InventoryDelta(0, 3, -3, 0), delta);
        AssertBalances(inventory, 12, 11, 1, 0);
    }

    [Fact]
    public void ConfirmMovesHeldStockIntoSoldStockAndPreservesAvailableStock()
    {
        var (inventory, _) = DealInventory.Initialize(DealId, 12, Now);
        inventory.Reserve(4, Now);

        var delta = inventory.Confirm(4, Later);

        Assert.Equal(new InventoryDelta(0, 0, -4, 4), delta);
        AssertBalances(inventory, 12, 8, 0, 4);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ReserveReleaseAndConfirmRejectNonPositiveQuantities(int quantity)
    {
        var (inventory, _) = DealInventory.Initialize(DealId, 12, Now);
        inventory.Reserve(4, Now);

        Assert.Throws<ArgumentOutOfRangeException>(() => inventory.Reserve(quantity, Later));
        Assert.Throws<ArgumentOutOfRangeException>(() => inventory.Release(quantity, Later));
        Assert.Throws<ArgumentOutOfRangeException>(() => inventory.Confirm(quantity, Later));
        Assert.Equal(Now, inventory.UpdatedAt);
        AssertBalances(inventory, 12, 8, 4, 0);
    }

    [Fact]
    public void ReleaseAndConfirmationRejectQuantitiesGreaterThanHeldStock()
    {
        var (inventory, _) = DealInventory.Initialize(DealId, 12, Now);
        inventory.Reserve(4, Now);

        Assert.Throws<DomainRuleException>(() => inventory.Release(5, Later));
        Assert.Throws<DomainRuleException>(() => inventory.Confirm(5, Later));
        Assert.Equal(Now, inventory.UpdatedAt);
        AssertBalances(inventory, 12, 8, 4, 0);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(-6)]
    public void AdjustChangesTotalAndAvailableStockAndPreservesHoldsAndSales(int quantityDelta)
    {
        var (inventory, _) = DealInventory.Initialize(DealId, 12, Now);
        inventory.Reserve(6, Now);
        inventory.Confirm(2, Now);

        var delta = inventory.AdjustAvailableStock(quantityDelta, Later);

        Assert.Equal(new InventoryDelta(quantityDelta, quantityDelta, 0, 0), delta);
        AssertBalances(inventory, 12 + quantityDelta, 6 + quantityDelta, 4, 2);
    }

    [Theory]
    [InlineData(-7)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void AdjustRejectsOverdrawAndOverflowWithoutChangingState(int quantityDelta)
    {
        var (inventory, _) = DealInventory.Initialize(DealId, 12, Now);
        inventory.Reserve(6, Now);
        inventory.Confirm(2, Now);

        Assert.Throws<DomainRuleException>(() => inventory.AdjustAvailableStock(quantityDelta, Later));
        Assert.Equal(Now, inventory.UpdatedAt);
        AssertBalances(inventory, 12, 6, 4, 2);
    }

    [Fact]
    public void AdjustRejectsZeroDeltaWithoutChangingState()
    {
        var (inventory, _) = DealInventory.Initialize(DealId, 12, Now);

        Assert.Throws<ArgumentOutOfRangeException>(() => inventory.AdjustAvailableStock(0, Later));
        Assert.Equal(Now, inventory.UpdatedAt);
        AssertBalances(inventory, 12, 12, 0, 0);
    }

    [Fact]
    public void SequentialMovementsReconcileWithBalancesAtTheIntegerLimit()
    {
        var (inventory, initial) = DealInventory.Initialize(DealId, int.MaxValue, Now);
        var reserved = inventory.Reserve(int.MaxValue, Now);
        var released = inventory.Release(2, Now);
        var confirmed = inventory.Confirm(int.MaxValue - 2, Later);
        var adjusted = inventory.AdjustAvailableStock(-2, Later);
        var deltas = new[] { initial, reserved, released, confirmed, adjusted };

        AssertBalances(inventory, int.MaxValue - 2, 0, 0, int.MaxValue - 2);
        Assert.Equal(inventory.TotalStock, deltas.Sum(delta => delta.TotalDelta));
        Assert.Equal(inventory.AvailableStock, deltas.Sum(delta => delta.AvailableDelta));
        Assert.Equal(inventory.HeldStock, deltas.Sum(delta => delta.HeldDelta));
        Assert.Equal(inventory.SoldStock, deltas.Sum(delta => delta.SoldDelta));
    }

    private static void AssertBalances(DealInventory inventory, int total, int available, int held, int sold)
    {
        Assert.Equal(total, inventory.TotalStock);
        Assert.Equal(available, inventory.AvailableStock);
        Assert.Equal(held, inventory.HeldStock);
        Assert.Equal(sold, inventory.SoldStock);
        Assert.Equal(inventory.TotalStock, (long)inventory.AvailableStock + inventory.HeldStock + inventory.SoldStock);
    }
}
