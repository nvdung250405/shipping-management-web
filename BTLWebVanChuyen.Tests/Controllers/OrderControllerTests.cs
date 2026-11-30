using System.Text.Json;
using BTLWebVanChuyen.Controllers;
using BTLWebVanChuyen.Models;
using BTLWebVanChuyen.Models.ViewModels;
using BTLWebVanChuyen.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BTLWebVanChuyen.Tests.Controllers;

public class OrderControllerTests
{
    private static (bool Success, string? Message) ReadJsonStatus(IActionResult result)
    {
        var json = Assert.IsType<JsonResult>(result);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(json.Value));
        var root = doc.RootElement;
        bool success = root.GetProperty("success").GetBoolean();
        string? message = root.TryGetProperty("message", out var msgProp) ? msgProp.GetString() : null;
        return (success, message);
    }

    [Fact]
    public async Task Create_IgnoresTamperedTotalPrice_AndComputesAuthoritativePriceViaPricingService()
    {
        await using var scope = await TestDatabaseScope.CreateAsync();
        var (areaHn, _, _) = await scope.CreateAreaWithWarehouseAndPriceAsync("Hà Nội", "HN", 15000m, 5000m, 2000m);
        var (areaHcm, _, _) = await scope.CreateAreaWithWarehouseAndPriceAsync("Hồ Chí Minh", "HCM", 20000m, 6000m, 3000m);
        var customer = await scope.CreateCustomerAsync("c1@test.local", "Khách Hàng 1");
        var user = await scope.UserManager.FindByIdAsync(customer.UserId);

        var controller = new OrderController(scope.DbContext, scope.UserManager, scope.PricingService);
        TestDatabaseScope.AttachUser(controller, user!, "Customer");

        // Expected authoritative price:
        // raw = 20000 + 10*6000 + 3*3000 = 89000; inter-area 0.50 -> 44500 -> ceil 45000
        var vm = new OrderViewModel
        {
            Payer = PayerType.Sender,
            PaymentMethod = "Online",
            Order = new Order
            {
                PickupAreaId = areaHn.AreaId,
                DeliveryAreaId = areaHcm.AreaId,
                PickupAddress = "123 Cầu Giấy",
                DeliveryAddress = "456 Nguyễn Huệ",
                DistanceKm = 10m,
                WeightKg = 3m,
                ReceiverName = "Người Nhận",
                ReceiverPhone = "0901234567",
                TotalPrice = 1m // Tampered client value
            }
        };

        var result = await controller.Create(vm);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(OrderController.Details), redirect.ActionName);

        var savedOrder = await scope.DbContext.Orders.Include(o => o.OrderLogs).SingleAsync();
        Assert.Equal(45000m, savedOrder.TotalPrice);
        Assert.NotEqual(1m, savedOrder.TotalPrice);
        Assert.Equal(customer.Id, savedOrder.CustomerId);
        Assert.Equal(PaymentStatus.ProcessingOnline, savedOrder.PaymentStatus);
        Assert.StartsWith("MVD", savedOrder.TrackingCode);
        Assert.NotNull(savedOrder.OrderLogs);
        Assert.Single(savedOrder.OrderLogs);
    }

    [Fact]
    public async Task EditPost_EnforcesCustomerOwnership_AndPendingStatus()
    {
        await using var scope = await TestDatabaseScope.CreateAsync();
        var (area, _, _) = await scope.CreateAreaWithWarehouseAndPriceAsync("Hà Nội", "HN", 15000m, 5000m, 2000m);
        var owner = await scope.CreateCustomerAsync("owner@test.local", "Owner");
        var otherCustomer = await scope.CreateCustomerAsync("other@test.local", "Other");
        var ownerUser = await scope.UserManager.FindByIdAsync(owner.UserId);
        var otherUser = await scope.UserManager.FindByIdAsync(otherCustomer.UserId);

        var order = new Order
        {
            CustomerId = owner.Id,
            PickupAreaId = area.AreaId,
            DeliveryAreaId = area.AreaId,
            TrackingCode = "MVD202611300100",
            PickupAddress = "Addr 1",
            DeliveryAddress = "Addr 2",
            DistanceKm = 2m,
            WeightKg = 1m,
            ReceiverName = "Receiver",
            ReceiverPhone = "0900000001",
            TotalPrice = 6000m,
            Payer = PayerType.Sender,
            PaymentMethod = "COD",
            PaymentStatus = PaymentStatus.Unpaid,
            Status = OrderStatus.Pending
        };
        scope.DbContext.Orders.Add(order);
        await scope.DbContext.SaveChangesAsync();

        // 1. Non-owner Customer cannot edit
        var otherController = new OrderController(scope.DbContext, scope.UserManager, scope.PricingService);
        TestDatabaseScope.AttachUser(otherController, otherUser!, "Customer");

        var forbidResult = await otherController.Edit(order.Id, new OrderViewModel
        {
            Order = new Order
            {
                Id = order.Id,
                PickupAreaId = area.AreaId,
                DeliveryAreaId = area.AreaId,
                PickupAddress = "Hijacked",
                DeliveryAddress = "Hijacked",
                DistanceKm = 5m,
                WeightKg = 2m,
                ReceiverName = "X",
                ReceiverPhone = "0900000002",
                Payer = PayerType.Sender,
                PaymentMethod = "COD"
            }
        });
        Assert.IsType<ForbidResult>(forbidResult);

        // 2. Owner cannot edit when Status != Pending
        order.Status = OrderStatus.AssignedPickupShipper;
        await scope.DbContext.SaveChangesAsync();

        var ownerController = new OrderController(scope.DbContext, scope.UserManager, scope.PricingService);
        TestDatabaseScope.AttachUser(ownerController, ownerUser!, "Customer");

        var nonPendingResult = await ownerController.Edit(order.Id, new OrderViewModel
        {
            Order = new Order
            {
                Id = order.Id,
                PickupAreaId = area.AreaId,
                DeliveryAreaId = area.AreaId,
                PickupAddress = "Changed",
                DeliveryAddress = "Changed",
                DistanceKm = 10m,
                WeightKg = 5m,
                ReceiverName = "Receiver",
                ReceiverPhone = "0900000001",
                Payer = PayerType.Sender,
                PaymentMethod = "COD"
            }
        });
        var redirectNonPending = Assert.IsType<RedirectToActionResult>(nonPendingResult);
        Assert.Equal(nameof(OrderController.Details), redirectNonPending.ActionName);
        Assert.NotNull(ownerController.TempData["Error"]);

        var unchanged = await scope.DbContext.Orders.AsNoTracking().SingleAsync(o => o.Id == order.Id);
        Assert.Equal("Addr 1", unchanged.PickupAddress);
        Assert.Equal(6000m, unchanged.TotalPrice);
    }

    [Fact]
    public async Task EditPost_PendingOrderByOwner_RecalculatesTotalPriceViaPricingService()
    {
        await using var scope = await TestDatabaseScope.CreateAsync();
        var (area, _, _) = await scope.CreateAreaWithWarehouseAndPriceAsync("Hà Nội", "HN", 15000m, 5000m, 2000m);
        var owner = await scope.CreateCustomerAsync("owner2@test.local", "Owner 2");
        var ownerUser = await scope.UserManager.FindByIdAsync(owner.UserId);

        var order = new Order
        {
            CustomerId = owner.Id,
            PickupAreaId = area.AreaId,
            DeliveryAreaId = area.AreaId,
            TrackingCode = "MVD202611300101",
            PickupAddress = "Old Pickup",
            DeliveryAddress = "Old Delivery",
            DistanceKm = 2m,
            WeightKg = 1m,
            ReceiverName = "Receiver",
            ReceiverPhone = "0900000001",
            TotalPrice = 6000m,
            Payer = PayerType.Sender,
            PaymentMethod = "COD",
            PaymentStatus = PaymentStatus.Unpaid,
            Status = OrderStatus.Pending
        };
        scope.DbContext.Orders.Add(order);
        await scope.DbContext.SaveChangesAsync();

        var controller = new OrderController(scope.DbContext, scope.UserManager, scope.PricingService);
        TestDatabaseScope.AttachUser(controller, ownerUser!, "Customer");

        // raw = 15000 + 8*5000 + 3*2000 = 61000; same-area 0.20 = 12200 -> ceil 13000
        var vm = new OrderViewModel
        {
            Order = new Order
            {
                Id = order.Id,
                PickupAreaId = area.AreaId,
                DeliveryAreaId = area.AreaId,
                PickupAddress = "New Pickup",
                DeliveryAddress = "New Delivery",
                DistanceKm = 8m,
                WeightKg = 3m,
                ReceiverName = "New Receiver",
                ReceiverPhone = "0911111111",
                TotalPrice = 100m, // Tampered value must be ignored
                Payer = PayerType.Sender,
                PaymentMethod = "Online"
            }
        };

        var result = await controller.Edit(order.Id, vm);
        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(OrderController.Details), redirect.ActionName);

        var updated = await scope.DbContext.Orders.AsNoTracking().SingleAsync(o => o.Id == order.Id);
        Assert.Equal(13000m, updated.TotalPrice);
        Assert.Equal("New Pickup", updated.PickupAddress);
        Assert.Equal(PaymentStatus.ProcessingOnline, updated.PaymentStatus);
    }

    [Fact]
    public async Task PayWithWallet_SufficientBalance_DeductsAtomicallyAndCreatesOrderPaymentTransaction()
    {
        await using var scope = await TestDatabaseScope.CreateAsync();
        var (area, _, _) = await scope.CreateAreaWithWarehouseAndPriceAsync("Hà Nội", "HN");
        var customer = await scope.CreateCustomerAsync("pay@test.local", "Pay Customer");
        var user = await scope.UserManager.FindByIdAsync(customer.UserId);

        var wallet = new Wallet { UserId = customer.UserId, Balance = 100000m };
        scope.DbContext.Wallets.Add(wallet);

        var order = new Order
        {
            CustomerId = customer.Id,
            PickupAreaId = area.AreaId,
            DeliveryAreaId = area.AreaId,
            TrackingCode = "MVD202611300200",
            PickupAddress = "A",
            DeliveryAddress = "B",
            DistanceKm = 5m,
            WeightKg = 2m,
            ReceiverName = "R",
            ReceiverPhone = "0900000009",
            TotalPrice = 35000m,
            Payer = PayerType.Sender,
            PaymentMethod = "Online",
            PaymentStatus = PaymentStatus.ProcessingOnline,
            Status = OrderStatus.Pending
        };
        scope.DbContext.Orders.Add(order);
        await scope.DbContext.SaveChangesAsync();

        var controller = new OrderController(scope.DbContext, scope.UserManager, scope.PricingService);
        TestDatabaseScope.AttachUser(controller, user!, "Customer");

        var result = await controller.PayWithWallet(order.Id);
        Assert.IsType<RedirectToActionResult>(result);

        var savedWallet = await scope.DbContext.Wallets.AsNoTracking().SingleAsync(w => w.Id == wallet.Id);
        var savedOrder = await scope.DbContext.Orders.AsNoTracking().SingleAsync(o => o.Id == order.Id);
        var tx = await scope.DbContext.WalletTransactions.AsNoTracking().SingleAsync(t => t.RelatedOrderId == order.Id);

        Assert.Equal(65000m, savedWallet.Balance);
        Assert.Equal(PaymentStatus.Paid, savedOrder.PaymentStatus);
        Assert.StartsWith("WALLET-", savedOrder.PaymentTransactionId);
        Assert.Equal("ORDER_PAYMENT", tx.Type);
        Assert.Equal(-35000m, tx.Amount);
        Assert.Equal(wallet.Id, tx.WalletId);
    }

    [Fact]
    public async Task PayWithWallet_InsufficientBalance_RejectsPaymentWithoutMutatingBalanceOrOrder()
    {
        await using var scope = await TestDatabaseScope.CreateAsync();
        var (area, _, _) = await scope.CreateAreaWithWarehouseAndPriceAsync("Hà Nội", "HN");
        var customer = await scope.CreateCustomerAsync("poor@test.local", "Poor Customer");
        var user = await scope.UserManager.FindByIdAsync(customer.UserId);

        var wallet = new Wallet { UserId = customer.UserId, Balance = 10000m };
        scope.DbContext.Wallets.Add(wallet);

        var order = new Order
        {
            CustomerId = customer.Id,
            PickupAreaId = area.AreaId,
            DeliveryAreaId = area.AreaId,
            TrackingCode = "MVD202611300201",
            PickupAddress = "A",
            DeliveryAddress = "B",
            DistanceKm = 5m,
            WeightKg = 2m,
            ReceiverName = "R",
            ReceiverPhone = "0900000009",
            TotalPrice = 35000m,
            Payer = PayerType.Sender,
            PaymentMethod = "Online",
            PaymentStatus = PaymentStatus.ProcessingOnline,
            Status = OrderStatus.Pending
        };
        scope.DbContext.Orders.Add(order);
        await scope.DbContext.SaveChangesAsync();

        var controller = new OrderController(scope.DbContext, scope.UserManager, scope.PricingService);
        TestDatabaseScope.AttachUser(controller, user!, "Customer");

        var result = await controller.PayWithWallet(order.Id);
        Assert.IsType<RedirectToActionResult>(result);
        Assert.NotNull(controller.TempData["Error"]);

        var savedWallet = await scope.DbContext.Wallets.AsNoTracking().SingleAsync(w => w.Id == wallet.Id);
        var savedOrder = await scope.DbContext.Orders.AsNoTracking().SingleAsync(o => o.Id == order.Id);
        Assert.Equal(10000m, savedWallet.Balance);
        Assert.Equal(PaymentStatus.ProcessingOnline, savedOrder.PaymentStatus);
        Assert.Empty(await scope.DbContext.WalletTransactions.ToListAsync());
    }

    [Fact]
    public async Task Cancel_PaidSenderOrder_RefundsWalletOnceAndSetsRefundedStatus()
    {
        await using var scope = await TestDatabaseScope.CreateAsync();
        var (area, _, _) = await scope.CreateAreaWithWarehouseAndPriceAsync("Hà Nội", "HN");
        var customer = await scope.CreateCustomerAsync("cancel@test.local", "Cancel Customer");
        var user = await scope.UserManager.FindByIdAsync(customer.UserId);

        scope.DbContext.Wallets.Add(new Wallet { UserId = customer.UserId, Balance = 20000m });
        var order = new Order
        {
            CustomerId = customer.Id,
            PickupAreaId = area.AreaId,
            DeliveryAreaId = area.AreaId,
            TrackingCode = "MVD202611300300",
            PickupAddress = "A",
            DeliveryAddress = "B",
            DistanceKm = 5m,
            WeightKg = 2m,
            ReceiverName = "R",
            ReceiverPhone = "0900000009",
            TotalPrice = 30000m,
            Payer = PayerType.Sender,
            PaymentMethod = "Online",
            PaymentStatus = PaymentStatus.Paid,
            Status = OrderStatus.Pending
        };
        scope.DbContext.Orders.Add(order);
        await scope.DbContext.SaveChangesAsync();

        var controller = new OrderController(scope.DbContext, scope.UserManager, scope.PricingService);
        TestDatabaseScope.AttachUser(controller, user!, "Customer");

        var firstCancel = ReadJsonStatus(await controller.Cancel(order.Id));
        Assert.True(firstCancel.Success);

        // Second cancel must fail and never double-refund
        var secondCancel = ReadJsonStatus(await controller.Cancel(order.Id));
        Assert.False(secondCancel.Success);

        var wallet = await scope.DbContext.Wallets.AsNoTracking().SingleAsync(w => w.UserId == customer.UserId);
        var savedOrder = await scope.DbContext.Orders.AsNoTracking().SingleAsync(o => o.Id == order.Id);
        var refunds = await scope.DbContext.WalletTransactions
            .AsNoTracking()
            .Where(t => t.RelatedOrderId == order.Id && t.Type == "REFUND")
            .ToListAsync();

        Assert.Equal(50000m, wallet.Balance);
        Assert.Equal(OrderStatus.Cancelled, savedOrder.Status);
        Assert.Equal(PaymentStatus.Refunded, savedOrder.PaymentStatus);
        Assert.Single(refunds);
        Assert.Equal(30000m, refunds[0].Amount);
    }

    [Fact]
    public async Task UpdateStatus_CancelledByDispatcher_RefundsPaidSenderOrderOnce()
    {
        await using var scope = await TestDatabaseScope.CreateAsync();
        var (area, wh, _) = await scope.CreateAreaWithWarehouseAndPriceAsync("Hà Nội", "HN");
        var customer = await scope.CreateCustomerAsync("c_disp_cancel@test.local", "Customer");
        var dispatcher = await scope.CreateEmployeeAsync("disp@test.local", "Dispatcher HN", EmployeeRole.Dispatcher, area.AreaId);
        var dispUser = await scope.UserManager.FindByIdAsync(dispatcher.UserId);

        scope.DbContext.Wallets.Add(new Wallet { UserId = customer.UserId, Balance = 10000m });
        var order = new Order
        {
            CustomerId = customer.Id,
            PickupAreaId = area.AreaId,
            DeliveryAreaId = area.AreaId,
            PickupWarehouseId = wh.Id,
            TrackingCode = "MVD202611300301",
            PickupAddress = "A",
            DeliveryAddress = "B",
            DistanceKm = 5m,
            WeightKg = 2m,
            ReceiverName = "R",
            ReceiverPhone = "0900000009",
            TotalPrice = 40000m,
            Payer = PayerType.Sender,
            PaymentMethod = "Online",
            PaymentStatus = PaymentStatus.Paid,
            Status = OrderStatus.PickupSuccess
        };
        scope.DbContext.Orders.Add(order);
        await scope.DbContext.SaveChangesAsync();

        var controller = new OrderController(scope.DbContext, scope.UserManager, scope.PricingService);
        TestDatabaseScope.AttachUser(controller, dispUser!, "Dispatcher");

        var firstResult = ReadJsonStatus(await controller.UpdateStatus(order.Id, OrderStatus.Cancelled));
        Assert.True(firstResult.Success);

        var secondResult = ReadJsonStatus(await controller.UpdateStatus(order.Id, OrderStatus.Cancelled));
        Assert.False(secondResult.Success);

        var wallet = await scope.DbContext.Wallets.AsNoTracking().SingleAsync(w => w.UserId == customer.UserId);
        var savedOrder = await scope.DbContext.Orders.AsNoTracking().SingleAsync(o => o.Id == order.Id);
        var refunds = await scope.DbContext.WalletTransactions
            .AsNoTracking()
            .Where(t => t.RelatedOrderId == order.Id && t.Type == "REFUND")
            .ToListAsync();

        Assert.Equal(50000m, wallet.Balance);
        Assert.Equal(OrderStatus.Cancelled, savedOrder.Status);
        Assert.Equal(PaymentStatus.Refunded, savedOrder.PaymentStatus);
        Assert.Single(refunds);
    }

    [Fact]
    public async Task SameArea_DeliveryFailed_TransitionsToReturnShipperWithoutDeadlock()
    {
        await using var scope = await TestDatabaseScope.CreateAsync();
        var (area, wh, _) = await scope.CreateAreaWithWarehouseAndPriceAsync("Hà Nội", "HN");
        var customer = await scope.CreateCustomerAsync("samearea@test.local", "SameArea Customer");
        var dispatcher = await scope.CreateEmployeeAsync("disp_sa@test.local", "Dispatcher HN", EmployeeRole.Dispatcher, area.AreaId);
        var shipper = await scope.CreateEmployeeAsync("ship_sa@test.local", "Shipper HN", EmployeeRole.Shipper, area.AreaId);
        var dispUser = await scope.UserManager.FindByIdAsync(dispatcher.UserId);

        var order = new Order
        {
            CustomerId = customer.Id,
            PickupAreaId = area.AreaId,
            DeliveryAreaId = area.AreaId,
            PickupWarehouseId = wh.Id,
            DeliveryWarehouseId = wh.Id,
            TrackingCode = "MVD202611300400",
            PickupAddress = "A",
            DeliveryAddress = "B",
            DistanceKm = 3m,
            WeightKg = 1m,
            ReceiverName = "R",
            ReceiverPhone = "0900000009",
            TotalPrice = 7000m,
            Payer = PayerType.Receiver,
            PaymentMethod = "COD",
            PaymentStatus = PaymentStatus.Unpaid,
            Status = OrderStatus.DeliveryFailed
        };
        scope.DbContext.Orders.Add(order);
        await scope.DbContext.SaveChangesAsync();

        var controller = new OrderController(scope.DbContext, scope.UserManager, scope.PricingService);
        TestDatabaseScope.AttachUser(controller, dispUser!, "Dispatcher");

        // Dispatcher triggers return flow from DeliveryFailed -> same-area moves directly to ArrivedPickupTerminal
        var updateResult = ReadJsonStatus(await controller.UpdateStatus(order.Id, OrderStatus.ReadyToReturn));
        Assert.True(updateResult.Success);

        var afterUpdate = await scope.DbContext.Orders.AsNoTracking().SingleAsync(o => o.Id == order.Id);
        Assert.Equal(OrderStatus.ArrivedPickupTerminal, afterUpdate.Status);
        Assert.Null(afterUpdate.ShipperId);

        // Dispatcher immediately assigns return shipper without needing an inter-area ShipmentBatch
        var assignResult = ReadJsonStatus(await controller.Assign(order.Id, shipper.Id, wh.Id));
        Assert.True(assignResult.Success);

        var afterAssign = await scope.DbContext.Orders.AsNoTracking().SingleAsync(o => o.Id == order.Id);
        Assert.Equal(OrderStatus.AssignedReturnShipper, afterAssign.Status);
        Assert.Equal(shipper.Id, afterAssign.ShipperId);
    }
}
