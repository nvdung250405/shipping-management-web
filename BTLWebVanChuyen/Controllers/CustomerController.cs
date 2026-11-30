using System.ComponentModel.DataAnnotations;
using BTLWebVanChuyen.Data;
using BTLWebVanChuyen.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BTLWebVanChuyen.Controllers
{
    [Authorize]
    public class CustomerController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;

        public CustomerController(ApplicationDbContext context, UserManager<ApplicationUser> userManager)
        {
            _context = context;
            _userManager = userManager;
        }

        private void ValidateCustomerProfileFields(string? fullName, string? phoneNumber, string? address)
        {
            if (string.IsNullOrWhiteSpace(fullName))
            {
                ModelState.AddModelError("User.FullName", "Vui lòng nhập họ và tên.");
            }
            else if (fullName.Length > 100)
            {
                ModelState.AddModelError("User.FullName", "Họ và tên tối đa 100 ký tự.");
            }

            if (!string.IsNullOrEmpty(phoneNumber))
            {
                if (phoneNumber.Length > 20 || !new PhoneAttribute().IsValid(phoneNumber))
                {
                    ModelState.AddModelError("User.PhoneNumber", "Số điện thoại không hợp lệ.");
                }
            }

            if (!string.IsNullOrEmpty(address) && address.Length > 255)
            {
                ModelState.AddModelError("Address", "Địa chỉ tối đa 255 ký tự.");
            }
        }

        // ============================================================
        // PHẦN 1: DÀNH CHO ADMIN (QUẢN LÝ DANH SÁCH)
        // ============================================================

        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> Index(string? searchString)
        {
            var query = _context.Customers
                .Include(c => c.User)
                .AsNoTracking()
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(searchString))
            {
                var term = searchString.Trim();
                query = query.Where(c => c.User != null &&
                    (c.User.FullName.Contains(term) ||
                     (c.User.Email != null && c.User.Email.Contains(term)) ||
                     (c.User.PhoneNumber != null && c.User.PhoneNumber.Contains(term))));
            }

            ViewData["CurrentFilter"] = searchString;
            return View(await query.ToListAsync());
        }

        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> Details(int? id)
        {
            if (id == null) return NotFound();
            var customer = await _context.Customers
                .Include(c => c.User)
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == id);
            if (customer == null) return NotFound();
            return View(customer);
        }

        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> Edit(int? id)
        {
            if (id == null) return NotFound();
            var customer = await _context.Customers
                .Include(c => c.User)
                .FirstOrDefaultAsync(c => c.Id == id);
            if (customer == null) return NotFound();
            return View(customer);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> Edit(int id, [Bind("Id,Address,User")] Customer model)
        {
            if (id <= 0 || id != model.Id) return NotFound();

            ModelState.Remove("UserId");
            ModelState.Remove("Address");
            ModelState.Remove("User.Email");
            ModelState.Remove("User.UserName");

            var fullName = model.User?.FullName?.Trim();
            var phoneNumber = model.User?.PhoneNumber?.Trim();
            var address = model.Address?.Trim() ?? string.Empty;

            ValidateCustomerProfileFields(fullName, phoneNumber, address);

            var customerInDb = await _context.Customers
                .Include(c => c.User)
                .FirstOrDefaultAsync(c => c.Id == id);
            if (customerInDb == null) return NotFound();

            if (!ModelState.IsValid)
            {
                model.User ??= new ApplicationUser();
                model.User.Email = customerInDb.User?.Email;
                return View(model);
            }

            await using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                customerInDb.Address = address;

                if (customerInDb.User != null)
                {
                    customerInDb.User.FullName = fullName!;
                    customerInDb.User.PhoneNumber = string.IsNullOrEmpty(phoneNumber) ? null : phoneNumber;

                    var updateResult = await _userManager.UpdateAsync(customerInDb.User);
                    if (!updateResult.Succeeded)
                    {
                        await transaction.RollbackAsync();
                        foreach (var error in updateResult.Errors)
                        {
                            ModelState.AddModelError(string.Empty, error.Description);
                        }
                        model.User ??= new ApplicationUser();
                        model.User.Email = customerInDb.User.Email;
                        return View(model);
                    }
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                TempData["Message"] = "Cập nhật thông tin khách hàng thành công.";
                return RedirectToAction(nameof(Index));
            }
            catch (DbUpdateConcurrencyException)
            {
                await transaction.RollbackAsync();
                if (!await _context.Customers.AnyAsync(c => c.Id == id))
                {
                    return NotFound();
                }
                ModelState.AddModelError(string.Empty, "Thông tin khách hàng vừa bị thay đổi bởi người khác. Vui lòng thử lại.");
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync();
                ModelState.AddModelError(string.Empty, "Không thể cập nhật thông tin khách hàng.");
            }

            model.User ??= new ApplicationUser();
            model.User.Email = customerInDb.User?.Email;
            return View(model);
        }

        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> Delete(int? id)
        {
            if (id == null) return NotFound();
            var customer = await _context.Customers
                .Include(c => c.User)
                .FirstOrDefaultAsync(c => c.Id == id);
            if (customer == null) return NotFound();
            return View(customer);
        }

        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var customer = await _context.Customers
                .Include(c => c.User)
                .FirstOrDefaultAsync(c => c.Id == id);
            if (customer == null) return NotFound();

            bool hasOrders = await _context.Orders.AnyAsync(o => o.CustomerId == id);
            if (hasOrders)
            {
                TempData["Error"] = "Không thể xóa khách hàng này vì đã có lịch sử đặt hàng.";
                return RedirectToAction(nameof(Index));
            }

            var wallet = await _context.Wallets.FirstOrDefaultAsync(w => w.UserId == customer.UserId);
            if (wallet != null && wallet.Balance != 0)
            {
                TempData["Error"] = "Không thể xóa khách hàng này vì số dư ví vẫn khác 0.";
                return RedirectToAction(nameof(Index));
            }

            if (wallet != null && await _context.WalletTransactions.AnyAsync(wt => wt.WalletId == wallet.Id))
            {
                TempData["Error"] = "Không thể xóa khách hàng này vì đã phát sinh lịch sử giao dịch ví.";
                return RedirectToAction(nameof(Index));
            }

            var customerName = customer.User?.FullName ?? "Khách hàng";
            var customerUserId = customer.UserId;

            await using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                if (wallet != null)
                {
                    _context.Wallets.Remove(wallet);
                    await _context.SaveChangesAsync();
                }

                var now = DateTime.Now;
                var adminUsers = await _userManager.GetUsersInRoleAsync("Admin");
                foreach (var admin in adminUsers.Where(a => a.Id != customerUserId))
                {
                    _context.Notifications.Add(new Notification
                    {
                        UserId = admin.Id,
                        Message = $"Khách hàng '{customerName}' đã bị xóa khỏi hệ thống.",
                        CreatedAt = now,
                        IsRead = false
                    });
                }

                await _context.SaveChangesAsync();

                if (customer.User != null)
                {
                    var deleteUserResult = await _userManager.DeleteAsync(customer.User);
                    if (!deleteUserResult.Succeeded)
                    {
                        await transaction.RollbackAsync();
                        TempData["Error"] = "Không thể xóa tài khoản khách hàng.";
                        return RedirectToAction(nameof(Index));
                    }
                }
                else
                {
                    _context.Customers.Remove(customer);
                    await _context.SaveChangesAsync();
                }

                await transaction.CommitAsync();
                TempData["Message"] = "Xóa khách hàng thành công.";
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync();
                TempData["Error"] = "Không thể xóa khách hàng do đang có dữ liệu liên quan.";
            }

            return RedirectToAction(nameof(Index));
        }

        // ============================================================
        // PHẦN 2: DÀNH CHO KHÁCH HÀNG (PROFILE CÁ NHÂN)
        // ============================================================

        [HttpGet]
        [Authorize(Roles = "Customer")]
        public async Task<IActionResult> Info()
        {
            var userId = _userManager.GetUserId(User);
            if (userId == null) return RedirectToAction("Login", "Auth");

            var userInDb = await _userManager.FindByIdAsync(userId);
            var customerInDb = await _context.Customers.FirstOrDefaultAsync(c => c.UserId == userId);

            if (userInDb == null || customerInDb == null) return NotFound();

            customerInDb.User = userInDb;
            return View(customerInDb);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Customer")]
        public async Task<IActionResult> Info([Bind("Address,User")] Customer model, string? currentPassword, string? newPassword, string? confirmPassword)
        {
            var userId = _userManager.GetUserId(User);
            if (userId == null) return RedirectToAction("Login", "Auth");

            var userInDb = await _userManager.FindByIdAsync(userId);
            var customerInDb = await _context.Customers.FirstOrDefaultAsync(c => c.UserId == userId);

            if (userInDb == null || customerInDb == null) return NotFound();

            ModelState.Remove("Id");
            ModelState.Remove("UserId");
            ModelState.Remove("Address");
            ModelState.Remove("User.Email");
            ModelState.Remove("User.UserName");

            var fullName = model.User?.FullName?.Trim();
            var phoneNumber = model.User?.PhoneNumber?.Trim();
            var address = model.Address?.Trim() ?? string.Empty;

            ValidateCustomerProfileFields(fullName, phoneNumber, address);

            bool wantsToChangePassword = !string.IsNullOrEmpty(currentPassword)
                                      || !string.IsNullOrEmpty(newPassword)
                                      || !string.IsNullOrEmpty(confirmPassword);

            string? passwordError = null;
            if (wantsToChangePassword)
            {
                if (string.IsNullOrEmpty(currentPassword))
                {
                    passwordError = "Vui lòng nhập mật khẩu hiện tại.";
                }
                else if (string.IsNullOrEmpty(newPassword))
                {
                    passwordError = "Vui lòng nhập mật khẩu mới.";
                }
                else if (newPassword != confirmPassword)
                {
                    passwordError = "Mật khẩu xác nhận không khớp.";
                }
            }

            if (!ModelState.IsValid || passwordError != null)
            {
                if (passwordError != null)
                {
                    TempData["Error"] = passwordError;
                }
                else
                {
                    var firstError = ModelState.Values
                        .SelectMany(v => v.Errors)
                        .Select(e => e.ErrorMessage)
                        .FirstOrDefault(m => !string.IsNullOrEmpty(m));
                    if (!string.IsNullOrEmpty(firstError))
                    {
                        TempData["Error"] = firstError;
                    }
                }

                customerInDb.Address = address;
                customerInDb.User = new ApplicationUser
                {
                    Id = userInDb.Id,
                    Email = userInDb.Email,
                    UserName = userInDb.UserName,
                    FullName = fullName ?? string.Empty,
                    PhoneNumber = phoneNumber
                };
                return View(customerInDb);
            }

            await using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                customerInDb.Address = address;
                userInDb.FullName = fullName!;
                userInDb.PhoneNumber = string.IsNullOrEmpty(phoneNumber) ? null : phoneNumber;

                var updateResult = await _userManager.UpdateAsync(userInDb);
                if (!updateResult.Succeeded)
                {
                    await transaction.RollbackAsync();
                    TempData["Error"] = "Lỗi cập nhật thông tin: " + updateResult.Errors.FirstOrDefault()?.Description;
                    customerInDb.User = userInDb;
                    return View(customerInDb);
                }

                if (wantsToChangePassword)
                {
                    var changePassResult = await _userManager.ChangePasswordAsync(userInDb, currentPassword!, newPassword!);
                    if (!changePassResult.Succeeded)
                    {
                        await transaction.RollbackAsync();
                        TempData["Error"] = "Đổi mật khẩu thất bại: " + changePassResult.Errors.FirstOrDefault()?.Description;
                        customerInDb.User = userInDb;
                        return View(customerInDb);
                    }
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                TempData["Success"] = "Cập nhật thông tin thành công!";
                return RedirectToAction(nameof(Info));
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync();
                TempData["Error"] = "Không thể lưu thay đổi lúc này. Vui lòng thử lại.";
                customerInDb.User = userInDb;
                return View(customerInDb);
            }
        }
    }
}
