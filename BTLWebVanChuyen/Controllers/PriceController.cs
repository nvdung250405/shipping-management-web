using BTLWebVanChuyen.Data;
using BTLWebVanChuyen.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace BTLWebVanChuyen.Controllers
{
    [Authorize(Roles = "Admin")]
    public class PriceController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;

        public PriceController(ApplicationDbContext context, UserManager<ApplicationUser> userManager)
        {
            _context = context;
            _userManager = userManager;
        }

        // Helper: Lấy tất cả admin users
        private async Task<List<string>> GetAdminUserIdsAsync()
        {
            var adminUsers = await _userManager.GetUsersInRoleAsync("Admin");
            return adminUsers.Select(u => u.Id).ToList();
        }

        // Helper: Thêm thông báo vào context (caller chịu trách nhiệm SaveChangesAsync)
        private void QueueNotifications(IEnumerable<string> userIds, string message, int? orderId = null)
        {
            var recipients = userIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
            if (!recipients.Any() || string.IsNullOrWhiteSpace(message)) return;

            var now = DateTime.Now;
            foreach (var uid in recipients)
            {
                _context.Notifications.Add(new Notification
                {
                    UserId = uid,
                    Message = message,
                    OrderId = orderId,
                    CreatedAt = now,
                    IsRead = false
                });
            }
        }

        private void ValidateNonNegativePrices(PriceTable price)
        {
            if (price.BasePrice < 0)
            {
                ModelState.AddModelError(nameof(price.BasePrice), "Giá mở cửa không được âm.");
            }

            if (price.PricePerKm < 0)
            {
                ModelState.AddModelError(nameof(price.PricePerKm), "Đơn giá theo km không được âm.");
            }

            if (price.WeightPrice < 0)
            {
                ModelState.AddModelError(nameof(price.WeightPrice), "Đơn giá theo kg không được âm.");
            }
        }

        private async Task PopulateAreasDropDownAsync(int? selectedAreaId = null)
        {
            var areas = await _context.Areas.AsNoTracking().OrderBy(a => a.AreaName).ToListAsync();
            ViewData["AreaId"] = new SelectList(areas, "AreaId", "AreaName", selectedAreaId);
        }

        // INDEX: Lọc theo khu vực
        [Authorize(Roles = "Admin,Customer")]
        public async Task<IActionResult> Index(int? filterAreaId)
        {
            var query = _context.PriceTables.Include(p => p.Area).AsNoTracking().AsQueryable();

            if (filterAreaId.HasValue)
            {
                query = query.Where(p => p.AreaId == filterAreaId.Value);
            }

            await PopulateAreasDropDownAsync(filterAreaId);
            return View(await query.ToListAsync());
        }

        [Authorize(Roles = "Admin,Customer")]
        public async Task<IActionResult> Details(int? id)
        {
            if (id == null) return NotFound();
            var price = await _context.PriceTables
                .Include(p => p.Area)
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == id);
            if (price == null) return NotFound();
            return View(price);
        }

        public async Task<IActionResult> Create()
        {
            await PopulateAreasDropDownAsync();
            return View();
        }

        // CREATE: Check trùng (1 Khu vực chỉ có 1 bảng giá)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create([Bind("AreaId,BasePrice,PricePerKm,WeightPrice")] PriceTable price)
        {
            ValidateNonNegativePrices(price);

            var areaExists = await _context.Areas.AnyAsync(a => a.AreaId == price.AreaId);
            if (!areaExists)
            {
                ModelState.AddModelError(nameof(price.AreaId), "Khu vực áp dụng không hợp lệ.");
            }
            else if (await _context.PriceTables.AnyAsync(p => p.AreaId == price.AreaId))
            {
                ModelState.AddModelError(nameof(price.AreaId), "Khu vực này đã có bảng giá.");
            }

            if (!ModelState.IsValid)
            {
                await PopulateAreasDropDownAsync(price.AreaId);
                return View(price);
            }

            await using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                _context.PriceTables.Add(price);
                await _context.SaveChangesAsync();

                var adminUserIds = await GetAdminUserIdsAsync();
                var areaName = await _context.Areas
                    .Where(a => a.AreaId == price.AreaId)
                    .Select(a => a.AreaName)
                    .FirstOrDefaultAsync() ?? "Khu vực";

                QueueNotifications(adminUserIds, $"Bảng giá cho khu vực '{areaName}' đã được tạo mới.");

                var customerUserIds = await _context.Customers.Select(c => c.UserId).ToListAsync();
                if (customerUserIds.Any())
                {
                    QueueNotifications(customerUserIds, "Bảng giá vận chuyển đã được cập nhật. Vui lòng kiểm tra giá mới khi đặt hàng.");
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                TempData["Message"] = "Tạo bảng giá thành công.";
                return RedirectToAction(nameof(Index));
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync();
                ModelState.AddModelError(nameof(price.AreaId), "Không thể tạo bảng giá. Khu vực này có thể đã có bảng giá hoặc dữ liệu không hợp lệ.");
            }

            await PopulateAreasDropDownAsync(price.AreaId);
            return View(price);
        }

        public async Task<IActionResult> Edit(int? id)
        {
            if (id == null) return NotFound();
            var price = await _context.PriceTables.FindAsync(id);
            if (price == null) return NotFound();

            await PopulateAreasDropDownAsync(price.AreaId);
            return View(price);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, [Bind("AreaId,BasePrice,PricePerKm,WeightPrice")] PriceTable price)
        {
            if (id <= 0) return NotFound();
            price.Id = id;

            ValidateNonNegativePrices(price);

            var areaExists = await _context.Areas.AnyAsync(a => a.AreaId == price.AreaId);
            if (!areaExists)
            {
                ModelState.AddModelError(nameof(price.AreaId), "Khu vực áp dụng không hợp lệ.");
            }
            else if (await _context.PriceTables.AnyAsync(p => p.AreaId == price.AreaId && p.Id != id))
            {
                ModelState.AddModelError(nameof(price.AreaId), "Khu vực này đã có bảng giá khác.");
            }

            if (!ModelState.IsValid)
            {
                await PopulateAreasDropDownAsync(price.AreaId);
                return View(price);
            }

            var existing = await _context.PriceTables.FindAsync(id);
            if (existing == null) return NotFound();

            await using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                existing.AreaId = price.AreaId;
                existing.BasePrice = price.BasePrice;
                existing.PricePerKm = price.PricePerKm;
                existing.WeightPrice = price.WeightPrice;

                await _context.SaveChangesAsync();

                var adminUserIds = await GetAdminUserIdsAsync();
                var areaName = await _context.Areas
                    .Where(a => a.AreaId == existing.AreaId)
                    .Select(a => a.AreaName)
                    .FirstOrDefaultAsync() ?? "Khu vực";

                QueueNotifications(adminUserIds, $"Bảng giá cho khu vực '{areaName}' đã được cập nhật.");

                var customerUserIds = await _context.Customers.Select(c => c.UserId).ToListAsync();
                if (customerUserIds.Any())
                {
                    QueueNotifications(customerUserIds, "Bảng giá vận chuyển đã được cập nhật. Vui lòng kiểm tra giá mới khi đặt hàng.");
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                TempData["Message"] = "Cập nhật thành công.";
                return RedirectToAction(nameof(Index));
            }
            catch (DbUpdateConcurrencyException)
            {
                await transaction.RollbackAsync();
                if (!await _context.PriceTables.AnyAsync(p => p.Id == id))
                {
                    return NotFound();
                }

                ModelState.AddModelError(string.Empty, "Bảng giá vừa được cập nhật bởi người khác. Vui lòng tải lại trang và thử lại.");
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync();
                ModelState.AddModelError(nameof(price.AreaId), "Không thể cập nhật bảng giá. Khu vực này có thể đã có bảng giá khác.");
            }

            await PopulateAreasDropDownAsync(price.AreaId);
            return View(price);
        }

        public async Task<IActionResult> Delete(int? id)
        {
            if (id == null) return NotFound();
            var price = await _context.PriceTables.Include(p => p.Area).FirstOrDefaultAsync(p => p.Id == id);
            if (price == null) return NotFound();
            return View(price);
        }

        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var price = await _context.PriceTables.Include(p => p.Area).FirstOrDefaultAsync(p => p.Id == id);
            if (price == null) return NotFound();

            var areaName = price.Area?.AreaName ?? "Khu vực";

            await using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                _context.PriceTables.Remove(price);
                await _context.SaveChangesAsync();

                var adminUserIds = await GetAdminUserIdsAsync();
                QueueNotifications(adminUserIds, $"Bảng giá cho khu vực '{areaName}' đã bị xóa khỏi hệ thống.");

                var customerUserIds = await _context.Customers.Select(c => c.UserId).ToListAsync();
                if (customerUserIds.Any())
                {
                    QueueNotifications(customerUserIds, $"Bảng giá vận chuyển cho khu vực '{areaName}' đã bị xóa. Vui lòng liên hệ để biết thêm thông tin.");
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                TempData["Message"] = "Xóa bảng giá thành công.";
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync();
                TempData["Error"] = "Không thể xóa bảng giá này do đang có dữ liệu liên quan.";
            }

            return RedirectToAction(nameof(Index));
        }
    }
}
