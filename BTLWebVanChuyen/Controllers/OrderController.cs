using BTLWebVanChuyen.Data;
using BTLWebVanChuyen.Models;
using BTLWebVanChuyen.Models.ViewModels;
using BTLWebVanChuyen.Services;
using BTLWebVanChuyen.Utility;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BTLWebVanChuyen.Controllers
{
    public class PublicOrderTrackingViewModel
    {
        public string TrackingCode { get; set; } = string.Empty;
        public OrderStatus Status { get; set; } = OrderStatus.Pending;
        public DateTime CreatedAt { get; set; }
        public string PickupAreaName { get; set; } = string.Empty;
        public string DeliveryAreaName { get; set; } = string.Empty;
        public List<PublicOrderTrackingLogItem> Logs { get; set; } = new();
    }

    public class PublicOrderTrackingLogItem
    {
        public OrderStatus Status { get; set; }
        public DateTime Time { get; set; }
    }

    [Authorize]
    public class OrderController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IPricingService _pricingService;

        public OrderController(
            ApplicationDbContext context,
            UserManager<ApplicationUser> userManager,
            IPricingService pricingService)
        {
            _context = context;
            _userManager = userManager;
            _pricingService = pricingService;
        }

        // ============================
        // HÀM TIỆN ÍCH: Tạo thông báo
        // ============================
        private Task CreateNotificationAsync(string userId, string message, int? orderId = null)
        {
            if (string.IsNullOrWhiteSpace(userId)) return Task.CompletedTask;
            return CreateNotificationsAsync(new[] { userId }, message, orderId);
        }

        private async Task CreateNotificationsAsync(IEnumerable<string> userIds, string message, int? orderId = null)
        {
            var recipients = userIds
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct()
                .ToList();

            if (!recipients.Any() || string.IsNullOrWhiteSpace(message))
                return;

            foreach (var uid in recipients)
            {
                _context.Notifications.Add(new Notification
                {
                    UserId = uid,
                    Message = message,
                    OrderId = orderId,
                    CreatedAt = DateTime.Now,
                    IsRead = false
                });
            }

            await _context.SaveChangesAsync();
        }

        private async Task<string?> GetCustomerUserIdAsync(int customerId)
        {
            return await _context.Customers
                .Where(c => c.Id == customerId)
                .Select(c => c.UserId)
                .FirstOrDefaultAsync();
        }

        private async Task<string?> GetEmployeeUserIdAsync(int? employeeId)
        {
            if (!employeeId.HasValue) return null;

            return await _context.Employees
                .Where(e => e.Id == employeeId.Value)
                .Select(e => e.UserId)
                .FirstOrDefaultAsync();
        }

        private async Task<List<string>> GetDispatchersByAreaAsync(int areaId)
        {
            return await _context.Employees
                .Where(e => e.Role == EmployeeRole.Dispatcher && e.AreaId == areaId)
                .Select(e => e.UserId)
                .ToListAsync();
        }

        private async Task NotifyOrderStakeholdersAsync(Order order, string message, string? excludeUserId = null)
        {
            var recipients = new List<string>();

            var customerUserId = await GetCustomerUserIdAsync(order.CustomerId);
            if (!string.IsNullOrWhiteSpace(customerUserId)) recipients.Add(customerUserId);

            var dispatcherUserId = await GetEmployeeUserIdAsync(order.DispatcherId);
            if (!string.IsNullOrWhiteSpace(dispatcherUserId)) recipients.Add(dispatcherUserId);

            var shipperUserId = await GetEmployeeUserIdAsync(order.ShipperId);
            if (!string.IsNullOrWhiteSpace(shipperUserId)) recipients.Add(shipperUserId);

            if (!string.IsNullOrWhiteSpace(excludeUserId))
            {
                recipients = recipients.Where(id => id != excludeUserId).ToList();
            }

            if (!recipients.Any()) return;

            await CreateNotificationsAsync(recipients, message, order.Id);
        }

        private async Task PopulateOrderViewModelAsync(OrderViewModel vm)
        {
            vm.pickupAreas = await _context.Areas.AsNoTracking().Where(a => a.IsActive).ToListAsync();
            vm.deliveryAreas = await _context.Areas.AsNoTracking().Where(a => a.IsActive).ToListAsync();
            vm.PriceTables = await _context.PriceTables
                .AsNoTracking()
                .Select(p => new PriceTableViewModel
                {
                    AreaId = p.AreaId,
                    BasePrice = p.BasePrice,
                    PricePerKm = p.PricePerKm,
                    WeightPrice = p.WeightPrice
                })
                .ToListAsync();
        }

        private async Task<bool> RefundOrderToCustomerWalletAsync(Order order, string? customerUserId, string description, string updatedBy)
        {
            if (order.PaymentStatus != PaymentStatus.Paid || order.Payer != PayerType.Sender || order.TotalPrice <= 0)
                return false;

            if (string.IsNullOrWhiteSpace(customerUserId))
                return false;

            bool alreadyRefunded = await _context.WalletTransactions
                .AnyAsync(wt => wt.RelatedOrderId == order.Id && wt.Type == "REFUND");

            if (alreadyRefunded)
                return false;

            await ProcessWalletTransaction(
                customerUserId,
                order.TotalPrice,
                "REFUND",
                description,
                order.Id
            );

            order.PaymentStatus = PaymentStatus.Refunded;
            order.OrderLogs ??= new List<OrderLog>();
            order.OrderLogs.Add(new OrderLog
            {
                OrderId = order.Id,
                Status = order.Status,
                Time = DateTime.Now,
                Note = $"Hệ thống đã hoàn {order.TotalPrice:N0} đ vào ví người gửi.",
                UpdatedBy = updatedBy
            });

            return true;
        }

        // ============================
        // ADMIN + DISPATCHER + Shipper: Danh sách đơn
        // ============================
        [Authorize(Roles = "Admin,Dispatcher,Shipper")]
        public async Task<IActionResult> Index()
        {
            var userId = _userManager.GetUserId(User);
            if (string.IsNullOrEmpty(userId)) return Forbid();

            IQueryable<Order> query = _context.Orders
                .Include(o => o.Customer).ThenInclude(c => c.User)
                .Include(o => o.Dispatcher).ThenInclude(d => d!.User)
                .Include(o => o.Shipper).ThenInclude(s => s!.User)
                .Include(o => o.PickupArea)
                .Include(o => o.DeliveryArea);

            if (User.IsInRole("Admin"))
            {
                // Admin xem tất cả
            }
            else if (User.IsInRole("Dispatcher"))
            {
                var dispatcher = await _context.Employees.FirstOrDefaultAsync(e => e.UserId == userId && e.Role == EmployeeRole.Dispatcher);
                if (dispatcher == null || !dispatcher.AreaId.HasValue) return Forbid();

                var pickupPhaseStatuses = new List<OrderStatus> {
                    OrderStatus.Pending, OrderStatus.AssignedPickupShipper, OrderStatus.Picking,
                    OrderStatus.PickupSuccess, OrderStatus.PickupFailed, OrderStatus.Cancelled,
                    OrderStatus.Returning, OrderStatus.ArrivedPickupTerminal,
                    OrderStatus.AssignedReturnShipper, OrderStatus.ReturningToSender,
                    OrderStatus.Returned, OrderStatus.ReturnFailed
                };

                var deliveryPhaseStatuses = new List<OrderStatus> {
                    OrderStatus.InterAreaTransporting,
                    OrderStatus.ArrivedDeliveryHub,
                    OrderStatus.AssignedDeliveryShipper,
                    OrderStatus.Delivering,
                    OrderStatus.Delivered,
                    OrderStatus.DeliveryFailed,
                    OrderStatus.ReadyToReturn
                };

                int areaId = dispatcher.AreaId.Value;
                query = query.Where(o =>
                    (o.PickupAreaId == areaId && pickupPhaseStatuses.Contains(o.Status))
                    ||
                    (o.DeliveryAreaId == areaId && deliveryPhaseStatuses.Contains(o.Status))
                );
            }
            else if (User.IsInRole("Shipper"))
            {
                var shipper = await _context.Employees.FirstOrDefaultAsync(e => e.UserId == userId && e.Role == EmployeeRole.Shipper);
                if (shipper == null) return Forbid();
                query = query.Where(o => o.ShipperId == shipper.Id);
            }

            ViewBag.Shippers = await _context.Employees.Where(e => e.Role == EmployeeRole.Shipper).Include(e => e.User).ToListAsync();
            return View(await query.OrderByDescending(o => o.CreatedAt).ToListAsync());
        }

        // ============================
        // Details (Xem chi tiết)
        // ============================
        public async Task<IActionResult> Details(int id)
        {
            var userId = _userManager.GetUserId(User);
            if (string.IsNullOrEmpty(userId)) return Challenge();

            var order = await _context.Orders
                .Include(o => o.Customer).ThenInclude(c => c.User)
                .Include(o => o.Dispatcher).ThenInclude(d => d!.User)
                .Include(o => o.Shipper).ThenInclude(s => s!.User)
                .Include(o => o.PickupArea)
                .Include(o => o.DeliveryArea)
                .Include(o => o.PickupWarehouse)
                .Include(o => o.DeliveryWarehouse)
                .Include(o => o.ShipmentBatch)
                .Include(o => o.OrderLogs)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (order == null) return NotFound();

            if (User.IsInRole("Admin"))
            {
                // Admin có quyền xem mọi đơn hàng
            }
            else if (User.IsInRole("Customer"))
            {
                var customer = await _context.Customers.FirstOrDefaultAsync(c => c.UserId == userId);
                if (customer == null || order.CustomerId != customer.Id)
                {
                    return Forbid();
                }
            }
            else if (User.IsInRole("Shipper"))
            {
                var shipper = await _context.Employees.FirstOrDefaultAsync(e => e.UserId == userId && e.Role == EmployeeRole.Shipper);
                if (shipper == null || order.ShipperId != shipper.Id)
                {
                    return Forbid();
                }
            }
            else if (User.IsInRole("Dispatcher"))
            {
                var dispatcher = await _context.Employees.FirstOrDefaultAsync(e => e.UserId == userId && e.Role == EmployeeRole.Dispatcher);
                if (dispatcher == null || !dispatcher.AreaId.HasValue)
                {
                    return Forbid();
                }

                int areaId = dispatcher.AreaId.Value;
                if (order.PickupAreaId != areaId && order.DeliveryAreaId != areaId)
                {
                    return Forbid();
                }

                ViewBag.CurrentDispatcherAreaId = areaId;

                ViewBag.Shippers = await _context.Employees
                    .Where(e => e.Role == EmployeeRole.Shipper && e.AreaId == areaId)
                    .Include(e => e.User)
                    .ToListAsync();

                ViewBag.Warehouses = await _context.Warehouses
                    .Where(w => w.AreaId == areaId)
                    .ToListAsync();

                if (order.PickupAreaId == areaId && order.PickupAreaId != order.DeliveryAreaId)
                {
                    ViewBag.DeliveryWarehouses = await _context.Warehouses
                        .Where(w => w.AreaId == order.DeliveryAreaId)
                        .ToListAsync();
                }
            }
            else
            {
                return Forbid();
            }

            return View(order);
        }

        // ============================================================
        // 1. LOGIC ĐIỀU PHỐI (ASSIGN)
        // ============================================================
        [HttpPost, Authorize(Roles = "Dispatcher"), ValidateAntiForgeryToken]
        public async Task<IActionResult> Assign(int orderId, int shipperId, int? warehouseId)
        {
            var order = await _context.Orders.Include(o => o.OrderLogs).FirstOrDefaultAsync(o => o.Id == orderId);
            var shipper = await _context.Employees
                .Include(e => e.User)
                .FirstOrDefaultAsync(e => e.Id == shipperId && e.Role == EmployeeRole.Shipper);
            var user = await _userManager.GetUserAsync(User);
            var dispatcher = await _context.Employees
                .Include(e => e.User)
                .FirstOrDefaultAsync(e => e.UserId == user!.Id && e.Role == EmployeeRole.Dispatcher);

            if (order == null || shipper == null || dispatcher == null || !dispatcher.AreaId.HasValue)
                return Json(new { success = false, message = "Dữ liệu không hợp lệ." });

            if (order.Payer == PayerType.Sender && order.PaymentMethod == "Online" && order.PaymentStatus != PaymentStatus.Paid)
                return Json(new { success = false, message = "Đơn hàng chưa được thanh toán Online." });

            int dispatcherAreaId = dispatcher.AreaId.Value;
            bool isSameArea = order.PickupAreaId == order.DeliveryAreaId;

            if (warehouseId.HasValue)
            {
                var warehouse = await _context.Warehouses.FindAsync(warehouseId.Value);
                if (warehouse == null || warehouse.AreaId != dispatcherAreaId)
                {
                    return Json(new { success = false, message = "Kho hàng được chọn không thuộc khu vực của bạn." });
                }
            }

            // --- GIAI ĐOẠN 1: GÁN LẤY HÀNG ---
            if (order.Status == OrderStatus.Pending || order.Status == OrderStatus.PickupFailed)
            {
                if (dispatcherAreaId != order.PickupAreaId)
                    return Json(new { success = false, message = "Bạn không có quyền điều phối lấy hàng (Khác khu vực)." });
                if (shipper.AreaId != order.PickupAreaId)
                    return Json(new { success = false, message = "Shipper phải thuộc khu vực lấy hàng." });
                if (!warehouseId.HasValue)
                    return Json(new { success = false, message = "Vui lòng chọn Kho nhập." });

                order.Status = OrderStatus.AssignedPickupShipper;
                order.PickupWarehouseId = warehouseId.Value;
            }
            // --- GIAI ĐOẠN 2: GÁN GIAO HÀNG ---
            else if (order.Status == OrderStatus.ArrivedDeliveryHub ||
                    (order.Status == OrderStatus.PickupSuccess && isSameArea) ||
                     order.Status == OrderStatus.DeliveryFailed)
            {
                if (dispatcherAreaId != order.DeliveryAreaId)
                    return Json(new { success = false, message = "Bạn không có quyền điều phối giao hàng (Khác khu vực)." });
                if (shipper.AreaId != order.DeliveryAreaId)
                    return Json(new { success = false, message = "Shipper phải thuộc khu vực giao hàng." });

                order.Status = OrderStatus.AssignedDeliveryShipper;
                if (warehouseId.HasValue)
                {
                    order.DeliveryWarehouseId = warehouseId.Value;
                }
            }
            // --- GIAI ĐOẠN 3: GÁN HOÀN TRẢ ---
            else if (order.Status == OrderStatus.ArrivedPickupTerminal ||
                    (order.Status == OrderStatus.ReadyToReturn && isSameArea))
            {
                if (dispatcherAreaId != order.PickupAreaId)
                    return Json(new { success = false, message = "Bạn không có quyền điều phối hoàn trả (Khác khu vực)." });
                if (shipper.AreaId != order.PickupAreaId)
                    return Json(new { success = false, message = "Shipper phải thuộc khu vực lấy hàng." });

                order.Status = OrderStatus.AssignedReturnShipper;
                if (warehouseId.HasValue)
                {
                    order.PickupWarehouseId = warehouseId.Value;
                }
            }
            else
            {
                return Json(new { success = false, message = "Trạng thái đơn hàng không cho phép gán Shipper lúc này." });
            }

            order.ShipperId = shipper.Id;
            order.DispatcherId = dispatcher.Id;

            order.OrderLogs ??= new List<OrderLog>();
            order.OrderLogs.Add(new OrderLog
            {
                OrderId = order.Id,
                Status = order.Status,
                Time = DateTime.Now,
                Note = $"Điều phối bởi {dispatcher.User?.FullName ?? user?.UserName}",
                UpdatedBy = user?.UserName
            });

            await _context.SaveChangesAsync();

            var shipperMessage = "";
            if (order.Status == OrderStatus.AssignedPickupShipper)
                shipperMessage = $"Bạn được giao LẤY đơn {order.TrackingCode}.";
            else if (order.Status == OrderStatus.AssignedDeliveryShipper)
                shipperMessage = $"Bạn được giao GIAO đơn {order.TrackingCode}.";
            else if (order.Status == OrderStatus.AssignedReturnShipper)
                shipperMessage = $"Bạn được giao HOÀN TRẢ đơn {order.TrackingCode} cho người gửi.";

            await CreateNotificationAsync(shipper.UserId, shipperMessage, order.Id);

            var customerUserId = await GetCustomerUserIdAsync(order.CustomerId);
            if (!string.IsNullOrWhiteSpace(customerUserId))
            {
                var msg = order.Status == OrderStatus.AssignedReturnShipper
                    ? $"Đơn {order.TrackingCode} đang được hoàn trả lại cho bạn."
                    : $"Đơn {order.TrackingCode} đã được gán cho shipper {shipper.User?.FullName}.";
                await CreateNotificationAsync(customerUserId, msg, order.Id);
            }

            var activeWarehouseId = order.Status == OrderStatus.AssignedDeliveryShipper
                ? order.DeliveryWarehouseId
                : order.PickupWarehouseId;

            var whName = activeWarehouseId.HasValue
                ? await _context.Warehouses.Where(w => w.Id == activeWarehouseId.Value).Select(w => w.Name).FirstOrDefaultAsync()
                : null;

            return Json(new
            {
                success = true,
                statusDisplay = order.Status.GetDisplayName(),
                dispatcherName = dispatcher.User?.FullName,
                shipperName = shipper.User?.FullName,
                warehouseName = whName
            });
        }

        // ============================================================
        // 2. UPDATE STATUS
        // ============================================================
        [HttpPost, Authorize(Roles = "Shipper,Dispatcher"), ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateStatus(int orderId, OrderStatus status)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Forbid();

            await using var transaction = await _context.Database.BeginTransactionAsync();

            var order = await _context.Orders
                .Include(o => o.PickupArea)
                .Include(o => o.DeliveryArea)
                .Include(o => o.OrderLogs)
                .FirstOrDefaultAsync(o => o.Id == orderId);

            if (order == null) return Json(new { success = false, message = "Không tìm thấy đơn hàng." });

            bool isSameArea = order.PickupAreaId == order.DeliveryAreaId;
            bool isValidTransition = false;

            // --- A. LOGIC CỦA SHIPPER ---
            if (User.IsInRole("Shipper"))
            {
                var currentEmployee = await _context.Employees
                    .FirstOrDefaultAsync(e => e.UserId == user.Id && e.Role == EmployeeRole.Shipper);

                if (currentEmployee == null || order.ShipperId != currentEmployee.Id)
                    return Json(new { success = false, message = "Bạn không phải Shipper phụ trách." });

                // 1. LẤY HÀNG
                if (order.Status == OrderStatus.AssignedPickupShipper && status == OrderStatus.Picking)
                {
                    isValidTransition = true;
                }
                else if (order.Status == OrderStatus.Picking)
                {
                    if (status == OrderStatus.PickupFailed)
                    {
                        if (order.PaymentStatus == PaymentStatus.Paid)
                            return Json(new { success = false, message = "Bạn đã xác nhận thu tiền, không thể báo Lấy thất bại." });
                        isValidTransition = true;
                    }
                    else if (status == OrderStatus.PickupSuccess)
                    {
                        if (order.Payer == PayerType.Sender && order.PaymentMethod == "COD" && order.PaymentStatus != PaymentStatus.Paid)
                            return Json(new { success = false, message = "Bạn phải xác nhận 'Đã thu tiền' từ người gửi trước khi cập nhật Lấy thành công." });
                        isValidTransition = true;
                    }
                }
                // 2. GIAO HÀNG
                else if (order.Status == OrderStatus.AssignedDeliveryShipper && status == OrderStatus.Delivering)
                {
                    isValidTransition = true;
                }
                else if (order.Status == OrderStatus.Delivering)
                {
                    if (status == OrderStatus.DeliveryFailed)
                    {
                        if (order.PaymentStatus == PaymentStatus.Paid && order.Payer == PayerType.Receiver)
                            return Json(new { success = false, message = "Bạn đã xác nhận thu tiền từ người nhận, không thể báo Giao thất bại." });
                        isValidTransition = true;
                    }
                    else if (status == OrderStatus.Delivered)
                    {
                        if (order.Payer == PayerType.Receiver && order.PaymentStatus != PaymentStatus.Paid)
                            return Json(new { success = false, message = "Bạn phải xác nhận 'Đã thu tiền' từ người nhận trước khi cập nhật Giao thành công." });
                        isValidTransition = true;
                    }
                }
                // 3. HOÀN TRẢ (không cho phép Shipper bypass Returning -> ArrivedPickupTerminal)
                else if (order.Status == OrderStatus.AssignedReturnShipper && status == OrderStatus.ReturningToSender)
                {
                    isValidTransition = true;
                }
                else if (order.Status == OrderStatus.ReturningToSender)
                {
                    if (status == OrderStatus.Returned)
                    {
                        if (order.PaymentStatus == PaymentStatus.Paid && order.Payer == PayerType.Sender)
                        {
                            var customerUserId = await GetCustomerUserIdAsync(order.CustomerId);
                            await RefundOrderToCustomerWalletAsync(
                                order,
                                customerUserId,
                                $"Hoàn tiền đơn hàng {order.TrackingCode} (Trả hàng thành công)",
                                "System");
                        }
                        isValidTransition = true;
                    }
                    else if (status == OrderStatus.ReturnFailed)
                    {
                        isValidTransition = true;
                    }
                }
            }
            // --- B. LOGIC CỦA DISPATCHER ---
            else if (User.IsInRole("Dispatcher"))
            {
                var dispatcher = await _context.Employees
                    .FirstOrDefaultAsync(e => e.UserId == user.Id && e.Role == EmployeeRole.Dispatcher);

                if (dispatcher == null || !dispatcher.AreaId.HasValue)
                    return Json(new { success = false, message = "Bạn không có quyền điều phối." });

                int areaId = dispatcher.AreaId.Value;

                // 1. Hủy đơn
                if (status == OrderStatus.Cancelled)
                {
                    if (order.Status == OrderStatus.Delivered ||
                        order.Status == OrderStatus.Returned ||
                        order.Status == OrderStatus.InterAreaTransporting ||
                        order.Status == OrderStatus.Returning ||
                        order.Status == OrderStatus.ReturningToSender ||
                        order.Status == OrderStatus.Cancelled)
                    {
                        return Json(new { success = false, message = "Không thể hủy đơn hàng ở trạng thái hiện tại." });
                    }

                    var pickupCancelable = new[]
                    {
                        OrderStatus.Pending, OrderStatus.AssignedPickupShipper, OrderStatus.Picking,
                        OrderStatus.PickupSuccess, OrderStatus.PickupFailed, OrderStatus.ArrivedPickupTerminal,
                        OrderStatus.AssignedReturnShipper, OrderStatus.ReturnFailed
                    };
                    var deliveryCancelable = new[]
                    {
                        OrderStatus.ArrivedDeliveryHub, OrderStatus.AssignedDeliveryShipper,
                        OrderStatus.Delivering, OrderStatus.DeliveryFailed, OrderStatus.ReadyToReturn
                    };

                    bool areaAllowed =
                        (pickupCancelable.Contains(order.Status) && order.PickupAreaId == areaId) ||
                        (deliveryCancelable.Contains(order.Status) && order.DeliveryAreaId == areaId);

                    if (!areaAllowed)
                        return Json(new { success = false, message = "Bạn không có quyền hủy đơn hàng thuộc khu vực khác." });

                    if (order.ShipmentBatchId.HasValue)
                    {
                        var batch = await _context.ShipmentBatches.FindAsync(order.ShipmentBatchId.Value);
                        if (batch != null)
                        {
                            if (batch.Status != ShipmentBatchStatus.Created)
                                return Json(new { success = false, message = "Đơn hàng đang nằm trong lô đã xuất bến, không thể hủy." });

                            order.ShipmentBatchId = null;
                        }
                    }

                    if (order.PaymentStatus == PaymentStatus.Paid && order.Payer == PayerType.Sender)
                    {
                        var customerUserId = await GetCustomerUserIdAsync(order.CustomerId);
                        await RefundOrderToCustomerWalletAsync(
                            order,
                            customerUserId,
                            $"Hoàn tiền đơn hàng {order.TrackingCode} (Điều phối viên hủy đơn)",
                            user.UserName ?? "Dispatcher");
                    }

                    isValidTransition = true;
                }
                // 2. Chuyển sang hoàn trả sau khi giao thất bại
                else if (status == OrderStatus.ReadyToReturn || (isSameArea && status == OrderStatus.ArrivedPickupTerminal))
                {
                    if (order.DeliveryAreaId != areaId)
                        return Json(new { success = false, message = "Bạn không có quyền thao tác đơn hàng thuộc khu vực khác." });

                    if (order.Status != OrderStatus.DeliveryFailed)
                        return Json(new { success = false, message = "Chỉ đơn hàng giao thất bại mới được chuyển hoàn trả." });

                    order.ShipperId = null;
                    order.ShipmentBatchId = null;

                    if (isSameArea)
                    {
                        // Đơn nội vùng đi thẳng về kho gốc để gán shipper hoàn trả ngay, tránh deadlock gom lô
                        status = OrderStatus.ArrivedPickupTerminal;
                        order.PickupWarehouseId ??= order.DeliveryWarehouseId;
                    }

                    isValidTransition = true;
                }
                else
                {
                    return Json(new { success = false, message = "Hành động này được thực hiện tự động theo quy trình Lô hàng (Xuất/Nhập bến)." });
                }
            }

            if (!isValidTransition)
                return Json(new { success = false, message = "Chuyển đổi trạng thái không hợp lệ hoặc thiếu điều kiện." });

            order.Status = status;

            order.OrderLogs ??= new List<OrderLog>();
            order.OrderLogs.Add(new OrderLog
            {
                OrderId = order.Id,
                Status = status,
                Time = DateTime.Now,
                Note = $"Cập nhật trạng thái bởi {user.UserName}",
                UpdatedBy = user.UserName
            });

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            var statusDisplay = order.Status.GetDisplayName();
            await NotifyOrderStakeholdersAsync(order, $"Đơn {order.TrackingCode} vừa chuyển sang trạng thái {statusDisplay}.", user.Id);

            return Json(new { success = true, statusDisplay });
        }

        // ============================
        // PayWithWallet (Thanh toán Online qua Ví)
        // ============================
        [HttpPost, ValidateAntiForgeryToken]
        [Authorize(Roles = "Customer")]
        public async Task<IActionResult> PayWithWallet(int id)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            var customer = await _context.Customers.FirstOrDefaultAsync(c => c.UserId == user.Id);
            if (customer == null) return Forbid();

            try
            {
                await using var transaction = await _context.Database.BeginTransactionAsync();

                var order = await _context.Orders
                    .Include(o => o.OrderLogs)
                    .FirstOrDefaultAsync(o => o.Id == id);

                if (order == null) return NotFound();
                if (order.CustomerId != customer.Id) return Forbid();

                if (order.Status == OrderStatus.Cancelled || order.Status == OrderStatus.Returned)
                {
                    TempData["Error"] = "Không thể thanh toán đơn hàng đã hủy hoặc đã hoàn trả.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                if (order.PaymentMethod != "Online" || order.Payer != PayerType.Sender)
                {
                    TempData["Error"] = "Đơn hàng này không thuộc hình thức thanh toán Online bởi người gửi.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                if (order.PaymentStatus != PaymentStatus.Unpaid && order.PaymentStatus != PaymentStatus.ProcessingOnline)
                {
                    TempData["Error"] = "Đơn hàng đã được thanh toán hoặc đã hoàn tiền.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                if (order.TotalPrice <= 0)
                {
                    TempData["Error"] = "Giá trị đơn hàng không hợp lệ để thanh toán.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                var wallet = await _context.Wallets.FirstOrDefaultAsync(w => w.UserId == user.Id);
                if (wallet == null || wallet.Balance < order.TotalPrice)
                {
                    TempData["Error"] = $"Số dư ví không đủ để thanh toán {order.TotalPrice:N0} đ. Vui lòng nạp thêm tiền tại mục Ví tiền (/Wallet).";
                    return RedirectToAction(nameof(Details), new { id });
                }

                wallet.Balance -= order.TotalPrice;
                wallet.LastUpdated = DateTime.Now;

                _context.WalletTransactions.Add(new WalletTransaction
                {
                    WalletId = wallet.Id,
                    Amount = -order.TotalPrice,
                    Type = "ORDER_PAYMENT",
                    Description = $"Thanh toán đơn hàng {order.TrackingCode}",
                    RelatedOrderId = order.Id,
                    CreatedAt = DateTime.Now
                });

                order.PaymentStatus = PaymentStatus.Paid;
                order.PaymentTransactionId = $"WALLET-{order.Id}-{DateTime.UtcNow.Ticks}";

                order.OrderLogs ??= new List<OrderLog>();
                order.OrderLogs.Add(new OrderLog
                {
                    OrderId = order.Id,
                    Status = order.Status,
                    Time = DateTime.Now,
                    Note = $"Thanh toán qua ví thành công ({order.TotalPrice:N0} đ).",
                    UpdatedBy = user.UserName
                });

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                await CreateNotificationAsync(user.Id, $"Thanh toán qua ví cho đơn {order.TrackingCode} ({order.TotalPrice:N0} đ) đã thành công.", order.Id);
                TempData["Message"] = "Thanh toán đơn hàng bằng ví thành công!";
            }
            catch (DbUpdateConcurrencyException)
            {
                TempData["Error"] = "Xung đột dữ liệu giao dịch. Vui lòng kiểm tra lại và thử lại.";
            }

            return RedirectToAction(nameof(Details), new { id });
        }

        // ============================
        // MarkAsPaid (Thu tiền COD)
        // ============================
        [HttpPost, Authorize(Roles = "Dispatcher"), ValidateAntiForgeryToken]
        public async Task<IActionResult> MarkAsPaid(int orderId)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Forbid();

            var dispatcher = await _context.Employees
                .FirstOrDefaultAsync(e => e.UserId == user.Id && e.Role == EmployeeRole.Dispatcher);

            if (dispatcher == null || !dispatcher.AreaId.HasValue)
                return Json(new { success = false, message = "Bạn không có quyền thao tác." });

            var order = await _context.Orders
                .Include(o => o.OrderLogs)
                .FirstOrDefaultAsync(o => o.Id == orderId);

            if (order == null)
                return Json(new { success = false, message = "Không tìm thấy đơn hàng." });

            if (order.PickupAreaId != dispatcher.AreaId.Value && order.DeliveryAreaId != dispatcher.AreaId.Value)
                return Json(new { success = false, message = "Bạn không có quyền xác nhận thanh toán cho đơn thuộc khu vực khác." });

            if (order.PaymentMethod == "Online")
                return Json(new { success = false, message = "Không thể đánh dấu COD cho đơn thanh toán Online." });

            if (order.Status == OrderStatus.Returned || order.Status == OrderStatus.Cancelled)
                return Json(new { success = false, message = "Không thể xác nhận thu tiền cho đơn đã hủy hoặc hoàn trả." });

            if (order.PaymentStatus != PaymentStatus.Unpaid || order.Status != OrderStatus.Delivered)
                return Json(new { success = false, message = "Trạng thái đơn hàng hoặc thanh toán không hợp lệ." });

            order.PaymentStatus = PaymentStatus.Paid;
            order.PaymentMethod = "COD";
            order.PaymentTransactionId = $"COD_{DateTime.UtcNow:yyyyMMddHHmmss}";

            order.OrderLogs ??= new List<OrderLog>();
            order.OrderLogs.Add(new OrderLog
            {
                OrderId = order.Id,
                Status = order.Status,
                Time = DateTime.Now,
                Note = $"Điều phối viên {user.FullName} xác nhận thu tiền COD.",
                UpdatedBy = user.UserName
            });

            await _context.SaveChangesAsync();

            var customerUserId = await GetCustomerUserIdAsync(order.CustomerId);
            if (!string.IsNullOrWhiteSpace(customerUserId))
            {
                await CreateNotificationAsync(customerUserId, $"Đơn {order.TrackingCode} đã được xác nhận thu COD thành công.", order.Id);
            }
            return Json(new { success = true });
        }

        // ============================
        // Create (Tạo đơn)
        // ============================
        [Authorize(Roles = "Customer")]
        public async Task<IActionResult> Create()
        {
            var vm = new OrderViewModel
            {
                Order = new Order()
            };
            await PopulateOrderViewModelAsync(vm);
            return View(vm);
        }

        [HttpPost, Authorize(Roles = "Customer"), ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(OrderViewModel vm)
        {
            var user = await _userManager.GetUserAsync(User);
            var customer = user != null
                ? await _context.Customers.FirstOrDefaultAsync(c => c.UserId == user.Id)
                : null;

            if (customer == null)
            {
                ModelState.AddModelError(string.Empty, "Lỗi xác thực khách hàng.");
                await PopulateOrderViewModelAsync(vm);
                return View(vm);
            }

            if (!Enum.IsDefined(typeof(PayerType), vm.Payer))
            {
                ModelState.AddModelError(nameof(vm.Payer), "Người trả cước không hợp lệ.");
            }

            var paymentMethod = vm.Payer == PayerType.Receiver && string.IsNullOrWhiteSpace(vm.PaymentMethod)
                ? "COD"
                : vm.PaymentMethod?.Trim();

            if (paymentMethod != "COD" && paymentMethod != "Online")
            {
                ModelState.AddModelError(nameof(vm.PaymentMethod), "Hình thức thanh toán không hợp lệ.");
            }
            else if (vm.Payer == PayerType.Receiver && paymentMethod != "COD")
            {
                ModelState.AddModelError(nameof(vm.PaymentMethod), "Người nhận trả cước chỉ hỗ trợ thanh toán COD.");
            }

            var pickupArea = await _context.Areas.AsNoTracking()
                .FirstOrDefaultAsync(a => a.AreaId == vm.Order.PickupAreaId && a.IsActive);
            if (pickupArea == null)
            {
                ModelState.AddModelError("Order.PickupAreaId", "Khu vực lấy hàng không tồn tại hoặc đang ngừng hoạt động.");
            }

            var deliveryArea = await _context.Areas.AsNoTracking()
                .FirstOrDefaultAsync(a => a.AreaId == vm.Order.DeliveryAreaId && a.IsActive);
            if (deliveryArea == null)
            {
                ModelState.AddModelError("Order.DeliveryAreaId", "Khu vực giao hàng không tồn tại hoặc đang ngừng hoạt động.");
            }

            if (vm.Order.WeightKg <= 0)
            {
                ModelState.AddModelError("Order.WeightKg", "Trọng lượng phải lớn hơn 0.");
            }

            if (vm.Order.DistanceKm <= 0)
            {
                ModelState.AddModelError("Order.DistanceKm", "Khoảng cách phải lớn hơn 0.");
            }

            var pricing = await _pricingService.CalculateOrderPriceAsync(
                vm.Order.PickupAreaId,
                vm.Order.DeliveryAreaId,
                (double)vm.Order.DistanceKm,
                (double)vm.Order.WeightKg);

            if (!pricing.Success)
            {
                ModelState.AddModelError(string.Empty, pricing.ErrorMessage ?? "Không thể tính cước phí cho đơn hàng.");
            }

            if (!ModelState.IsValid)
            {
                await PopulateOrderViewModelAsync(vm);
                return View(vm);
            }

            var order = new Order
            {
                CustomerId = customer.Id,
                PickupAreaId = vm.Order.PickupAreaId,
                DeliveryAreaId = vm.Order.DeliveryAreaId,
                PickupAddress = vm.Order.PickupAddress.Trim(),
                DeliveryAddress = vm.Order.DeliveryAddress.Trim(),
                DistanceKm = vm.Order.DistanceKm,
                WeightKg = vm.Order.WeightKg,
                ReceiverName = vm.Order.ReceiverName.Trim(),
                ReceiverPhone = vm.Order.ReceiverPhone.Trim(),
                TotalPrice = pricing.TotalPrice,
                Payer = vm.Payer,
                PaymentMethod = paymentMethod!,
                PaymentStatus = (vm.Payer == PayerType.Sender && paymentMethod == "Online")
                    ? PaymentStatus.ProcessingOnline
                    : PaymentStatus.Unpaid,
                Status = OrderStatus.Pending,
                CreatedAt = DateTime.Now,
                OrderLogs = new List<OrderLog>
                {
                    new OrderLog
                    {
                        Status = OrderStatus.Pending,
                        Time = DateTime.Now,
                        Note = "Khách hàng tạo đơn hàng mới.",
                        UpdatedBy = user!.UserName
                    }
                }
            };

            await using var transaction = await _context.Database.BeginTransactionAsync();
            _context.Orders.Add(order);
            await _context.SaveChangesAsync();

            order.TrackingCode = $"MVD{order.CreatedAt:ddMMyyyy}{order.Id:D4}";
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            await CreateNotificationAsync(customer.UserId, $"Đơn hàng {order.TrackingCode} đã được tạo thành công. Chúng tôi sẽ xử lý ngay.", order.Id);

            var dispatcherUserIds = await GetDispatchersByAreaAsync(order.PickupAreaId);
            if (dispatcherUserIds.Any())
            {
                await CreateNotificationsAsync(dispatcherUserIds, $"Có đơn hàng mới {order.TrackingCode} cần điều phối tại khu vực của bạn.", order.Id);
            }

            return RedirectToAction(nameof(Details), new { id = order.Id });
        }

        // ============================
        // CUSTOMER: My Orders
        // ============================
        [Authorize(Roles = "Customer")]
        public async Task<IActionResult> MyOrders()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return RedirectToAction("Login", "Auth");

            var customer = await _context.Customers.FirstOrDefaultAsync(c => c.UserId == user.Id);
            if (customer == null)
            {
                return View(new List<Order>());
            }

            var orders = await _context.Orders.Where(o => o.CustomerId == customer.Id)
                .Include(o => o.PickupArea).Include(o => o.DeliveryArea)
                .Include(o => o.Dispatcher).ThenInclude(d => d!.User)
                .Include(o => o.Shipper).ThenInclude(s => s!.User)
                .OrderByDescending(o => o.CreatedAt)
                .ToListAsync();

            return View(orders);
        }

        // ============================
        // Edit (Sửa đơn)
        // ============================
        [Authorize(Roles = "Admin,Dispatcher,Customer")]
        public async Task<IActionResult> Edit(int id)
        {
            var userId = _userManager.GetUserId(User);
            if (string.IsNullOrEmpty(userId)) return Challenge();

            var order = await _context.Orders.Include(o => o.Customer).FirstOrDefaultAsync(o => o.Id == id);
            if (order == null) return NotFound();

            if (User.IsInRole("Customer"))
            {
                var customer = await _context.Customers.FirstOrDefaultAsync(c => c.UserId == userId);
                if (customer == null || order.CustomerId != customer.Id)
                    return Forbid();

                if (order.Status != OrderStatus.Pending)
                {
                    TempData["Error"] = "Bạn chỉ được sửa đơn hàng chờ xử lý của chính mình.";
                    return RedirectToAction(nameof(Details), new { id });
                }
            }
            else if (User.IsInRole("Dispatcher"))
            {
                var dispatcher = await _context.Employees
                    .FirstOrDefaultAsync(e => e.UserId == userId && e.Role == EmployeeRole.Dispatcher);
                if (dispatcher == null || !dispatcher.AreaId.HasValue ||
                    (order.PickupAreaId != dispatcher.AreaId.Value && order.DeliveryAreaId != dispatcher.AreaId.Value))
                {
                    return Forbid();
                }
            }
            else if (!User.IsInRole("Admin"))
            {
                return Forbid();
            }

            var vm = new OrderViewModel
            {
                Order = order,
                Payer = order.Payer,
                PaymentMethod = order.PaymentMethod
            };
            await PopulateOrderViewModelAsync(vm);
            return View(vm);
        }

        [HttpPost, Authorize(Roles = "Admin,Dispatcher,Customer"), ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, OrderViewModel vm)
        {
            if (id != vm.Order.Id) return NotFound();

            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            await using var transaction = await _context.Database.BeginTransactionAsync();

            var order = await _context.Orders
                .Include(o => o.OrderLogs)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (order == null) return NotFound();

            if (User.IsInRole("Customer"))
            {
                var customer = await _context.Customers.FirstOrDefaultAsync(c => c.UserId == user.Id);
                if (customer == null || order.CustomerId != customer.Id)
                    return Forbid();

                if (order.Status != OrderStatus.Pending)
                {
                    TempData["Error"] = "Bạn chỉ được sửa đơn hàng đang ở trạng thái chờ xử lý.";
                    return RedirectToAction(nameof(Details), new { id });
                }
            }
            else if (User.IsInRole("Dispatcher"))
            {
                var dispatcher = await _context.Employees
                    .FirstOrDefaultAsync(e => e.UserId == user.Id && e.Role == EmployeeRole.Dispatcher);
                if (dispatcher == null || !dispatcher.AreaId.HasValue ||
                    (order.PickupAreaId != dispatcher.AreaId.Value && order.DeliveryAreaId != dispatcher.AreaId.Value))
                {
                    return Forbid();
                }
            }
            else if (!User.IsInRole("Admin"))
            {
                return Forbid();
            }

            var pickupArea = await _context.Areas.AsNoTracking()
                .FirstOrDefaultAsync(a => a.AreaId == vm.Order.PickupAreaId && a.IsActive);
            if (pickupArea == null)
            {
                ModelState.AddModelError("Order.PickupAreaId", "Khu vực lấy hàng không tồn tại hoặc đang ngừng hoạt động.");
            }

            var deliveryArea = await _context.Areas.AsNoTracking()
                .FirstOrDefaultAsync(a => a.AreaId == vm.Order.DeliveryAreaId && a.IsActive);
            if (deliveryArea == null)
            {
                ModelState.AddModelError("Order.DeliveryAreaId", "Khu vực giao hàng không tồn tại hoặc đang ngừng hoạt động.");
            }

            if (vm.Order.WeightKg <= 0)
                ModelState.AddModelError("Order.WeightKg", "Trọng lượng phải lớn hơn 0.");

            if (vm.Order.DistanceKm <= 0)
                ModelState.AddModelError("Order.DistanceKm", "Khoảng cách phải lớn hơn 0.");

            string updatedPaymentMethod = order.PaymentMethod;
            PayerType updatedPayer = order.Payer;

            if (order.Status == OrderStatus.Pending)
            {
                updatedPayer = vm.Order.Payer;
                if (!Enum.IsDefined(typeof(PayerType), updatedPayer))
                {
                    ModelState.AddModelError("Order.Payer", "Người trả cước không hợp lệ.");
                }

                updatedPaymentMethod = updatedPayer == PayerType.Receiver && string.IsNullOrWhiteSpace(vm.Order.PaymentMethod)
                    ? "COD"
                    : vm.Order.PaymentMethod?.Trim() ?? string.Empty;

                if (updatedPaymentMethod != "COD" && updatedPaymentMethod != "Online")
                {
                    ModelState.AddModelError("Order.PaymentMethod", "Hình thức thanh toán không hợp lệ.");
                }
                else if (updatedPayer == PayerType.Receiver && updatedPaymentMethod != "COD")
                {
                    ModelState.AddModelError("Order.PaymentMethod", "Người nhận trả cước chỉ hỗ trợ thanh toán COD.");
                }
            }

            var pricing = await _pricingService.CalculateOrderPriceAsync(
                vm.Order.PickupAreaId,
                vm.Order.DeliveryAreaId,
                (double)vm.Order.DistanceKm,
                (double)vm.Order.WeightKg);

            if (!pricing.Success)
            {
                ModelState.AddModelError(string.Empty, pricing.ErrorMessage ?? "Không thể tính lại cước phí đơn hàng.");
            }

            if (order.PaymentStatus == PaymentStatus.Paid && pricing.TotalPrice != order.TotalPrice)
            {
                ModelState.AddModelError(string.Empty, "Đơn hàng đã thanh toán không thể thay đổi thông số làm sai lệch cước phí.");
            }

            if (!ModelState.IsValid)
            {
                vm.Order.Status = order.Status;
                vm.Order.TotalPrice = order.TotalPrice;
                await PopulateOrderViewModelAsync(vm);
                return View(vm);
            }

            order.PickupAreaId = vm.Order.PickupAreaId;
            order.DeliveryAreaId = vm.Order.DeliveryAreaId;
            order.PickupAddress = vm.Order.PickupAddress.Trim();
            order.DeliveryAddress = vm.Order.DeliveryAddress.Trim();
            order.DistanceKm = vm.Order.DistanceKm;
            order.WeightKg = vm.Order.WeightKg;
            order.ReceiverName = vm.Order.ReceiverName.Trim();
            order.ReceiverPhone = vm.Order.ReceiverPhone.Trim();
            order.TotalPrice = pricing.TotalPrice;

            if (order.Status == OrderStatus.Pending)
            {
                bool paymentConfigChanged = order.Payer != updatedPayer || order.PaymentMethod != updatedPaymentMethod;
                order.Payer = updatedPayer;
                order.PaymentMethod = updatedPaymentMethod;

                if (paymentConfigChanged)
                {
                    if (order.PaymentStatus == PaymentStatus.Paid)
                    {
                        var customerUserId = await GetCustomerUserIdAsync(order.CustomerId);
                        await RefundOrderToCustomerWalletAsync(
                            order,
                            customerUserId,
                            $"Hoàn tiền đơn hàng {order.TrackingCode} do thay đổi phương thức thanh toán",
                            user.UserName ?? "System");
                    }

                    order.PaymentStatus = (order.Payer == PayerType.Sender && order.PaymentMethod == "Online")
                        ? PaymentStatus.ProcessingOnline
                        : PaymentStatus.Unpaid;
                    order.PaymentTransactionId = null;
                }
            }

            var editorName = !string.IsNullOrWhiteSpace(user.FullName) ? user.FullName : (user.UserName ?? "Hệ thống");
            order.OrderLogs ??= new List<OrderLog>();
            order.OrderLogs.Add(new OrderLog
            {
                OrderId = order.Id,
                Status = order.Status,
                Time = DateTime.Now,
                Note = $"Đơn hàng được chỉnh sửa bởi {editorName}.",
                UpdatedBy = user.UserName
            });

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            await NotifyOrderStakeholdersAsync(order, $"Đơn {order.TrackingCode} đã được chỉnh sửa bởi {editorName}.", user.Id);

            return RedirectToAction(nameof(Details), new { id = order.Id });
        }

        // ============================
        // Delete (Admin / Owner when Pending)
        // ============================
        [Authorize(Roles = "Admin,Customer")]
        public async Task<IActionResult> Delete(int id)
        {
            var userId = _userManager.GetUserId(User);
            if (string.IsNullOrEmpty(userId)) return Challenge();

            var order = await _context.Orders
                .Include(o => o.Customer).ThenInclude(c => c.User)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (order == null) return NotFound();

            if (User.IsInRole("Customer"))
            {
                var customer = await _context.Customers.FirstOrDefaultAsync(c => c.UserId == userId);
                if (customer == null || order.CustomerId != customer.Id)
                    return Forbid();
            }

            if (order.Status != OrderStatus.Pending)
            {
                TempData["Error"] = "Chỉ có thể xóa đơn hàng đang ở trạng thái chờ xử lý.";
                return RedirectToAction(User.IsInRole("Customer") ? nameof(MyOrders) : nameof(Index));
            }

            return View(order);
        }

        [HttpPost, ActionName("Delete"), Authorize(Roles = "Admin,Customer"), ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var userId = _userManager.GetUserId(User);
            if (string.IsNullOrEmpty(userId)) return Challenge();

            var order = await _context.Orders
                .Include(o => o.Customer)
                .Include(o => o.Dispatcher).ThenInclude(d => d!.User)
                .Include(o => o.Shipper).ThenInclude(s => s!.User)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (order == null) return NotFound();

            bool isCustomer = User.IsInRole("Customer");
            if (isCustomer)
            {
                var customer = await _context.Customers.FirstOrDefaultAsync(c => c.UserId == userId);
                if (customer == null || order.CustomerId != customer.Id)
                    return Forbid();
            }

            if (order.Status != OrderStatus.Pending || order.PaymentStatus == PaymentStatus.Paid)
            {
                TempData["Error"] = "Chỉ có thể xóa đơn hàng đang chờ xử lý và chưa thanh toán.";
                return RedirectToAction(isCustomer ? nameof(MyOrders) : nameof(Index));
            }

            var trackingCode = order.TrackingCode;
            var recipients = new List<string>();

            var customerUserId = await GetCustomerUserIdAsync(order.CustomerId);
            if (!string.IsNullOrWhiteSpace(customerUserId)) recipients.Add(customerUserId);

            var dispatcherUserId = await GetEmployeeUserIdAsync(order.DispatcherId);
            if (!string.IsNullOrWhiteSpace(dispatcherUserId)) recipients.Add(dispatcherUserId);

            var shipperUserId = await GetEmployeeUserIdAsync(order.ShipperId);
            if (!string.IsNullOrWhiteSpace(shipperUserId)) recipients.Add(shipperUserId);

            if (recipients.Any())
            {
                await CreateNotificationsAsync(recipients, $"Đơn hàng {trackingCode} đã bị xóa.", null);
            }

            _context.Orders.Remove(order);
            await _context.SaveChangesAsync();

            TempData["Message"] = $"Đã xóa đơn hàng {trackingCode}.";
            return RedirectToAction(isCustomer ? nameof(MyOrders) : nameof(Index));
        }

        // ============================
        // Tracking (Public, Redacted)
        // ============================
        [AllowAnonymous]
        public IActionResult Tracking() => View();

        [HttpPost, AllowAnonymous, ValidateAntiForgeryToken]
        public async Task<IActionResult> Tracking(string trackingCode)
        {
            if (string.IsNullOrWhiteSpace(trackingCode))
            {
                ViewBag.Error = "Vui lòng nhập mã vận đơn.";
                return View();
            }

            var normalizedCode = trackingCode.Trim();
            var exists = await _context.Orders
                .AsNoTracking()
                .AnyAsync(o => o.TrackingCode == normalizedCode);

            if (!exists)
            {
                ViewBag.Error = "Không tìm thấy đơn hàng.";
                return View();
            }

            return RedirectToAction(nameof(PublicDetails), new { trackingCode = normalizedCode });
        }

        [HttpGet, AllowAnonymous]
        public async Task<IActionResult> PublicDetails(string? trackingCode)
        {
            if (string.IsNullOrWhiteSpace(trackingCode))
            {
                return RedirectToAction(nameof(Tracking));
            }

            var normalizedCode = trackingCode.Trim();
            var order = await _context.Orders
                .AsNoTracking()
                .Include(o => o.PickupArea)
                .Include(o => o.DeliveryArea)
                .Include(o => o.OrderLogs)
                .FirstOrDefaultAsync(o => o.TrackingCode == normalizedCode);

            if (order == null)
            {
                TempData["Error"] = "Không tìm thấy đơn hàng với mã vận đơn đã nhập.";
                return RedirectToAction(nameof(Tracking));
            }

            var vm = new PublicOrderTrackingViewModel
            {
                TrackingCode = order.TrackingCode,
                Status = order.Status,
                CreatedAt = order.CreatedAt,
                PickupAreaName = order.PickupArea.AreaName,
                DeliveryAreaName = order.DeliveryArea.AreaName,
                Logs = (order.OrderLogs ?? Enumerable.Empty<OrderLog>())
                    .OrderByDescending(l => l.Time)
                    .Select(l => new PublicOrderTrackingLogItem
                    {
                        Status = l.Status,
                        Time = l.Time
                    })
                    .ToList()
            };

            return View(vm);
        }

        // ============================
        // ConfirmCodCollection
        // ============================
        [HttpPost, Authorize(Roles = "Shipper"), ValidateAntiForgeryToken]
        public async Task<IActionResult> ConfirmCodCollection(int orderId)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Forbid();

            var shipper = await _context.Employees
                .FirstOrDefaultAsync(e => e.UserId == user.Id && e.Role == EmployeeRole.Shipper);

            if (shipper == null)
                return Json(new { success = false, message = "Không tìm thấy thông tin Shipper." });

            await using var transaction = await _context.Database.BeginTransactionAsync();

            var order = await _context.Orders
                .Include(o => o.OrderLogs)
                .FirstOrDefaultAsync(o => o.Id == orderId);

            if (order == null)
                return Json(new { success = false, message = "Không tìm thấy đơn hàng." });

            if (order.ShipperId != shipper.Id)
                return Json(new { success = false, message = "Bạn không phụ trách đơn này." });

            if (order.PaymentMethod != "COD")
                return Json(new { success = false, message = "Đơn hàng này không phải thanh toán COD." });

            if (order.PaymentStatus != PaymentStatus.Unpaid)
                return Json(new { success = false, message = "Đơn hàng đã được thanh toán hoặc đã xử lý trước đó." });

            bool validStage =
                (order.Status == OrderStatus.Picking && order.Payer == PayerType.Sender) ||
                (order.Status == OrderStatus.Delivering && order.Payer == PayerType.Receiver);

            if (!validStage)
                return Json(new { success = false, message = "Trạng thái đơn hàng hiện tại không cho phép xác nhận thu COD." });

            order.PaymentStatus = PaymentStatus.Paid;
            order.PaymentTransactionId = $"COD_COLLECTED_BY_{user.UserName}_{DateTime.UtcNow:yyyyMMddHHmmss}";

            await ProcessWalletTransaction(
                shipper.UserId,
                -order.TotalPrice,
                "COD_DEDUCT",
                $"Thu hộ COD đơn hàng {order.TrackingCode}",
                order.Id
            );

            order.OrderLogs ??= new List<OrderLog>();
            order.OrderLogs.Add(new OrderLog
            {
                OrderId = order.Id,
                Status = order.Status,
                Time = DateTime.Now,
                Note = $"Shipper {user.FullName} xác nhận đã thu tiền COD.",
                UpdatedBy = user.UserName
            });

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            var customerUserId = await GetCustomerUserIdAsync(order.CustomerId);
            if (!string.IsNullOrWhiteSpace(customerUserId))
            {
                await CreateNotificationAsync(customerUserId, $"Shipper {user.FullName} đã xác nhận thu tiền COD cho đơn {order.TrackingCode}.", order.Id);
            }

            var dispatcherUserId = await GetEmployeeUserIdAsync(order.DispatcherId);
            if (!string.IsNullOrWhiteSpace(dispatcherUserId))
            {
                await CreateNotificationAsync(dispatcherUserId, $"Shipper {user.FullName} đã xác nhận thu tiền COD cho đơn {order.TrackingCode}.", order.Id);
            }

            return Json(new { success = true });
        }

        // ============================
        // Cancel Order
        // ============================
        [HttpPost, Authorize(Roles = "Customer"), ValidateAntiForgeryToken]
        public async Task<IActionResult> Cancel(int orderId)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Forbid();

            var customer = await _context.Customers.FirstOrDefaultAsync(c => c.UserId == user.Id);
            if (customer == null) return Json(new { success = false, message = "Lỗi dữ liệu khách hàng." });

            await using var transaction = await _context.Database.BeginTransactionAsync();

            var order = await _context.Orders
                .Include(o => o.OrderLogs)
                .FirstOrDefaultAsync(o => o.Id == orderId);

            if (order == null) return Json(new { success = false, message = "Không tìm thấy đơn hàng." });
            if (order.CustomerId != customer.Id) return Json(new { success = false, message = "Bạn không sở hữu đơn hàng này." });
            if (order.Status != OrderStatus.Pending) return Json(new { success = false, message = "Đơn hàng đã được tiếp nhận, không thể hủy." });

            if (order.ShipmentBatchId.HasValue)
            {
                var batch = await _context.ShipmentBatches.FindAsync(order.ShipmentBatchId.Value);
                if (batch != null)
                {
                    if (batch.Status != ShipmentBatchStatus.Created)
                        return Json(new { success = false, message = "Đơn hàng đã nằm trong lô đang vận chuyển." });

                    order.ShipmentBatchId = null;
                }
            }

            order.Status = OrderStatus.Cancelled;

            if (order.PaymentStatus == PaymentStatus.Paid && order.Payer == PayerType.Sender)
            {
                await RefundOrderToCustomerWalletAsync(
                    order,
                    customer.UserId,
                    $"Hoàn tiền đơn hàng {order.TrackingCode} (Khách hàng hủy đơn)",
                    "System");
            }

            order.OrderLogs ??= new List<OrderLog>();
            order.OrderLogs.Add(new OrderLog
            {
                OrderId = order.Id,
                Status = OrderStatus.Cancelled,
                Time = DateTime.Now,
                Note = $"Khách hàng {user.FullName} đã hủy đơn.",
                UpdatedBy = user.UserName
            });

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            var recipients = new List<string>();
            recipients.AddRange(await GetDispatchersByAreaAsync(order.PickupAreaId));

            if (order.PickupAreaId != order.DeliveryAreaId)
            {
                recipients.AddRange(await GetDispatchersByAreaAsync(order.DeliveryAreaId));
            }

            var assignedDispatcherUserId = await GetEmployeeUserIdAsync(order.DispatcherId);
            if (!string.IsNullOrWhiteSpace(assignedDispatcherUserId))
                recipients.Add(assignedDispatcherUserId);

            var shipperUserId = await GetEmployeeUserIdAsync(order.ShipperId);
            if (!string.IsNullOrWhiteSpace(shipperUserId))
                recipients.Add(shipperUserId);

            var otherReceivers = recipients.Where(id => id != customer.UserId).Distinct().ToList();
            if (otherReceivers.Any())
            {
                await CreateNotificationsAsync(otherReceivers, $"Đơn {order.TrackingCode} đã bị hủy bởi khách hàng {user.FullName}.", order.Id);
            }

            await CreateNotificationAsync(customer.UserId, $"Đơn {order.TrackingCode} đã bị hủy bởi bạn.", order.Id);

            return Json(new { success = true });
        }

        // ============================
        // CUSTOMER: Tạo lại đơn hàng (Re-order)
        // ============================
        [Authorize(Roles = "Customer")]
        public async Task<IActionResult> Reorder(int id)
        {
            var order = await _context.Orders.FindAsync(id);
            if (order == null) return NotFound();

            var user = await _userManager.GetUserAsync(User);
            var customer = await _context.Customers.FirstOrDefaultAsync(c => c.UserId == user!.Id);

            if (customer == null || order.CustomerId != customer.Id)
            {
                return Forbid();
            }

            var vm = new OrderViewModel
            {
                Order = new Order
                {
                    PickupAreaId = order.PickupAreaId,
                    DeliveryAreaId = order.DeliveryAreaId,
                    PickupAddress = order.PickupAddress,
                    DeliveryAddress = order.DeliveryAddress,
                    DistanceKm = order.DistanceKm,
                    WeightKg = order.WeightKg,
                    ReceiverName = order.ReceiverName,
                    ReceiverPhone = order.ReceiverPhone,
                },
                Payer = order.Payer,
                PaymentMethod = order.PaymentMethod
            };
            await PopulateOrderViewModelAsync(vm);
            return View("Create", vm);
        }

        // ============================
        // HÀM TIỆN ÍCH: Xử lý giao dịch ví (luôn chạy trong transaction)
        // ============================
        private async Task ProcessWalletTransaction(string userId, decimal amount, string type, string description, int orderId)
        {
            bool startedLocalTx = _context.Database.CurrentTransaction == null;
            await using var localTransaction = startedLocalTx
                ? await _context.Database.BeginTransactionAsync()
                : null;

            if (type == "REFUND")
            {
                bool duplicateRefund = await _context.WalletTransactions
                    .AnyAsync(wt => wt.RelatedOrderId == orderId && wt.Type == "REFUND");
                if (duplicateRefund)
                    throw new InvalidOperationException($"Đơn hàng #{orderId} đã được hoàn tiền trước đó.");
            }

            var wallet = await _context.Wallets.FirstOrDefaultAsync(w => w.UserId == userId);
            if (wallet == null)
            {
                wallet = new Wallet { UserId = userId, Balance = 0 };
                _context.Wallets.Add(wallet);
            }

            wallet.Balance += amount;
            wallet.LastUpdated = DateTime.Now;

            var transaction = new WalletTransaction
            {
                Wallet = wallet,
                Amount = amount,
                Type = type,
                Description = description,
                RelatedOrderId = orderId,
                CreatedAt = DateTime.Now
            };
            _context.WalletTransactions.Add(transaction);

            if (startedLocalTx && localTransaction != null)
            {
                await _context.SaveChangesAsync();
                await localTransaction.CommitAsync();
            }
        }
    }
}
