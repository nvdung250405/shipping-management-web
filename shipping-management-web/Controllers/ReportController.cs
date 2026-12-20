using BTLWebVanChuyen.Data;
using BTLWebVanChuyen.Models;
using BTLWebVanChuyen.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace BTLWebVanChuyen.Controllers
{
    [Authorize(Roles = "Admin")]
    public class ReportController : Controller
    {
        private readonly ApplicationDbContext _context;

        public ReportController(ApplicationDbContext context)
        {
            _context = context;
        }

        private IQueryable<Order> ApplyDateRangeFilter(DateTime? fromDate, DateTime? toDate)
        {
            var query = _context.Orders.AsNoTracking().AsQueryable();

            if (fromDate.HasValue)
            {
                var startDate = fromDate.Value.Date;
                query = query.Where(o => o.CreatedAt >= startDate);
            }

            if (toDate.HasValue)
            {
                var endExclusive = toDate.Value.Date.AddDays(1);
                query = query.Where(o => o.CreatedAt < endExclusive);
            }

            return query;
        }

        public IActionResult Index() => RedirectToAction(nameof(SummaryReport));

        // Báo cáo theo ngày
        public async Task<IActionResult> DailyReport(DateTime? fromDate, DateTime? toDate)
        {
            ViewBag.FromDate = fromDate?.ToString("yyyy-MM-dd");
            ViewBag.ToDate = toDate?.ToString("yyyy-MM-dd");

            var query = ApplyDateRangeFilter(fromDate, toDate);

            var rawDaily = await query
                .GroupBy(o => o.CreatedAt.Date)
                .Select(g => new
                {
                    ReportDate = g.Key,
                    TotalOrders = g.Count(),
                    DeliveredOrders = g.Count(o => o.Status == OrderStatus.Delivered),
                    FailedOrders = g.Count(o =>
                        o.Status == OrderStatus.Cancelled ||
                        o.Status == OrderStatus.PickupFailed ||
                        o.Status == OrderStatus.DeliveryFailed ||
                        o.Status == OrderStatus.Returned ||
                        o.Status == OrderStatus.ReturnFailed),
                    TotalRevenue = g.Sum(o =>
                        o.Status == OrderStatus.Delivered && o.PaymentStatus == PaymentStatus.Paid
                            ? (double)o.TotalPrice
                            : 0.0),
                    CODOrders = g.Count(o => o.Status != OrderStatus.Cancelled && o.PaymentMethod == "COD"),
                    OnlineOrders = g.Count(o => o.Status != OrderStatus.Cancelled && o.PaymentMethod == "Online")
                })
                .OrderBy(r => r.ReportDate)
                .ToListAsync();

            var dailyData = rawDaily.Select(r => new DailyReportViewModel
            {
                ReportDate = r.ReportDate,
                TotalOrders = r.TotalOrders,
                DeliveredOrders = r.DeliveredOrders,
                FailedOrders = r.FailedOrders,
                TotalRevenue = (decimal)r.TotalRevenue,
                CODOrders = r.CODOrders,
                OnlineOrders = r.OnlineOrders
            }).ToList();

            return View(dailyData);
        }

        // Báo cáo theo khu vực
        public async Task<IActionResult> AreaReport()
        {
            var rawArea = await _context.Orders
                .AsNoTracking()
                .GroupBy(o => new { o.PickupAreaId, o.PickupArea.AreaName })
                .Select(g => new
                {
                    AreaName = g.Key.AreaName,
                    TotalOrders = g.Count(),
                    DeliveredOrders = g.Count(o => o.Status == OrderStatus.Delivered),
                    FailedOrders = g.Count(o =>
                        o.Status == OrderStatus.Cancelled ||
                        o.Status == OrderStatus.PickupFailed ||
                        o.Status == OrderStatus.DeliveryFailed ||
                        o.Status == OrderStatus.Returned ||
                        o.Status == OrderStatus.ReturnFailed),
                    TotalRevenue = g.Sum(o =>
                        o.Status == OrderStatus.Delivered && o.PaymentStatus == PaymentStatus.Paid
                            ? (double)o.TotalPrice
                            : 0.0),
                    CODOrders = g.Count(o => o.Status != OrderStatus.Cancelled && o.PaymentMethod == "COD"),
                    OnlineOrders = g.Count(o => o.Status != OrderStatus.Cancelled && o.PaymentMethod == "Online"),
                    PaidOrders = g.Count(o => o.PaymentStatus == PaymentStatus.Paid),
                    UnpaidOrders = g.Count(o => o.PaymentStatus == PaymentStatus.Unpaid),
                    NonCancelledCount = g.Count(o => o.Status != OrderStatus.Cancelled),
                    NonCancelledWeightSum = g.Sum(o => o.Status != OrderStatus.Cancelled ? (double)o.WeightKg : 0.0),
                    NonCancelledDistanceSum = g.Sum(o => o.Status != OrderStatus.Cancelled ? (double)o.DistanceKm : 0.0)
                })
                .OrderBy(a => a.AreaName)
                .ToListAsync();

            var data = rawArea.Select(a => new AreaReportViewModel
            {
                AreaName = a.AreaName,
                TotalOrders = a.TotalOrders,
                DeliveredOrders = a.DeliveredOrders,
                FailedOrders = a.FailedOrders,
                TotalRevenue = (decimal)a.TotalRevenue,
                CODOrders = a.CODOrders,
                OnlineOrders = a.OnlineOrders,
                PaidOrders = a.PaidOrders,
                UnpaidOrders = a.UnpaidOrders,
                AvgWeight = a.NonCancelledCount > 0 ? (decimal)(a.NonCancelledWeightSum / a.NonCancelledCount) : 0m,
                AvgDistance = a.NonCancelledCount > 0 ? (decimal)(a.NonCancelledDistanceSum / a.NonCancelledCount) : 0m,
                SuccessRate = a.TotalOrders > 0 ? a.DeliveredOrders * 100.0 / a.TotalOrders : 0.0,
                FailRate = a.TotalOrders > 0 ? a.FailedOrders * 100.0 / a.TotalOrders : 0.0
            }).ToList();

            return View(data);
        }

        // Báo cáo tổng quan
        public async Task<IActionResult> SummaryReport(DateTime? fromDate, DateTime? toDate)
        {
            ViewBag.FromDate = fromDate?.ToString("yyyy-MM-dd");
            ViewBag.ToDate = toDate?.ToString("yyyy-MM-dd");

            var query = ApplyDateRangeFilter(fromDate, toDate);

            var aggregated = await query
                .GroupBy(_ => 1)
                .Select(g => new
                {
                    TotalOrders = g.Count(),
                    DeliveredOrders = g.Count(o => o.Status == OrderStatus.Delivered),
                    FailedOrders = g.Count(o =>
                        o.Status == OrderStatus.Cancelled ||
                        o.Status == OrderStatus.PickupFailed ||
                        o.Status == OrderStatus.DeliveryFailed ||
                        o.Status == OrderStatus.Returned ||
                        o.Status == OrderStatus.ReturnFailed),
                    PendingOrders = g.Count(o => o.Status == OrderStatus.Pending),
                    TotalRevenue = g.Sum(o =>
                        o.Status == OrderStatus.Delivered && o.PaymentStatus == PaymentStatus.Paid
                            ? (double)o.TotalPrice
                            : 0.0),
                    CODOrders = g.Count(o => o.Status != OrderStatus.Cancelled && o.PaymentMethod == "COD"),
                    OnlineOrders = g.Count(o => o.Status != OrderStatus.Cancelled && o.PaymentMethod == "Online"),
                    PaidOrders = g.Count(o => o.PaymentStatus == PaymentStatus.Paid),
                    UnpaidOrders = g.Count(o => o.PaymentStatus == PaymentStatus.Unpaid),
                    NonCancelledCount = g.Count(o => o.Status != OrderStatus.Cancelled),
                    NonCancelledWeightSum = g.Sum(o => o.Status != OrderStatus.Cancelled ? (double)o.WeightKg : 0.0),
                    NonCancelledDistanceSum = g.Sum(o => o.Status != OrderStatus.Cancelled ? (double)o.DistanceKm : 0.0)
                })
                .FirstOrDefaultAsync();

            var summary = new SummaryReportViewModel();
            if (aggregated != null)
            {
                summary.TotalOrders = aggregated.TotalOrders;
                summary.DeliveredOrders = aggregated.DeliveredOrders;
                summary.FailedOrders = aggregated.FailedOrders;
                summary.PendingOrders = aggregated.PendingOrders;
                summary.InTransitOrders = Math.Max(0, aggregated.TotalOrders - aggregated.DeliveredOrders - aggregated.FailedOrders - aggregated.PendingOrders);
                summary.TotalRevenue = (decimal)aggregated.TotalRevenue;
                summary.CODOrders = aggregated.CODOrders;
                summary.OnlineOrders = aggregated.OnlineOrders;
                summary.PaidOrders = aggregated.PaidOrders;
                summary.UnpaidOrders = aggregated.UnpaidOrders;
                summary.AvgWeight = aggregated.NonCancelledCount > 0
                    ? (decimal)(aggregated.NonCancelledWeightSum / aggregated.NonCancelledCount)
                    : 0m;
                summary.AvgDistance = aggregated.NonCancelledCount > 0
                    ? (decimal)(aggregated.NonCancelledDistanceSum / aggregated.NonCancelledCount)
                    : 0m;
                summary.SuccessRate = aggregated.TotalOrders > 0
                    ? aggregated.DeliveredOrders * 100.0 / aggregated.TotalOrders
                    : 0.0;
                summary.FailRate = aggregated.TotalOrders > 0
                    ? aggregated.FailedOrders * 100.0 / aggregated.TotalOrders
                    : 0.0;
            }

            var dailyGroupsRaw = await query
                .Where(o => o.Status == OrderStatus.Delivered && o.PaymentStatus == PaymentStatus.Paid)
                .GroupBy(o => o.CreatedAt.Date)
                .Select(g => new
                {
                    Date = g.Key,
                    Revenue = g.Sum(x => (double)x.TotalPrice)
                })
                .OrderBy(g => g.Date)
                .ToListAsync();

            var dailyGroups = dailyGroupsRaw
                .Select(g => new
                {
                    Date = g.Date.ToString("dd/MM/yyyy"),
                    Revenue = (decimal)g.Revenue
                })
                .ToList();

            ViewBag.DailyLabelsJson = JsonSerializer.Serialize(dailyGroups.Select(g => g.Date));
            ViewBag.DailyRevenueJson = JsonSerializer.Serialize(dailyGroups.Select(g => g.Revenue));

            return View(summary);
        }
    }
}
