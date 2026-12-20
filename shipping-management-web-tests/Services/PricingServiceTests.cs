using BTLWebVanChuyen.Models;
using BTLWebVanChuyen.Tests.Infrastructure;

namespace BTLWebVanChuyen.Tests.Services;

public class PricingServiceTests
{
    [Fact]
    public async Task CalculateOrderPrice_SameArea_Applies020FactorAndRoundsUpToNearest1000()
    {
        await using var scope = await TestDatabaseScope.CreateAsync();
        var (area, _, _) = await scope.CreateAreaWithWarehouseAndPriceAsync(
            "Hà Nội", "HN", basePrice: 15000m, pricePerKm: 5000m, weightPrice: 2000m);

        // raw = 15000 + 3 * 5000 + 1 * 2000 = 32000
        // 32000 * 0.20 = 6400 -> ceiling to nearest 1000 = 7000
        var result = await scope.PricingService.CalculateOrderPriceAsync(area.AreaId, area.AreaId, 3d, 1d);

        Assert.True(result.Success);
        Assert.Equal(7000m, result.TotalPrice);
        Assert.Null(result.ErrorMessage);
    }

    [Fact]
    public async Task CalculateOrderPrice_SameArea_ExactMultipleOf1000_DoesNotOverRound()
    {
        await using var scope = await TestDatabaseScope.CreateAsync();
        var (area, _, _) = await scope.CreateAreaWithWarehouseAndPriceAsync(
            "Hà Nội", "HN", basePrice: 15000m, pricePerKm: 5000m, weightPrice: 2500m);

        // raw = 15000 + 3 * 5000 + 2 * 2500 = 35000
        // 35000 * 0.20 = 7000 -> exact 7000
        var result = await scope.PricingService.CalculateOrderPriceAsync(area.AreaId, area.AreaId, 3d, 2d);

        Assert.True(result.Success);
        Assert.Equal(7000m, result.TotalPrice);
    }

    [Fact]
    public async Task CalculateOrderPrice_InterArea_UsesDeliveryAreaPriceAnd050Factor()
    {
        await using var scope = await TestDatabaseScope.CreateAsync();
        var (pickupArea, _, _) = await scope.CreateAreaWithWarehouseAndPriceAsync(
            "Hà Nội", "HN", basePrice: 10000m, pricePerKm: 1000m, weightPrice: 1000m);
        var (deliveryArea, _, _) = await scope.CreateAreaWithWarehouseAndPriceAsync(
            "Hồ Chí Minh", "HCM", basePrice: 20000m, pricePerKm: 5000m, weightPrice: 3000m);

        // Must use deliveryArea price table:
        // raw = 20000 + 10 * 5000 + 2.5 * 3000 = 20000 + 50000 + 7500 = 77500
        // 77500 * 0.50 = 38750 -> ceiling to nearest 1000 = 39000
        var result = await scope.PricingService.CalculateOrderPriceAsync(pickupArea.AreaId, deliveryArea.AreaId, 10d, 2.5d);

        Assert.True(result.Success);
        Assert.Equal(39000m, result.TotalPrice);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-1, 1)]
    [InlineData(1, 0)]
    [InlineData(1, -5)]
    public async Task CalculateOrderPrice_InvalidAreaIds_ReturnsFailure(int pickupAreaId, int deliveryAreaId)
    {
        await using var scope = await TestDatabaseScope.CreateAsync();

        var result = await scope.PricingService.CalculateOrderPriceAsync(pickupAreaId, deliveryAreaId, 5d, 1d);

        Assert.False(result.Success);
        Assert.Equal(0m, result.TotalPrice);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public async Task CalculateOrderPrice_MissingAreaOrPriceTable_ReturnsFailure()
    {
        await using var scope = await TestDatabaseScope.CreateAsync();
        var (areaWithPrice, _, _) = await scope.CreateAreaWithWarehouseAndPriceAsync("Hà Nội", "HN");
        var areaWithoutPrice = new Area { AreaName = "Đà Nẵng", AreaCode = "DN", IsActive = true };
        scope.DbContext.Areas.Add(areaWithoutPrice);
        await scope.DbContext.SaveChangesAsync();

        var missingDeliveryPrice = await scope.PricingService.CalculateOrderPriceAsync(areaWithPrice.AreaId, areaWithoutPrice.AreaId, 5d, 1d);
        var missingPickupPrice = await scope.PricingService.CalculateOrderPriceAsync(areaWithoutPrice.AreaId, areaWithPrice.AreaId, 5d, 1d);
        var nonExistentArea = await scope.PricingService.CalculateOrderPriceAsync(areaWithPrice.AreaId, 9999, 5d, 1d);

        Assert.False(missingDeliveryPrice.Success);
        Assert.False(missingPickupPrice.Success);
        Assert.False(nonExistentArea.Success);
    }

    [Theory]
    [InlineData(0d, 1d)]
    [InlineData(-2d, 1d)]
    [InlineData(100001d, 1d)]
    [InlineData(double.NaN, 1d)]
    [InlineData(double.PositiveInfinity, 1d)]
    [InlineData(5d, 0d)]
    [InlineData(5d, -0.5d)]
    [InlineData(5d, 100001d)]
    [InlineData(5d, double.NaN)]
    [InlineData(5d, double.NegativeInfinity)]
    public async Task CalculateOrderPrice_NonPositiveOrInvalidDistanceOrWeight_ReturnsFailure(double distanceKm, double weightKg)
    {
        await using var scope = await TestDatabaseScope.CreateAsync();
        var (area, _, _) = await scope.CreateAreaWithWarehouseAndPriceAsync("Hà Nội", "HN");

        var result = await scope.PricingService.CalculateOrderPriceAsync(area.AreaId, area.AreaId, distanceKm, weightKg);

        Assert.False(result.Success);
        Assert.Equal(0m, result.TotalPrice);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }
}
