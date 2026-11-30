using BTLWebVanChuyen.Data;
using BTLWebVanChuyen.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BTLWebVanChuyen.Controllers
{
    [Authorize(Roles = "Dispatcher, Admin")]
    public class ShipmentBatchController : Controller
    {
        private const int MAX_ORDERS_PER_BATCH = 50;

        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;

        public ShipmentBatchController(ApplicationDbContext context, UserManager<ApplicationUser> userManager)
        {
            _context = context;
            _userManager = userManager;
        }

        private async Task<(bool IsAdmin, Employee? Dispatcher)> GetActorContextAsync()
        {
            if (User.IsInRole("Admin"))
            {
                return (true, null);
            }

            var userId = _userManager.GetUserId(User);
            if (string.IsNullOrEmpty(userId))
            {
                return (false, null);
            }

            var dispatcher = await _context.Employees
                .FirstOrDefaultAsync(e => e.UserId == userId && e.Role == EmployeeRole.Dispatcher);

            return (false, dispatcher);
        }

        // ==========================================
        // 1. DANH SÁCH LÔ HÀNG (INDEX)
        // ==========================================
        public async Task<IActionResult> Index()
        {
            var (isAdmin, dispatcher) = await GetActorContextAsync();

            IQueryable<ShipmentBatch> query = _context.ShipmentBatches
                .Include(b => b.OriginWarehouse).ThenInclude(w => w!.Area)
                .Include(b => b.DestinationWarehouse).ThenInclude(w => w!.Area)
                .Include(b => b.Orders);

            if (isAdmin)
            {
                ViewBag.IsAdmin = true;
                ViewBag.CurrentAreaId = 0;
            }
            else
            {
                if (dispatcher == null || !dispatcher.AreaId.HasValue) return Forbid();

                ViewBag.IsAdmin = false;
                ViewBag.CurrentAreaId = dispatcher.AreaId.Value;

                query = query.Where(b =>
                    b.OriginWarehouse!.AreaId == dispatcher.AreaId.Value ||
                    b.DestinationWarehouse!.AreaId == dispatcher.AreaId.Value);
            }

            return View(await query.OrderByDescending(b => b.CreatedAt).ToListAsync());
        }

        // ==========================================
        // 2. CHI TIẾT LÔ HÀNG (DETAILS)
        // ==========================================
        public async Task<IActionResult> Details(int id)
        {
            var (isAdmin, dispatcher) = await GetActorContextAsync();

            var batch = await _context.ShipmentBatches
                .Include(b => b.OriginWarehouse).ThenInclude(w => w!.Area)
                .Include(b => b.DestinationWarehouse).ThenInclude(w => w!.Area)
                .Include(b => b.Shipper).ThenInclude(s => s!.User)
                .Include(b => b.Orders).ThenInclude(o => o.Customer).ThenInclude(c => c.User)
                .Include(b => b.BatchLogs)
                .FirstOrDefaultAsync(b => b.Id == id);

            if (batch == null) return NotFound();

            if (isAdmin)
            {
                ViewBag.IsAdmin = true;
                ViewBag.CurrentAreaId = 0;
            }
            else
            {
                if (dispatcher == null || !dispatcher.AreaId.HasValue) return Forbid();

                int areaId = dispatcher.AreaId.Value;
                if (batch.OriginWarehouse?.AreaId != areaId && batch.DestinationWarehouse?.AreaId != areaId)
                {
                    return Forbid();
                }

                ViewBag.IsAdmin = false;
                ViewBag.CurrentAreaId = areaId;
            }

            return View(batch);
        }

        // ==========================================
        // 3. TRANG TẠO LÔ - GOM ĐƠN (CREATE - GET)
        // ==========================================
        public async Task<IActionResult> Create()
        {
            var (isAdmin, dispatcher) = await GetActorContextAsync();

            if (isAdmin)
            {
                TempData["Error"] = "Chức năng gom đơn dành cho Điều phối viên tại từng khu vực cụ thể.";
                return RedirectToAction(nameof(Index));
            }

            if (dispatcher == null || !dispatcher.AreaId.HasValue) return Forbid();
            int currentAreaId = dispatcher.AreaId.Value;

            // A. Lấy đơn GIAO ĐI (Forward): PickupSuccess, Đang ở kho mình, Cần đi kho khác
            var forwardOrders = await _context.Orders
                .Include(o => o.DeliveryArea).Include(o => o.PickupWarehouse).Include(o => o.PickupArea)
                .Where(o => o.Status == OrderStatus.PickupSuccess
                         && o.PickupAreaId == currentAreaId
                         && o.PickupAreaId != o.DeliveryAreaId
                         && o.ShipmentBatchId == null)
                .ToListAsync();

            // B. Lấy đơn HOÀN VỀ (Return): ReadyToReturn, Đang ở kho mình (Kho Giao cũ)
            var returnOrders = await _context.Orders
                .Include(o => o.PickupArea).Include(o => o.DeliveryArea).Include(o => o.PickupWarehouse)
                .Where(o => o.Status == OrderStatus.ReadyToReturn
                         && o.DeliveryAreaId == currentAreaId
                         && o.PickupAreaId != o.DeliveryAreaId
                         && o.ShipmentBatchId == null)
                .ToListAsync();

            var allPendingOrders = forwardOrders.Concat(returnOrders).ToList();

            // Lấy danh sách kho đích (Khác khu vực hiện tại)
            ViewBag.DestWarehouses = await _context.Warehouses
                .Include(w => w.Area)
                .Where(w => w.AreaId != currentAreaId)
                .ToListAsync();

            ViewBag.Shippers = await _context.Employees.Where(e => e.Role == EmployeeRole.Shipper).Include(e => e.User).ToListAsync();

            return View(allPendingOrders);
        }

        // ==========================================
        // 4. XỬ LÝ TẠO LÔ (CREATE - POST)
        // ==========================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(List<int> orderIds, int destinationWarehouseId, int? shipperId)
        {
            var (isAdmin, dispatcher) = await GetActorContextAsync();
            if (isAdmin)
                return Json(new { success = false, message = "Chức năng gom đơn dành cho Điều phối viên tại từng khu vực cụ thể." });

            if (dispatcher == null || !dispatcher.AreaId.HasValue)
                return Forbid();

            int currentAreaId = dispatcher.AreaId.Value;

            var distinctOrderIds = orderIds?.Distinct().ToList() ?? new List<int>();
            if (!distinctOrderIds.Any())
                return Json(new { success = false, message = "Chưa chọn đơn hàng." });

            if (distinctOrderIds.Count > MAX_ORDERS_PER_BATCH)
                return Json(new { success = false, message = $"Quá giới hạn {MAX_ORDERS_PER_BATCH} đơn." });

            var destWarehouse = await _context.Warehouses.FindAsync(destinationWarehouseId);
            if (destWarehouse == null)
                return Json(new { success = false, message = "Kho đích không tồn tại." });

            if (destWarehouse.AreaId == currentAreaId)
                return Json(new { success = false, message = "Kho đích phải thuộc khu vực khác khu vực hiện tại." });

            if (shipperId.HasValue)
            {
                bool validShipper = await _context.Employees.AnyAsync(e => e.Id == shipperId.Value && e.Role == EmployeeRole.Shipper);
                if (!validShipper)
                    return Json(new { success = false, message = "Tài xế được chọn không hợp lệ." });
            }

            var userName = User.Identity?.Name ?? dispatcher.UserId;

            await using var transaction = await _context.Database.BeginTransactionAsync();

            var orders = await _context.Orders
                .Where(o => distinctOrderIds.Contains(o.Id))
                .ToListAsync();

            if (orders.Count != distinctOrderIds.Count)
                return Json(new { success = false, message = "Có đơn hàng không tồn tại trong hệ thống." });

            foreach (var order in orders)
            {
                if (order.ShipmentBatchId != null)
                    return Json(new { success = false, message = $"Đơn {order.TrackingCode} đã thuộc một lô hàng khác." });

                if (order.PickupAreaId == order.DeliveryAreaId)
                    return Json(new { success = false, message = $"Đơn {order.TrackingCode} là đơn nội vùng, không thể gom lô liên tỉnh." });

                bool validForward = order.Status == OrderStatus.PickupSuccess
                    && order.PickupAreaId == currentAreaId
                    && order.DeliveryAreaId == destWarehouse.AreaId;

                bool validReturn = order.Status == OrderStatus.ReadyToReturn
                    && order.DeliveryAreaId == currentAreaId
                    && order.PickupAreaId == destWarehouse.AreaId;

                if (!validForward && !validReturn)
                    return Json(new { success = false, message = $"Đơn {order.TrackingCode} không hợp lệ với tuyến đường hoặc trạng thái hiện tại." });
            }

            int originWarehouseId = 0;
            var candidateWarehouseIds = orders
                .Select(o => o.Status == OrderStatus.ReadyToReturn ? o.DeliveryWarehouseId : o.PickupWarehouseId)
                .Where(wId => wId.HasValue)
                .Select(wId => wId!.Value)
                .Distinct()
                .ToList();

            if (candidateWarehouseIds.Any())
            {
                originWarehouseId = await _context.Warehouses
                    .Where(w => candidateWarehouseIds.Contains(w.Id) && w.AreaId == currentAreaId)
                    .Select(w => w.Id)
                    .FirstOrDefaultAsync();
            }

            if (originWarehouseId == 0)
            {
                originWarehouseId = await _context.Warehouses
                    .Where(w => w.AreaId == currentAreaId)
                    .Select(w => w.Id)
                    .FirstOrDefaultAsync();
            }

            if (originWarehouseId == 0)
                return Json(new { success = false, message = "Lỗi hệ thống: Không xác định được kho xuất phát tại khu vực hiện tại." });

            var batch = new ShipmentBatch
            {
                BatchCode = $"LO_{DateTime.Now:yyMMdd}_{Guid.NewGuid().ToString("N")[..6].ToUpper()}",
                OriginWarehouseId = originWarehouseId,
                DestinationWarehouseId = destinationWarehouseId,
                ShipperId = shipperId,
                Status = ShipmentBatchStatus.Created,
                CreatedAt = DateTime.Now
            };

            _context.ShipmentBatches.Add(batch);
            await _context.SaveChangesAsync();

            _context.ShipmentBatchLogs.Add(new ShipmentBatchLog
            {
                ShipmentBatchId = batch.Id,
                Status = ShipmentBatchStatus.Created,
                Note = "Khởi tạo lô hàng",
                UpdatedBy = userName
            });

            foreach (var order in orders)
            {
                order.ShipmentBatchId = batch.Id;

                if (order.Status == OrderStatus.ReadyToReturn)
                    order.DeliveryWarehouseId = originWarehouseId;
                else if (order.Status == OrderStatus.PickupSuccess)
                    order.PickupWarehouseId = originWarehouseId;

                _context.OrderLogs.Add(new OrderLog
                {
                    OrderId = order.Id,
                    Status = order.Status,
                    Time = DateTime.Now,
                    Note = $"Đóng vào Lô {batch.BatchCode}",
                    UpdatedBy = userName
                });
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return Json(new { success = true, message = "Tạo lô hàng thành công!" });
        }

        // ==========================================
        // 5. XUẤT BẾN (StartTransport)
        // ==========================================
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> StartTransport(int id)
        {
            var (isAdmin, dispatcher) = await GetActorContextAsync();

            var batch = await _context.ShipmentBatches
                .Include(b => b.OriginWarehouse)
                .Include(b => b.Orders)
                .FirstOrDefaultAsync(b => b.Id == id);

            // Chỉ cho phép xuất bến khi đang ở trạng thái Created
            if (batch == null || batch.Status != ShipmentBatchStatus.Created) return NotFound();

            // Check quyền: Admin được làm hết, Dispatcher phải đúng khu vực kho xuất
            if (!isAdmin)
            {
                if (dispatcher == null || !dispatcher.AreaId.HasValue || batch.OriginWarehouse?.AreaId != dispatcher.AreaId.Value)
                {
                    return Forbid();
                }
            }

            batch.Status = ShipmentBatchStatus.InTransit;
            var userName = User.Identity?.Name ?? "System";

            _context.ShipmentBatchLogs.Add(new ShipmentBatchLog
            {
                ShipmentBatchId = batch.Id,
                Status = ShipmentBatchStatus.InTransit,
                Note = "Xe xuất bến",
                UpdatedBy = userName
            });

            foreach (var order in batch.Orders)
            {
                // A. Giao đi
                if (order.Status == OrderStatus.PickupSuccess)
                {
                    order.Status = OrderStatus.InterAreaTransporting;
                    order.DeliveryWarehouseId = batch.DestinationWarehouseId;
                    _context.OrderLogs.Add(new OrderLog
                    {
                        OrderId = order.Id,
                        Status = OrderStatus.InterAreaTransporting,
                        Time = DateTime.Now,
                        Note = $"Xuất bến giao đi (Lô {batch.BatchCode})",
                        UpdatedBy = userName
                    });
                }
                // B. Hoàn về
                else if (order.Status == OrderStatus.ReadyToReturn)
                {
                    order.Status = OrderStatus.Returning;
                    _context.OrderLogs.Add(new OrderLog
                    {
                        OrderId = order.Id,
                        Status = OrderStatus.Returning,
                        Time = DateTime.Now,
                        Note = $"Xe xuất bến hoàn trả (Lô {batch.BatchCode})",
                        UpdatedBy = userName
                    });
                }
            }

            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Details), new { id });
        }

        // ==========================================
        // 6. NHẬP BẾN (CompleteTransport)
        // ==========================================
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> CompleteTransport(int id)
        {
            var (isAdmin, dispatcher) = await GetActorContextAsync();

            var batch = await _context.ShipmentBatches
                .Include(b => b.Orders)
                .Include(b => b.DestinationWarehouse)
                .FirstOrDefaultAsync(b => b.Id == id);

            if (batch == null || batch.Status != ShipmentBatchStatus.InTransit) return NotFound();

            // Check quyền: Chỉ Dispatcher ở KHO ĐÍCH (hoặc Admin) mới được nhập
            if (!isAdmin)
            {
                if (dispatcher == null || !dispatcher.AreaId.HasValue || batch.DestinationWarehouse?.AreaId != dispatcher.AreaId.Value)
                {
                    return Forbid();
                }
            }

            batch.Status = ShipmentBatchStatus.Completed;
            batch.CompletedAt = DateTime.Now;
            var userName = User.Identity?.Name ?? "System";

            _context.ShipmentBatchLogs.Add(new ShipmentBatchLog
            {
                ShipmentBatchId = batch.Id,
                Status = ShipmentBatchStatus.Completed,
                Note = "Nhập kho đích thành công",
                UpdatedBy = userName
            });

            foreach (var order in batch.Orders)
            {
                // A. Giao đi -> Đến kho giao
                if (order.Status == OrderStatus.InterAreaTransporting)
                {
                    order.Status = OrderStatus.ArrivedDeliveryHub;
                    _context.OrderLogs.Add(new OrderLog
                    {
                        OrderId = order.Id,
                        Status = OrderStatus.ArrivedDeliveryHub,
                        Time = DateTime.Now,
                        Note = $"Nhập kho giao (Lô {batch.BatchCode})",
                        UpdatedBy = userName
                    });
                }
                // B. Hoàn về -> Về kho gốc (Đích)
                else if (order.Status == OrderStatus.Returning)
                {
                    order.Status = OrderStatus.ArrivedPickupTerminal;
                    order.PickupWarehouseId = batch.DestinationWarehouseId;
                    order.ShipmentBatchId = null; // Giải phóng
                    _context.OrderLogs.Add(new OrderLog
                    {
                        OrderId = order.Id,
                        Status = OrderStatus.ArrivedPickupTerminal,
                        Time = DateTime.Now,
                        Note = $"Đã hoàn về kho gốc (Lô {batch.BatchCode})",
                        UpdatedBy = userName
                    });
                }
            }

            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Details), new { id });
        }

        // ==========================================
        // EDIT & DELETE
        // ==========================================

        // GET: ShipmentBatch/Edit/5
        public async Task<IActionResult> Edit(int? id)
        {
            if (id == null) return NotFound();

            var (isAdmin, dispatcher) = await GetActorContextAsync();

            var batch = await _context.ShipmentBatches
                .Include(b => b.OriginWarehouse)
                .FirstOrDefaultAsync(b => b.Id == id);

            if (batch == null) return NotFound();

            if (!isAdmin)
            {
                if (dispatcher == null || !dispatcher.AreaId.HasValue || batch.OriginWarehouse?.AreaId != dispatcher.AreaId.Value)
                {
                    return Forbid();
                }
            }

            // Chỉ cho phép sửa khi lô hàng chưa xuất bến (Status = Created)
            if (batch.Status != ShipmentBatchStatus.Created)
            {
                TempData["Error"] = "Không thể chỉnh sửa lô hàng đã xuất bến hoặc đã hoàn thành.";
                return RedirectToAction(nameof(Details), new { id = batch.Id });
            }

            int originAreaId = batch.OriginWarehouse?.AreaId ?? 0;

            ViewBag.DestWarehouses = await _context.Warehouses
                .Include(w => w.Area)
                .Where(w => w.AreaId != originAreaId)
                .ToListAsync();

            ViewBag.Shippers = await _context.Employees
                .Where(e => e.Role == EmployeeRole.Shipper)
                .Include(e => e.User)
                .ToListAsync();

            return View(batch);
        }

        // POST: ShipmentBatch/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, [Bind("Id,DestinationWarehouseId,ShipperId")] ShipmentBatch batch)
        {
            if (id != batch.Id) return NotFound();

            // BatchCode is server-generated and preserved from existingBatch; omitted from [Bind].
            ModelState.Remove(nameof(ShipmentBatch.BatchCode));

            var (isAdmin, dispatcher) = await GetActorContextAsync();

            var existingBatch = await _context.ShipmentBatches
                .Include(b => b.OriginWarehouse)
                .Include(b => b.Orders)
                .FirstOrDefaultAsync(b => b.Id == id);

            if (existingBatch == null) return NotFound();

            if (!isAdmin)
            {
                if (dispatcher == null || !dispatcher.AreaId.HasValue || existingBatch.OriginWarehouse?.AreaId != dispatcher.AreaId.Value)
                {
                    return Forbid();
                }
            }

            if (existingBatch.Status != ShipmentBatchStatus.Created)
            {
                TempData["Error"] = "Lô hàng này không còn ở trạng thái Mới tạo.";
                return RedirectToAction(nameof(Index));
            }

            int originAreaId = existingBatch.OriginWarehouse?.AreaId ?? 0;
            var destWarehouse = await _context.Warehouses.FindAsync(batch.DestinationWarehouseId);
            if (destWarehouse == null || destWarehouse.AreaId == originAreaId)
            {
                ModelState.AddModelError("DestinationWarehouseId", "Kho đích không hợp lệ hoặc trùng khu vực xuất phát.");
            }
            else if (existingBatch.Orders.Any())
            {
                bool hasIncompatibleOrders = existingBatch.Orders.Any(o =>
                    (o.Status == OrderStatus.ReadyToReturn ? o.PickupAreaId : o.DeliveryAreaId) != destWarehouse.AreaId);
                if (hasIncompatibleOrders)
                {
                    ModelState.AddModelError("DestinationWarehouseId", "Kho đích mới không khớp khu vực đích của các đơn hàng trong lô.");
                }
            }

            if (batch.ShipperId.HasValue)
            {
                bool validShipper = await _context.Employees.AnyAsync(e => e.Id == batch.ShipperId.Value && e.Role == EmployeeRole.Shipper);
                if (!validShipper)
                {
                    ModelState.AddModelError("ShipperId", "Tài xế được chọn không hợp lệ.");
                }
            }

            if (!ModelState.IsValid)
            {
                ViewBag.DestWarehouses = await _context.Warehouses
                    .Include(w => w.Area)
                    .Where(w => w.AreaId != originAreaId)
                    .ToListAsync();
                ViewBag.Shippers = await _context.Employees
                    .Where(e => e.Role == EmployeeRole.Shipper)
                    .Include(e => e.User)
                    .ToListAsync();
                batch.OriginWarehouse = existingBatch.OriginWarehouse;
                batch.BatchCode = existingBatch.BatchCode;
                return View(batch);
            }

            // Cập nhật các trường cho phép sửa
            existingBatch.DestinationWarehouseId = batch.DestinationWarehouseId;
            existingBatch.ShipperId = batch.ShipperId;

            // Ghi log sửa đổi
            var userName = User.Identity?.Name ?? "System";
            _context.ShipmentBatchLogs.Add(new ShipmentBatchLog
            {
                ShipmentBatchId = id,
                Status = existingBatch.Status,
                Time = DateTime.Now,
                Note = "Cập nhật thông tin lô hàng",
                UpdatedBy = userName
            });

            try
            {
                await _context.SaveChangesAsync();
                TempData["Message"] = "Cập nhật lô hàng thành công.";
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!await _context.ShipmentBatches.AnyAsync(e => e.Id == id)) return NotFound();
                else throw;
            }
            return RedirectToAction(nameof(Index));
        }

        // GET: ShipmentBatch/Delete/5
        public async Task<IActionResult> Delete(int? id)
        {
            if (id == null) return NotFound();

            var (isAdmin, dispatcher) = await GetActorContextAsync();

            var batch = await _context.ShipmentBatches
                .Include(b => b.OriginWarehouse)
                .Include(b => b.DestinationWarehouse)
                .Include(b => b.Shipper).ThenInclude(s => s!.User)
                .Include(b => b.Orders)
                .FirstOrDefaultAsync(m => m.Id == id);

            if (batch == null) return NotFound();

            if (!isAdmin)
            {
                if (dispatcher == null || !dispatcher.AreaId.HasValue || batch.OriginWarehouse?.AreaId != dispatcher.AreaId.Value)
                {
                    return Forbid();
                }
            }

            if (batch.Status != ShipmentBatchStatus.Created)
            {
                TempData["Error"] = "Chỉ có thể xóa lô hàng khi ở trạng thái 'Mới tạo'.";
                return RedirectToAction(nameof(Index));
            }

            return View(batch);
        }

        // POST: ShipmentBatch/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var (isAdmin, dispatcher) = await GetActorContextAsync();

            var batch = await _context.ShipmentBatches
                .Include(b => b.OriginWarehouse)
                .Include(b => b.Orders)
                .FirstOrDefaultAsync(b => b.Id == id);

            if (batch == null) return NotFound();

            if (!isAdmin)
            {
                if (dispatcher == null || !dispatcher.AreaId.HasValue || batch.OriginWarehouse?.AreaId != dispatcher.AreaId.Value)
                {
                    return Forbid();
                }
            }

            if (batch.Status != ShipmentBatchStatus.Created)
            {
                TempData["Error"] = "Không thể xóa lô hàng đã vận chuyển.";
                return RedirectToAction(nameof(Index));
            }

            foreach (var order in batch.Orders)
            {
                order.ShipmentBatchId = null;
            }

            _context.ShipmentBatches.Remove(batch);
            await _context.SaveChangesAsync();
            TempData["Message"] = "Đã xóa lô hàng và giải phóng các đơn hàng bên trong.";

            return RedirectToAction(nameof(Index));
        }

        // ==========================================
        // 1. TRANG THÊM ĐƠN VÀO LÔ CÓ SẴN (AddOrders)
        // ==========================================
        [HttpGet]
        public async Task<IActionResult> AddOrders(int batchId)
        {
            var (isAdmin, dispatcher) = await GetActorContextAsync();

            var batch = await _context.ShipmentBatches
                .Include(b => b.DestinationWarehouse).ThenInclude(w => w!.Area)
                .Include(b => b.OriginWarehouse).ThenInclude(w => w!.Area)
                .Include(b => b.Orders)
                .FirstOrDefaultAsync(b => b.Id == batchId);

            if (batch == null || batch.Status != ShipmentBatchStatus.Created)
            {
                TempData["Error"] = "Lô hàng không hợp lệ để thêm đơn.";
                return RedirectToAction(nameof(Index));
            }

            if (!isAdmin)
            {
                if (dispatcher == null || !dispatcher.AreaId.HasValue || batch.OriginWarehouse?.AreaId != dispatcher.AreaId.Value)
                {
                    return Forbid();
                }
            }

            // Tính toán giới hạn
            int currentOrderCount = batch.Orders.Count;
            ViewBag.MaxToAdd = MAX_ORDERS_PER_BATCH - currentOrderCount;
            if (ViewBag.MaxToAdd <= 0)
            {
                TempData["Error"] = $"Lô hàng đã đủ số lượng đơn tối đa ({MAX_ORDERS_PER_BATCH}).";
                return RedirectToAction(nameof(Details), new { id = batchId });
            }

            var batchDestAreaId = batch.DestinationWarehouse!.AreaId;
            var batchOriginAreaId = batch.OriginWarehouse!.AreaId;

            // LẤY VÀ LỌC CÁC ĐƠN HÀNG PHÙ HỢP ĐỂ THÊM VÀO LÔ (Chỉ đơn liên tỉnh)
            var pendingOrders = await _context.Orders
                .Include(o => o.DeliveryArea).Include(o => o.PickupArea).Include(o => o.PickupWarehouse)
                .Where(o => o.ShipmentBatchId == null
                         && o.DeliveryAreaId != o.PickupAreaId)
                .Where(o =>
                    (o.Status == OrderStatus.PickupSuccess
                        && o.PickupAreaId == batchOriginAreaId
                        && o.DeliveryAreaId == batchDestAreaId)
                    ||
                    (o.Status == OrderStatus.ReadyToReturn
                        && o.DeliveryAreaId == batchOriginAreaId
                        && o.PickupAreaId == batchDestAreaId)
                )
                .ToListAsync();

            ViewBag.BatchId = batchId;
            ViewBag.BatchCode = batch.BatchCode;
            ViewBag.BatchDestination = $"{batch.DestinationWarehouse.Name} ({batch.DestinationWarehouse.Area?.AreaName})";
            ViewBag.IsAdding = true;

            return View("Create", pendingOrders);
        }

        // ==========================================
        // 6. THÊM ĐƠN HÀNG VÀO LÔ CÓ SẴN (AddOrdersToBatch) - POST
        // ==========================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddOrdersToBatch(int batchId, List<int> orderIds)
        {
            var (isAdmin, dispatcher) = await GetActorContextAsync();

            var distinctOrderIds = orderIds?.Distinct().ToList() ?? new List<int>();
            if (!distinctOrderIds.Any())
                return Json(new { success = false, message = "Chưa chọn đơn hàng nào." });

            var userName = User.Identity?.Name ?? "System";

            await using var transaction = await _context.Database.BeginTransactionAsync();

            var batch = await _context.ShipmentBatches
                .Include(b => b.OriginWarehouse)
                .Include(b => b.DestinationWarehouse)
                .Include(b => b.Orders)
                .FirstOrDefaultAsync(b => b.Id == batchId);

            if (batch == null || batch.Status != ShipmentBatchStatus.Created)
                return Json(new { success = false, message = "Lô hàng không hợp lệ để thêm đơn." });

            if (!isAdmin)
            {
                if (dispatcher == null || !dispatcher.AreaId.HasValue || batch.OriginWarehouse?.AreaId != dispatcher.AreaId.Value)
                {
                    return Forbid();
                }
            }

            // 1. KIỂM TRA GIỚI HẠN
            if (batch.Orders.Count + distinctOrderIds.Count > MAX_ORDERS_PER_BATCH)
            {
                return Json(new { success = false, message = $"Chỉ có thể thêm tối đa {MAX_ORDERS_PER_BATCH - batch.Orders.Count} đơn nữa vào lô này." });
            }

            // 2. LẤY VÀ XÁC THỰC ĐƠN
            var ordersToAdd = await _context.Orders
                .Where(o => distinctOrderIds.Contains(o.Id))
                .ToListAsync();

            if (ordersToAdd.Count != distinctOrderIds.Count)
                return Json(new { success = false, message = "Có đơn hàng không tồn tại trong hệ thống." });

            int batchOriginAreaId = batch.OriginWarehouse!.AreaId;
            int batchDestAreaId = batch.DestinationWarehouse!.AreaId;

            foreach (var order in ordersToAdd)
            {
                if (order.ShipmentBatchId != null)
                    return Json(new { success = false, message = $"Đơn {order.TrackingCode} đã thuộc một lô hàng khác." });

                if (order.PickupAreaId == order.DeliveryAreaId)
                    return Json(new { success = false, message = $"Đơn {order.TrackingCode} là đơn nội vùng, không thể thêm vào lô." });

                bool validForward = order.Status == OrderStatus.PickupSuccess
                    && order.PickupAreaId == batchOriginAreaId
                    && order.DeliveryAreaId == batchDestAreaId;

                bool validReturn = order.Status == OrderStatus.ReadyToReturn
                    && order.DeliveryAreaId == batchOriginAreaId
                    && order.PickupAreaId == batchDestAreaId;

                if (!validForward && !validReturn)
                    return Json(new { success = false, message = $"Đơn {order.TrackingCode} không phù hợp tuyến đường hoặc trạng thái của lô." });
            }

            int addedCount = 0;
            foreach (var order in ordersToAdd)
            {
                order.ShipmentBatchId = batch.Id;

                if (order.Status == OrderStatus.ReadyToReturn)
                    order.DeliveryWarehouseId = batch.OriginWarehouseId;
                else if (order.Status == OrderStatus.PickupSuccess)
                    order.PickupWarehouseId = batch.OriginWarehouseId;

                _context.OrderLogs.Add(new OrderLog
                {
                    OrderId = order.Id,
                    Status = order.Status,
                    Time = DateTime.Now,
                    Note = $"Thêm vào Lô {batch.BatchCode}",
                    UpdatedBy = userName
                });
                addedCount++;
            }

            _context.ShipmentBatchLogs.Add(new ShipmentBatchLog
            {
                ShipmentBatchId = batchId,
                Status = batch.Status,
                Time = DateTime.Now,
                Note = $"Thêm {addedCount} đơn hàng mới vào lô.",
                UpdatedBy = userName
            });

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return Json(new { success = true, message = $"Đã thêm {addedCount} đơn hàng vào lô {batch.BatchCode}." });
        }
    }
}