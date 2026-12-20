using BTLWebVanChuyen.Controllers;
using BTLWebVanChuyen.Models;
using BTLWebVanChuyen.Models.ViewModels;
using BTLWebVanChuyen.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BTLWebVanChuyen.Tests.Controllers;

public class AdminAndOperationsControllersTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-50000)]
    [InlineData(100000001)]
    public async Task WalletController_DepositAndWithdraw_RejectInvalidAmounts(decimal invalidAmount)
    {
        await using var scope = await TestDatabaseScope.CreateAsync();
        var customer = await scope.CreateCustomerAsync("w_invalid@test.local");
        var user = await scope.UserManager.FindByIdAsync(customer.UserId);
        scope.DbContext.Wallets.Add(new Wallet { UserId = customer.UserId, Balance = 50000m });
        await scope.DbContext.SaveChangesAsync();

        var controller = new WalletController(scope.DbContext, scope.UserManager);
        TestDatabaseScope.AttachUser(controller, user!, "Customer");

        var depResult = await controller.Deposit(invalidAmount, "Invalid deposit");
        Assert.IsType<RedirectToActionResult>(depResult);
        Assert.NotNull(controller.TempData["Error"]);

        controller.TempData.Clear();
        var wdResult = await controller.Withdraw(invalidAmount, "Invalid withdraw");
        Assert.IsType<RedirectToActionResult>(wdResult);
        Assert.NotNull(controller.TempData["Error"]);

        var wallet = await scope.DbContext.Wallets.AsNoTracking().SingleAsync(w => w.UserId == customer.UserId);
        Assert.Equal(50000m, wallet.Balance);
        Assert.Empty(await scope.DbContext.WalletTransactions.ToListAsync());
    }

    [Fact]
    public async Task WalletController_DepositAndWithdraw_CreatesAtomicTransactionsAndRejectsInsufficientBalance()
    {
        await using var scope = await TestDatabaseScope.CreateAsync();
        var customer = await scope.CreateCustomerAsync("w_valid@test.local");
        var user = await scope.UserManager.FindByIdAsync(customer.UserId);

        var controller = new WalletController(scope.DbContext, scope.UserManager);
        TestDatabaseScope.AttachUser(controller, user!, "Customer");

        // 1. Deposit creates wallet + DEPOSIT transaction
        await controller.Deposit(150000m, "Nạp tiền test");
        Assert.Null(controller.TempData["Error"]);

        // 2. Withdraw exceeding balance is rejected
        await controller.Withdraw(200000m, "Rút quá số dư");
        Assert.NotNull(controller.TempData["Error"]);

        // 3. Withdraw within balance succeeds
        controller.TempData.Clear();
        await controller.Withdraw(50000m, "Rút hợp lệ");
        Assert.Null(controller.TempData["Error"]);

        var wallet = await scope.DbContext.Wallets.AsNoTracking().SingleAsync(w => w.UserId == customer.UserId);
        var transactions = await scope.DbContext.WalletTransactions
            .AsNoTracking()
            .Where(t => t.WalletId == wallet.Id)
            .OrderBy(t => t.Id)
            .ToListAsync();

        Assert.Equal(100000m, wallet.Balance);
        Assert.Equal(2, transactions.Count);
        Assert.Equal("DEPOSIT", transactions[0].Type);
        Assert.Equal(150000m, transactions[0].Amount);
        Assert.Equal("WITHDRAW", transactions[1].Type);
        Assert.Equal(-50000m, transactions[1].Amount);
    }

    [Fact]
    public async Task EmployeeController_Create_RejectsAdminRoleElevation()
    {
        await using var scope = await TestDatabaseScope.CreateAsync();
        var (area, _, _) = await scope.CreateAreaWithWarehouseAndPriceAsync("Hà Nội", "HN");
        var admin = await scope.CreateUserAsync("admin_emp@test.local", "Admin", "Admin");

        var controller = new EmployeeController(scope.DbContext, scope.UserManager);
        TestDatabaseScope.AttachUser(controller, admin, "Admin");

        var input = new EmployeeCreateInputModel
        {
            FullName = "Malicious Elevated User",
            Email = "elevated@test.local",
            PhoneNumber = "0900000099",
            Password = "Password@123",
            Role = "Admin",
            AreaId = area.AreaId
        };

        var result = await controller.Create(input);

        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
        Assert.Null(await scope.UserManager.FindByEmailAsync("elevated@test.local"));
        Assert.Empty(await scope.DbContext.Employees.ToListAsync());
    }

    [Fact]
    public async Task EmployeeController_Edit_SyncsIdentityRole_AndRejectsAdminRole()
    {
        await using var scope = await TestDatabaseScope.CreateAsync();
        var (areaHn, _, _) = await scope.CreateAreaWithWarehouseAndPriceAsync("Hà Nội", "HN");
        var (areaHcm, _, _) = await scope.CreateAreaWithWarehouseAndPriceAsync("Hồ Chí Minh", "HCM");
        var admin = await scope.CreateUserAsync("admin_edit@test.local", "Admin", "Admin");
        var employee = await scope.CreateEmployeeAsync("emp1@test.local", "NV Cũ", EmployeeRole.Dispatcher, areaHn.AreaId);

        var controller = new EmployeeController(scope.DbContext, scope.UserManager);
        TestDatabaseScope.AttachUser(controller, admin, "Admin");

        // 1. Reject Admin role on Edit
        var invalidResult = await controller.Edit(
            employee.Id,
            new Employee
            {
                Id = employee.Id,
                AreaId = areaHcm.AreaId,
                User = new ApplicationUser { FullName = "NV Mới" }
            },
            "Admin");
        Assert.IsType<ViewResult>(invalidResult);
        Assert.False(controller.ModelState.IsValid);

        controller.ModelState.Clear();

        // 2. Valid role change Dispatcher -> Shipper syncs Identity role and Employee.Role
        var validResult = await controller.Edit(
            employee.Id,
            new Employee
            {
                Id = employee.Id,
                AreaId = areaHcm.AreaId,
                User = new ApplicationUser { FullName = "NV Shipper Mới" }
            },
            "Shipper");

        var redirect = Assert.IsType<RedirectToActionResult>(validResult);
        Assert.Equal(nameof(EmployeeController.Index), redirect.ActionName);

        var updatedEmp = await scope.DbContext.Employees.AsNoTracking().SingleAsync(e => e.Id == employee.Id);
        var empUser = await scope.UserManager.FindByIdAsync(employee.UserId);
        var roles = await scope.UserManager.GetRolesAsync(empUser!);

        Assert.Equal(EmployeeRole.Shipper, updatedEmp.Role);
        Assert.Equal(areaHcm.AreaId, updatedEmp.AreaId);
        Assert.Equal("NV Shipper Mới", empUser!.FullName);
        Assert.Equal(new[] { "Shipper" }, roles);
    }

    [Fact]
    public async Task ShipmentBatchController_StartTransport_EnforcesDispatcherAreaId()
    {
        await using var scope = await TestDatabaseScope.CreateAsync();
        var (areaHn, whHn, _) = await scope.CreateAreaWithWarehouseAndPriceAsync("Hà Nội", "HN");
        var (areaHcm, whHcm, _) = await scope.CreateAreaWithWarehouseAndPriceAsync("Hồ Chí Minh", "HCM");
        var customer = await scope.CreateCustomerAsync("sb_cust@test.local");
        var dispatcherHn = await scope.CreateEmployeeAsync("disp_hn@test.local", "Disp HN", EmployeeRole.Dispatcher, areaHn.AreaId);
        var dispatcherHcm = await scope.CreateEmployeeAsync("disp_hcm@test.local", "Disp HCM", EmployeeRole.Dispatcher, areaHcm.AreaId);

        var batch = new ShipmentBatch
        {
            BatchCode = "LO_TEST_AUTH_01",
            OriginWarehouseId = whHn.Id,
            DestinationWarehouseId = whHcm.Id,
            Status = ShipmentBatchStatus.Created
        };
        scope.DbContext.ShipmentBatches.Add(batch);
        await scope.DbContext.SaveChangesAsync();

        var order = new Order
        {
            CustomerId = customer.Id,
            PickupAreaId = areaHn.AreaId,
            DeliveryAreaId = areaHcm.AreaId,
            PickupWarehouseId = whHn.Id,
            ShipmentBatchId = batch.Id,
            TrackingCode = "MVD202611300500",
            PickupAddress = "HN",
            DeliveryAddress = "HCM",
            DistanceKm = 100m,
            WeightKg = 2m,
            ReceiverName = "R",
            ReceiverPhone = "0900000001",
            TotalPrice = 50000m,
            Status = OrderStatus.PickupSuccess
        };
        scope.DbContext.Orders.Add(order);
        await scope.DbContext.SaveChangesAsync();

        // 1. Dispatcher in HCM (destination area, not origin area) must get Forbid()
        var hcmUser = await scope.UserManager.FindByIdAsync(dispatcherHcm.UserId);
        var hcmController = new ShipmentBatchController(scope.DbContext, scope.UserManager);
        TestDatabaseScope.AttachUser(hcmController, hcmUser!, "Dispatcher");

        var forbidResult = await hcmController.StartTransport(batch.Id);
        Assert.IsType<ForbidResult>(forbidResult);

        var stillCreated = await scope.DbContext.ShipmentBatches.AsNoTracking().SingleAsync(b => b.Id == batch.Id);
        Assert.Equal(ShipmentBatchStatus.Created, stillCreated.Status);

        // 2. Dispatcher in HN (origin area) succeeds
        var hnUser = await scope.UserManager.FindByIdAsync(dispatcherHn.UserId);
        var hnController = new ShipmentBatchController(scope.DbContext, scope.UserManager);
        TestDatabaseScope.AttachUser(hnController, hnUser!, "Dispatcher");

        var okResult = await hnController.StartTransport(batch.Id);
        var redirect = Assert.IsType<RedirectToActionResult>(okResult);
        Assert.Equal(nameof(ShipmentBatchController.Details), redirect.ActionName);

        var startedBatch = await scope.DbContext.ShipmentBatches.AsNoTracking().SingleAsync(b => b.Id == batch.Id);
        var updatedOrder = await scope.DbContext.Orders.AsNoTracking().SingleAsync(o => o.Id == order.Id);
        Assert.Equal(ShipmentBatchStatus.InTransit, startedBatch.Status);
        Assert.Equal(OrderStatus.InterAreaTransporting, updatedOrder.Status);
    }

    [Fact]
    public async Task ReportController_SummaryReport_FiltersByDateRange_AndComputesInTransitAndFailedOrders()
    {
        await using var scope = await TestDatabaseScope.CreateAsync();
        var (area, _, _) = await scope.CreateAreaWithWarehouseAndPriceAsync("Hà Nội", "HN");
        var customer = await scope.CreateCustomerAsync("rep_cust@test.local");
        var admin = await scope.CreateUserAsync("admin_rep@test.local", "Admin Report", "Admin");

        Order MakeOrder(string code, OrderStatus status, PaymentStatus payStatus, decimal price, DateTime createdAt) => new()
        {
            CustomerId = customer.Id,
            PickupAreaId = area.AreaId,
            DeliveryAreaId = area.AreaId,
            TrackingCode = code,
            PickupAddress = "A",
            DeliveryAddress = "B",
            DistanceKm = 5m,
            WeightKg = 2m,
            ReceiverName = "R",
            ReceiverPhone = "0900000001",
            TotalPrice = price,
            Payer = PayerType.Sender,
            PaymentMethod = "COD",
            PaymentStatus = payStatus,
            Status = status,
            CreatedAt = createdAt
        };

        scope.DbContext.Orders.AddRange(
            // Out of range (before)
            MakeOrder("MVD_BEFORE", OrderStatus.Delivered, PaymentStatus.Paid, 999000m, new DateTime(2026, 1, 1, 10, 0, 0)),
            // In range: Pending (1)
            MakeOrder("MVD_PEND", OrderStatus.Pending, PaymentStatus.Unpaid, 10000m, new DateTime(2026, 1, 10, 8, 0, 0)),
            // In range: Delivered + Paid (1) -> counts toward revenue
            MakeOrder("MVD_DELIV", OrderStatus.Delivered, PaymentStatus.Paid, 50000m, new DateTime(2026, 1, 10, 12, 0, 0)),
            // In range: InTransit (2: Picking + InterAreaTransporting)
            MakeOrder("MVD_TRANS1", OrderStatus.Picking, PaymentStatus.Unpaid, 20000m, new DateTime(2026, 1, 12, 9, 0, 0)),
            MakeOrder("MVD_TRANS2", OrderStatus.InterAreaTransporting, PaymentStatus.Paid, 30000m, new DateTime(2026, 1, 15, 23, 30, 0)),
            // In range: Failed (3: Cancelled + DeliveryFailed + Returned)
            MakeOrder("MVD_FAIL1", OrderStatus.Cancelled, PaymentStatus.Unpaid, 15000m, new DateTime(2026, 1, 11, 10, 0, 0)),
            MakeOrder("MVD_FAIL2", OrderStatus.DeliveryFailed, PaymentStatus.Unpaid, 15000m, new DateTime(2026, 1, 13, 10, 0, 0)),
            MakeOrder("MVD_FAIL3", OrderStatus.Returned, PaymentStatus.Refunded, 15000m, new DateTime(2026, 1, 14, 10, 0, 0)),
            // Out of range (after)
            MakeOrder("MVD_AFTER", OrderStatus.Delivered, PaymentStatus.Paid, 888000m, new DateTime(2026, 1, 20, 10, 0, 0))
        );
        await scope.DbContext.SaveChangesAsync();

        var controller = new ReportController(scope.DbContext);
        TestDatabaseScope.AttachUser(controller, admin, "Admin");

        var result = await controller.SummaryReport(new DateTime(2026, 1, 10), new DateTime(2026, 1, 15));
        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<SummaryReportViewModel>(view.Model);

        Assert.Equal(7, model.TotalOrders);
        Assert.Equal(1, model.PendingOrders);
        Assert.Equal(1, model.DeliveredOrders);
        Assert.Equal(3, model.FailedOrders);
        Assert.Equal(2, model.InTransitOrders);
        Assert.Equal(50000m, model.TotalRevenue);
    }

    [Fact]
    public async Task CustomerController_DeleteConfirmed_DeletesCustomerWithZeroBalanceWalletCleanly()
    {
        await using var scope = await TestDatabaseScope.CreateAsync();
        var admin = await scope.CreateUserAsync("admin_delc@test.local", "Admin", "Admin");
        var customer = await scope.CreateCustomerAsync("del_cust@test.local", "Khách Xóa");
        scope.DbContext.Wallets.Add(new Wallet { UserId = customer.UserId, Balance = 0m });
        await scope.DbContext.SaveChangesAsync();

        var controller = new CustomerController(scope.DbContext, scope.UserManager);
        TestDatabaseScope.AttachUser(controller, admin, "Admin");

        var result = await controller.DeleteConfirmed(customer.Id);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(CustomerController.Index), redirect.ActionName);
        Assert.Null(controller.TempData["Error"]);
        Assert.NotNull(controller.TempData["Message"]);

        Assert.False(await scope.DbContext.Customers.AnyAsync(c => c.Id == customer.Id));
        Assert.False(await scope.DbContext.Wallets.AnyAsync(w => w.UserId == customer.UserId));
        Assert.Null(await scope.UserManager.FindByIdAsync(customer.UserId));
    }

    [Fact]
    public async Task EmployeeController_DeleteConfirmed_DeletesEmployeeWithZeroBalanceWalletCleanly()
    {
        await using var scope = await TestDatabaseScope.CreateAsync();
        var (area, _, _) = await scope.CreateAreaWithWarehouseAndPriceAsync("Hà Nội", "HN");
        var admin = await scope.CreateUserAsync("admin_dele@test.local", "Admin", "Admin");
        var employee = await scope.CreateEmployeeAsync("del_emp@test.local", "NV Xóa", EmployeeRole.Shipper, area.AreaId);
        scope.DbContext.Wallets.Add(new Wallet { UserId = employee.UserId, Balance = 0m });
        await scope.DbContext.SaveChangesAsync();

        var controller = new EmployeeController(scope.DbContext, scope.UserManager);
        TestDatabaseScope.AttachUser(controller, admin, "Admin");

        var result = await controller.DeleteConfirmed(employee.Id);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(EmployeeController.Index), redirect.ActionName);
        Assert.Null(controller.TempData["Error"]);
        Assert.NotNull(controller.TempData["Message"]);

        Assert.False(await scope.DbContext.Employees.AnyAsync(e => e.Id == employee.Id));
        Assert.False(await scope.DbContext.Wallets.AnyAsync(w => w.UserId == employee.UserId));
        Assert.Null(await scope.UserManager.FindByIdAsync(employee.UserId));
    }
}
