namespace BTLWebVanChuyen.Services
{
    /// <summary>
    /// Service tính cước phí vận chuyển dựa trên bảng giá khu vực.
    /// </summary>
    public interface IPricingService
    {
        /// <summary>
        /// Tính tổng cước phí đơn hàng theo công thức thống nhất toàn hệ thống:
        ///   raw = deliveryPrice.BasePrice
        ///       + (decimal)distanceKm * deliveryPrice.PricePerKm
        ///       + (decimal)weightKg * deliveryPrice.WeightPrice;
        ///   factor = (pickupAreaId == deliveryAreaId) ? 0.20m : 0.50m;
        ///   total = Math.Ceiling((raw * factor) / 1000m) * 1000m;
        /// </summary>
        Task<(bool Success, decimal TotalPrice, string? ErrorMessage)> CalculateOrderPriceAsync(
            int pickupAreaId,
            int deliveryAreaId,
            double distanceKm,
            double weightKg);
    }
}
