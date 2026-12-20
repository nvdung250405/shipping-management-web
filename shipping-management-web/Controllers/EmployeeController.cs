using System.ComponentModel.DataAnnotations;
using BTLWebVanChuyen.Data;
using BTLWebVanChuyen.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace BTLWebVanChuyen.Controllers
{
    public class EmployeeCreateInputModel
    {
        [Required(ErrorMessage = "Vui lòng nhập họ và tên.")]
        [MaxLength(100, ErrorMessage = "Họ và tên tối đa 100 ký tự.")]
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Vui lòng nhập email.")]
        [EmailAddress(ErrorMessage = "Email không đúng định dạng.")]
        [MaxLength(256, ErrorMessage = "Email tối đa 256 ký tự.")]
        public string Email { get; set; } = string.Empty;

        [Phone(ErrorMessage = "Số điện thoại không hợp lệ.")]
        [MaxLength(20, ErrorMessage = "Số điện thoại tối đa 20 ký tự.")]
        public string? PhoneNumber { get; set; }

        [Required(ErrorMessage = "Vui lòng nhập mật khẩu.")]
        [StringLength(100, MinimumLength = 8, ErrorMessage = "Mật khẩu phải từ 8 đến 100 ký tự.")]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [Required(ErrorMessage = "Vui lòng chọn vai trò.")]
        public string Role { get; set; } = "Dispatcher";

        [Required(ErrorMessage = "Vui lòng chọn khu vực quản lý.")]
        [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn khu vực quản lý.")]
        public int? AreaId { get; set; }
    }

    [Authorize(Roles = "Admin")]
    public class EmployeeController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;

        public EmployeeController(ApplicationDbContext context, UserManager<ApplicationUser> userManager)
        {
            _context = context;
            _userManager = userManager;
        }

        private async Task PopulateAreasDropDownAsync(int? selectedAreaId = null)
        {
            var areas = await _context.Areas.AsNoTracking().OrderBy(a => a.AreaName).ToListAsync();
            ViewData["Areas"] = new SelectList(areas, "AreaId", "AreaName", selectedAreaId);
        }

        private static bool IsAllowedEmployeeRole(string? role) =>
            role is "Dispatcher" or "Shipper";

        // ==========================================
        // 1. INDEX: Danh sách + Tìm kiếm + Lọc
        // ==========================================
        public async Task<IActionResult> Index(string? searchString, int? filterAreaId, EmployeeRole? filterRole)
        {
            var query = _context.Employees
                .Include(e => e.User)
                .Include(e => e.Area)
                .AsNoTracking()
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(searchString))
            {
                var term = searchString.Trim();
                query = query.Where(e => e.User != null &&
                    (e.User.FullName.Contains(term) || (e.User.Email != null && e.User.Email.Contains(term))));
            }

            if (filterAreaId.HasValue)
            {
                query = query.Where(e => e.AreaId == filterAreaId.Value);
            }

            if (filterRole.HasValue)
            {
                query = query.Where(e => e.Role == filterRole.Value);
            }

            ViewData["CurrentFilter"] = searchString;
            ViewData["FilterRole"] = filterRole.HasValue ? ((int)filterRole.Value).ToString() : string.Empty;
            var areas = await _context.Areas.AsNoTracking().OrderBy(a => a.AreaName).ToListAsync();
            ViewData["AreaId"] = new SelectList(areas, "AreaId", "AreaName", filterAreaId);

            return View(await query.ToListAsync());
        }

        // ==========================================
        // 2. DETAILS
        // ==========================================
        public async Task<IActionResult> Details(int? id)
        {
            if (id == null) return NotFound();
            var employee = await _context.Employees
                .Include(e => e.User)
                .Include(e => e.Area)
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == id);
            if (employee == null) return NotFound();
            return View(employee);
        }

        // ==========================================
        // 3. CREATE: Tạo User + Employee
        // ==========================================
        public async Task<IActionResult> Create()
        {
            await PopulateAreasDropDownAsync();
            return View(new EmployeeCreateInputModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(EmployeeCreateInputModel input)
        {
            if (!IsAllowedEmployeeRole(input.Role))
            {
                ModelState.AddModelError(nameof(input.Role), "Vai trò không hợp lệ. Chỉ cho phép Dispatcher hoặc Shipper.");
            }

            if (input.AreaId.HasValue && !await _context.Areas.AnyAsync(a => a.AreaId == input.AreaId.Value))
            {
                ModelState.AddModelError(nameof(input.AreaId), "Khu vực quản lý không tồn tại.");
            }

            if (!ModelState.IsValid)
            {
                await PopulateAreasDropDownAsync(input.AreaId);
                return View(input);
            }

            var cleanEmail = input.Email.Trim();
            var cleanFullName = input.FullName.Trim();
            var cleanPhone = string.IsNullOrWhiteSpace(input.PhoneNumber) ? null : input.PhoneNumber.Trim();

            var user = new ApplicationUser
            {
                UserName = cleanEmail,
                Email = cleanEmail,
                FullName = cleanFullName,
                PhoneNumber = cleanPhone,
                IsCustomer = false,
                IsEmployee = true
            };

            await using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var createResult = await _userManager.CreateAsync(user, input.Password);
                if (!createResult.Succeeded)
                {
                    await transaction.RollbackAsync();
                    foreach (var error in createResult.Errors)
                    {
                        ModelState.AddModelError(string.Empty, error.Description);
                    }
                    await PopulateAreasDropDownAsync(input.AreaId);
                    return View(input);
                }

                var addRoleResult = await _userManager.AddToRoleAsync(user, input.Role);
                if (!addRoleResult.Succeeded)
                {
                    await transaction.RollbackAsync();
                    foreach (var error in addRoleResult.Errors)
                    {
                        ModelState.AddModelError(string.Empty, error.Description);
                    }
                    await PopulateAreasDropDownAsync(input.AreaId);
                    return View(input);
                }

                var employee = new Employee
                {
                    UserId = user.Id,
                    Role = input.Role == "Dispatcher" ? EmployeeRole.Dispatcher : EmployeeRole.Shipper,
                    AreaId = input.AreaId
                };

                _context.Employees.Add(employee);
                await _context.SaveChangesAsync();

                var now = DateTime.Now;
                var adminUsers = await _userManager.GetUsersInRoleAsync("Admin");
                foreach (var admin in adminUsers)
                {
                    _context.Notifications.Add(new Notification
                    {
                        UserId = admin.Id,
                        Message = $"Nhân viên '{user.FullName}' ({input.Role}) đã được thêm vào hệ thống.",
                        CreatedAt = now,
                        IsRead = false
                    });
                }

                _context.Notifications.Add(new Notification
                {
                    UserId = user.Id,
                    Message = $"Tài khoản nhân viên của bạn đã được tạo. Vai trò: {input.Role}.",
                    CreatedAt = now,
                    IsRead = false
                });

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                TempData["Message"] = "Thêm nhân viên thành công.";
                return RedirectToAction(nameof(Index));
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync();
                ModelState.AddModelError(string.Empty, "Không thể tạo nhân viên do dữ liệu không hợp lệ hoặc bị trùng.");
            }

            await PopulateAreasDropDownAsync(input.AreaId);
            return View(input);
        }

        // ==========================================
        // 4. EDIT
        // ==========================================
        public async Task<IActionResult> Edit(int? id)
        {
            if (id == null) return NotFound();
            var employee = await _context.Employees.Include(e => e.User).FirstOrDefaultAsync(e => e.Id == id);
            if (employee == null) return NotFound();

            await PopulateAreasDropDownAsync(employee.AreaId);
            return View(employee);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, [Bind("Id,AreaId,User")] Employee employee, string role)
        {
            if (id <= 0 || id != employee.Id) return NotFound();

            ModelState.Remove("UserId");
            ModelState.Remove("Area");
            ModelState.Remove("User.Email");
            ModelState.Remove("User.UserName");

            if (!IsAllowedEmployeeRole(role))
            {
                ModelState.AddModelError("Role", "Vai trò không hợp lệ. Chỉ cho phép Dispatcher hoặc Shipper.");
            }

            if (!employee.AreaId.HasValue || !await _context.Areas.AnyAsync(a => a.AreaId == employee.AreaId.Value))
            {
                ModelState.AddModelError(nameof(employee.AreaId), "Khu vực quản lý không hợp lệ.");
            }

            var fullName = employee.User?.FullName?.Trim();
            if (string.IsNullOrWhiteSpace(fullName))
            {
                ModelState.AddModelError("User.FullName", "Vui lòng nhập họ và tên.");
            }
            else if (fullName.Length > 100)
            {
                ModelState.AddModelError("User.FullName", "Họ và tên tối đa 100 ký tự.");
            }

            var empDb = await _context.Employees.Include(e => e.User).FirstOrDefaultAsync(e => e.Id == id);
            if (empDb == null) return NotFound();

            if (!ModelState.IsValid)
            {
                employee.User ??= new ApplicationUser();
                employee.User.Email = empDb.User?.Email;
                if (IsAllowedEmployeeRole(role))
                {
                    employee.Role = role == "Dispatcher" ? EmployeeRole.Dispatcher : EmployeeRole.Shipper;
                }
                await PopulateAreasDropDownAsync(employee.AreaId);
                return View(employee);
            }

            await using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                empDb.Role = role == "Dispatcher" ? EmployeeRole.Dispatcher : EmployeeRole.Shipper;
                empDb.AreaId = employee.AreaId;

                if (empDb.User != null)
                {
                    empDb.User.FullName = fullName!;
                    empDb.User.IsEmployee = true;
                    empDb.User.IsCustomer = false;

                    var updateUserResult = await _userManager.UpdateAsync(empDb.User);
                    if (!updateUserResult.Succeeded)
                    {
                        await transaction.RollbackAsync();
                        foreach (var error in updateUserResult.Errors)
                        {
                            ModelState.AddModelError(string.Empty, error.Description);
                        }
                        employee.User ??= new ApplicationUser();
                        employee.User.Email = empDb.User.Email;
                        await PopulateAreasDropDownAsync(employee.AreaId);
                        return View(employee);
                    }

                    var currentRoles = await _userManager.GetRolesAsync(empDb.User);
                    if (currentRoles.Count != 1 || !string.Equals(currentRoles[0], role, StringComparison.Ordinal))
                    {
                        if (currentRoles.Any())
                        {
                            var removeRolesResult = await _userManager.RemoveFromRolesAsync(empDb.User, currentRoles);
                            if (!removeRolesResult.Succeeded)
                            {
                                await transaction.RollbackAsync();
                                foreach (var error in removeRolesResult.Errors)
                                {
                                    ModelState.AddModelError(string.Empty, error.Description);
                                }
                                employee.User ??= new ApplicationUser();
                                employee.User.Email = empDb.User.Email;
                                await PopulateAreasDropDownAsync(employee.AreaId);
                                return View(employee);
                            }
                        }

                        var addRoleResult = await _userManager.AddToRoleAsync(empDb.User, role);
                        if (!addRoleResult.Succeeded)
                        {
                            await transaction.RollbackAsync();
                            foreach (var error in addRoleResult.Errors)
                            {
                                ModelState.AddModelError(string.Empty, error.Description);
                            }
                            employee.User ??= new ApplicationUser();
                            employee.User.Email = empDb.User.Email;
                            await PopulateAreasDropDownAsync(employee.AreaId);
                            return View(employee);
                        }

                        var stampResult = await _userManager.UpdateSecurityStampAsync(empDb.User);
                        if (!stampResult.Succeeded)
                        {
                            await transaction.RollbackAsync();
                            ModelState.AddModelError(string.Empty, "Không thể cập nhật phiên đăng nhập của nhân viên.");
                            employee.User ??= new ApplicationUser();
                            employee.User.Email = empDb.User.Email;
                            await PopulateAreasDropDownAsync(employee.AreaId);
                            return View(employee);
                        }
                    }
                }

                await _context.SaveChangesAsync();

                var now = DateTime.Now;
                var adminUsers = await _userManager.GetUsersInRoleAsync("Admin");
                foreach (var admin in adminUsers)
                {
                    _context.Notifications.Add(new Notification
                    {
                        UserId = admin.Id,
                        Message = $"Thông tin nhân viên '{empDb.User?.FullName}' đã được cập nhật.",
                        CreatedAt = now,
                        IsRead = false
                    });
                }

                if (!string.IsNullOrEmpty(empDb.UserId))
                {
                    _context.Notifications.Add(new Notification
                    {
                        UserId = empDb.UserId,
                        Message = "Thông tin tài khoản của bạn đã được cập nhật bởi quản trị viên.",
                        CreatedAt = now,
                        IsRead = false
                    });
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                TempData["Message"] = "Cập nhật thành công.";
                return RedirectToAction(nameof(Index));
            }
            catch (DbUpdateConcurrencyException)
            {
                await transaction.RollbackAsync();
                if (!await _context.Employees.AnyAsync(e => e.Id == id))
                {
                    return NotFound();
                }
                ModelState.AddModelError(string.Empty, "Thông tin nhân viên vừa được cập nhật bởi người khác. Vui lòng thử lại.");
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync();
                ModelState.AddModelError(string.Empty, "Không thể cập nhật thông tin nhân viên.");
            }

            employee.User ??= new ApplicationUser();
            employee.User.Email = empDb.User?.Email;
            await PopulateAreasDropDownAsync(employee.AreaId);
            return View(employee);
        }

        // ==========================================
        // 5. DELETE
        // ==========================================
        public async Task<IActionResult> Delete(int? id)
        {
            if (id == null) return NotFound();
            var employee = await _context.Employees
                .Include(e => e.User)
                .Include(e => e.Area)
                .FirstOrDefaultAsync(e => e.Id == id);
            if (employee == null) return NotFound();
            return View(employee);
        }

        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var emp = await _context.Employees
                .Include(e => e.User)
                .FirstOrDefaultAsync(e => e.Id == id);
            if (emp == null) return NotFound();

            bool hasOrders = await _context.Orders.AnyAsync(o => o.DispatcherId == id || o.ShipperId == id);
            if (hasOrders)
            {
                TempData["Error"] = "Không thể xóa nhân viên này vì đang phụ trách đơn hàng.";
                return RedirectToAction(nameof(Index));
            }

            bool hasShipmentBatches = await _context.ShipmentBatches.AnyAsync(b => b.ShipperId == id);
            if (hasShipmentBatches)
            {
                TempData["Error"] = "Không thể xóa nhân viên này vì đang phụ trách lô hàng.";
                return RedirectToAction(nameof(Index));
            }

            var wallet = await _context.Wallets.FirstOrDefaultAsync(w => w.UserId == emp.UserId);
            if (wallet != null && wallet.Balance != 0)
            {
                TempData["Error"] = "Không thể xóa nhân viên này vì số dư ví vẫn khác 0.";
                return RedirectToAction(nameof(Index));
            }

            if (wallet != null && await _context.WalletTransactions.AnyAsync(wt => wt.WalletId == wallet.Id))
            {
                TempData["Error"] = "Không thể xóa nhân viên này vì đã phát sinh lịch sử giao dịch ví.";
                return RedirectToAction(nameof(Index));
            }

            var employeeName = emp.User?.FullName ?? "Nhân viên";
            var employeeUserId = emp.UserId;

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
                foreach (var admin in adminUsers.Where(a => a.Id != employeeUserId))
                {
                    _context.Notifications.Add(new Notification
                    {
                        UserId = admin.Id,
                        Message = $"Nhân viên '{employeeName}' đã bị xóa khỏi hệ thống.",
                        CreatedAt = now,
                        IsRead = false
                    });
                }

                await _context.SaveChangesAsync();

                if (emp.User != null)
                {
                    var deleteUserResult = await _userManager.DeleteAsync(emp.User);
                    if (!deleteUserResult.Succeeded)
                    {
                        await transaction.RollbackAsync();
                        TempData["Error"] = "Không thể xóa tài khoản nhân viên.";
                        return RedirectToAction(nameof(Index));
                    }
                }
                else
                {
                    _context.Employees.Remove(emp);
                    await _context.SaveChangesAsync();
                }

                await transaction.CommitAsync();
                TempData["Message"] = "Xóa nhân viên thành công.";
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync();
                TempData["Error"] = "Không thể xóa nhân viên do đang có dữ liệu liên quan.";
            }

            return RedirectToAction(nameof(Index));
        }
    }
}
