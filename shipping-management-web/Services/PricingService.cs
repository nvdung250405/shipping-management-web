using BTLWebVanChuyen.Data;
using Microsoft.EntityFrameworkCore;

namespace BTLWebVanChuyen.Services
{
    /// <summary>
    /// Triển khai tính giá đơn hàng từ bảng giá <c>PriceTables</c> trong cơ sở dữ liệu.
    /// </summary>
    public class PricingService : IPricingService
    {
        private const decimal IntraAreaFactor = 0.20m;
        private const decimal InterAreaFactor = 0.50m;
        private const decimal RoundingUnit = 1000m;
        private const double MaxAllowedValue = 100000d;

        private readonly ApplicationDbContext _context;

        public PricingService(ApplicationDbContext context)
        {
            _context = context;
        }

        /// <inheritdoc />
        public async Task<(bool Success, decimal TotalPrice, string? ErrorMessage)> CalculateOrderPriceAsync(
            int pickupAreaId,
            int deliveryAreaId,
            double distanceKm,
            double weightKg)
        {
            if (pickupAreaId <= 0 || deliveryAreaId <= 0)
                return (false, 0m, "Vui lòng chọn khu vực lấy hàng và khu vực giao hàng hợp lệ.");

            if (double.IsNaN(distanceKm) || double.IsInfinity(distanceKm) || distanceKm <= 0 || distanceKm > MaxAllowedValue)
                return (false, 0m, "Khoảng cách vận chuyển phải lớn hơn 0 và không vượt quá 100.000 km.");

            if (double.IsNaN(weightKg) || double.IsInfinity(weightKg) || weightKg <= 0 || weightKg > MaxAllowedValue)
                return (false, 0m, "Trọng lượng hàng hóa phải lớn hơn 0 và không vượt quá 100.000 kg.");

            var areaPrices = await _context.PriceTables
                .AsNoTracking()
                .Where(p => p.AreaId == pickupAreaId || p.AreaId == deliveryAreaId)
                .ToDictionaryAsync(p => p.AreaId);

            if (!areaPrices.TryGetValue(pickupAreaId, out _) ||
                !areaPrices.TryGetValue(deliveryAreaId, out var deliveryPrice))
            {
                return (false, 0m, "Chưa cấu hình bảng giá cho khu vực đã chọn.");
            }

            if (deliveryPrice.BasePrice < 0 || deliveryPrice.PricePerKm < 0 || deliveryPrice.WeightPrice < 0)
                return (false, 0m, "Cấu hình bảng giá không hợp lệ.");

            decimal rawTotal = deliveryPrice.BasePrice
                + (decimal)distanceKm * deliveryPrice.PricePerKm
                + (decimal)weightKg * deliveryPrice.WeightPrice;

            decimal factor = pickupAreaId == deliveryAreaId ? IntraAreaFactor : InterAreaFactor;
            decimal totalPrice = Math.Ceiling((rawTotal * factor) / RoundingUnit) * RoundingUnit;

            if (totalPrice <= 0)
                return (false, 0m, "Giá cước tính được phải lớn hơn 0.");

            return (true, totalPrice, null);
        }
    }
}
