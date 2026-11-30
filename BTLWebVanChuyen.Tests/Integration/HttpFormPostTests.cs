using System.Net;
using System.Text.RegularExpressions;
using BTLWebVanChuyen.Data;
using BTLWebVanChuyen.Models;
using BTLWebVanChuyen.Tests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BTLWebVanChuyen.Tests.Integration;

public class HttpFormPostTests
{
    private static async Task<string> GetAntiForgeryTokenAsync(HttpClient client, string getUrl)
    {
        var response = await client.GetAsync(getUrl);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var html = await response.Content.ReadAsStringAsync();
        var match = Regex.Match(
            html,
            @"<input[^>]*name=""__RequestVerificationToken""[^>]*value=""([^""]+)""",
            RegexOptions.IgnoreCase);

        if (!match.Success)
        {
            match = Regex.Match(
                html,
                @"<input[^>]*value=""([^""]+)""[^>]*name=""__RequestVerificationToken""",
                RegexOptions.IgnoreCase);
        }

        Assert.True(match.Success, $"Could not find __RequestVerificationToken on {getUrl}.");
        return match.Groups[1].Value;
    }

    [Fact]
    public async Task OrderCreate_HttpPost_WithoutTrackingCode_SucceedsAndComputesServerPriceAndTrackingCode()
    {
        await using var factory = new TestWebApplicationFactory();
        await factory.SeedBasicScenarioAsync();

        int pickupAreaId = 0;
        int deliveryAreaId = 0;
        await factory.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<ApplicationDbContext>();
            pickupAreaId = await db.Areas.Where(a => a.AreaCode == "HN").Select(a => a.AreaId).SingleAsync();
            deliveryAreaId = await db.Areas.Where(a => a.AreaCode == "HCM").Select(a => a.AreaId).SingleAsync();
        });

        using var customerClient = await factory.CreateAuthenticatedClientAsync("customer@test.local", "Customer@1234");
        var token = await GetAntiForgeryTokenAsync(customerClient, "/Order/Create");

        // Form matches Views/Order/Create.cshtml (no Order.TrackingCode field)
        // Expected price: raw = 20000 + 10*6000 + 2*3000 = 86000; inter-area 0.50 = 43000
        var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Order.PickupAreaId"] = pickupAreaId.ToString(),
            ["Order.DeliveryAreaId"] = deliveryAreaId.ToString(),
            ["Order.PickupAddress"] = "123 Cầu Giấy, Hà Nội",
            ["Order.DeliveryAddress"] = "456 Nguyễn Huệ, Hồ Chí Minh",
            ["Order.DistanceKm"] = "10",
            ["Order.WeightKg"] = "2",
            ["Order.ReceiverName"] = "Nguyễn Văn Nhận",
            ["Order.ReceiverPhone"] = "0909123456",
            ["Order.TotalPrice"] = "1", // tampered value must be ignored
            ["Payer"] = "1",
            ["PaymentMethod"] = "COD"
        });

        var postResponse = await customerClient.PostAsync("/Order/Create", form);

        Assert.Equal(HttpStatusCode.Redirect, postResponse.StatusCode);
        Assert.NotNull(postResponse.Headers.Location);
        Assert.Contains("/Order/Details/", postResponse.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);

        await factory.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<ApplicationDbContext>();
            var created = await db.Orders
                .AsNoTracking()
                .OrderByDescending(o => o.Id)
                .FirstAsync();

            Assert.Equal(43000m, created.TotalPrice);
            Assert.StartsWith("MVD", created.TrackingCode);
            Assert.Equal("Nguyễn Văn Nhận", created.ReceiverName);
            Assert.Equal(OrderStatus.Pending, created.Status);
        });
    }

    [Fact]
    public async Task OrderEdit_HttpPost_PendingOrderByCustomerOwner_WithoutTrackingCode_SucceedsAndRecalculatesPrice()
    {
        await using var factory = new TestWebApplicationFactory();
        await factory.SeedBasicScenarioAsync();

        int pendingOrderId = 0;
        int areaHnId = 0;
        string originalTrackingCode = "MVD202611309999";

        await factory.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<ApplicationDbContext>();
            var customer = await db.Customers.FirstAsync();
            areaHnId = await db.Areas.Where(a => a.AreaCode == "HN").Select(a => a.AreaId).SingleAsync();

            var pendingOrder = new Order
            {
                CustomerId = customer.Id,
                PickupAreaId = areaHnId,
                DeliveryAreaId = areaHnId,
                TrackingCode = originalTrackingCode,
                PickupAddress = "Old Pickup",
                DeliveryAddress = "Old Delivery",
                DistanceKm = 2m,
                WeightKg = 1m,
                ReceiverName = "Old Receiver",
                ReceiverPhone = "0900000001",
                TotalPrice = 6000m,
                Payer = PayerType.Sender,
                PaymentMethod = "COD",
                PaymentStatus = PaymentStatus.Unpaid,
                Status = OrderStatus.Pending
            };
            db.Orders.Add(pendingOrder);
            await db.SaveChangesAsync();
            pendingOrderId = pendingOrder.Id;
        });

        using var customerClient = await factory.CreateAuthenticatedClientAsync("customer@test.local", "Customer@1234");
        var token = await GetAntiForgeryTokenAsync(customerClient, $"/Order/Edit/{pendingOrderId}");

        // Form matches Views/Order/Edit.cshtml (no Order.TrackingCode field)
        // Expected same-area price: raw = 15000 + 8*5000 + 3*2000 = 61000; 0.20 = 12200 -> ceil 13000
        var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Order.Id"] = pendingOrderId.ToString(),
            ["Order.PickupAreaId"] = areaHnId.ToString(),
            ["Order.DeliveryAreaId"] = areaHnId.ToString(),
            ["Order.PickupAddress"] = "New Pickup Address",
            ["Order.DeliveryAddress"] = "New Delivery Address",
            ["Order.DistanceKm"] = "8",
            ["Order.WeightKg"] = "3",
            ["Order.ReceiverName"] = "Updated Receiver",
            ["Order.ReceiverPhone"] = "0911222333",
            ["Order.Payer"] = "1",
            ["Order.PaymentMethod"] = "Online"
        });

        var postResponse = await customerClient.PostAsync($"/Order/Edit/{pendingOrderId}", form);

        Assert.Equal(HttpStatusCode.Redirect, postResponse.StatusCode);
        Assert.NotNull(postResponse.Headers.Location);
        Assert.Contains($"/Order/Details/{pendingOrderId}", postResponse.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);

        await factory.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<ApplicationDbContext>();
            var updated = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == pendingOrderId);

            Assert.Equal(originalTrackingCode, updated.TrackingCode);
            Assert.Equal("New Pickup Address", updated.PickupAddress);
            Assert.Equal("Updated Receiver", updated.ReceiverName);
            Assert.Equal(13000m, updated.TotalPrice);
            Assert.Equal(PaymentStatus.ProcessingOnline, updated.PaymentStatus);
        });
    }

    [Fact]
    public async Task ShipmentBatchEdit_HttpPost_ByAdminAndDispatcher_WithoutBatchCode_SucceedsAndPreservesBatchCode()
    {
        await using var factory = new TestWebApplicationFactory();
        var data = await factory.SeedBasicScenarioAsync();

        int secondHcmWarehouseId = 0;
        int firstHcmWarehouseId = 0;
        int shipperId = 0;

        await factory.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<ApplicationDbContext>();
            var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();

            var areaHn = await db.Areas.SingleAsync(a => a.AreaCode == "HN");
            var areaHcm = await db.Areas.SingleAsync(a => a.AreaCode == "HCM");
            firstHcmWarehouseId = await db.Warehouses.Where(w => w.AreaId == areaHcm.AreaId).Select(w => w.Id).FirstAsync();
            shipperId = await db.Employees.Where(e => e.Role == EmployeeRole.Shipper).Select(e => e.Id).FirstAsync();

            var secondWh = new Warehouse
            {
                Name = "Kho HCM 2",
                Address = "789 Quận 7, HCM",
                AreaId = areaHcm.AreaId
            };
            db.Warehouses.Add(secondWh);

            var dispatcherUser = new ApplicationUser
            {
                UserName = "dispatcher@test.local",
                Email = "dispatcher@test.local",
                FullName = "Dispatcher HN",
                EmailConfirmed = true,
                IsEmployee = true
            };
            var createResult = await userManager.CreateAsync(dispatcherUser, "Dispatcher@1234");
            Assert.True(createResult.Succeeded);
            var roleResult = await userManager.AddToRoleAsync(dispatcherUser, "Dispatcher");
            Assert.True(roleResult.Succeeded);

            db.Employees.Add(new Employee
            {
                UserId = dispatcherUser.Id,
                Role = EmployeeRole.Dispatcher,
                AreaId = areaHn.AreaId
            });

            await db.SaveChangesAsync();
            secondHcmWarehouseId = secondWh.Id;
        });

        // 1. Dispatcher edits DestinationWarehouseId and clears ShipperId (omits BatchCode)
        using var dispatcherClient = await factory.CreateAuthenticatedClientAsync("dispatcher@test.local", "Dispatcher@1234");
        var dispatcherToken = await GetAntiForgeryTokenAsync(dispatcherClient, $"/ShipmentBatch/Edit/{data.ShipmentBatchId}");

        var dispatcherForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = dispatcherToken,
            ["Id"] = data.ShipmentBatchId.ToString(),
            ["DestinationWarehouseId"] = secondHcmWarehouseId.ToString(),
            ["ShipperId"] = string.Empty
        });

        var dispatcherPost = await dispatcherClient.PostAsync($"/ShipmentBatch/Edit/{data.ShipmentBatchId}", dispatcherForm);
        Assert.Equal(HttpStatusCode.Redirect, dispatcherPost.StatusCode);

        await factory.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<ApplicationDbContext>();
            var batch = await db.ShipmentBatches.AsNoTracking().SingleAsync(b => b.Id == data.ShipmentBatchId);
            Assert.Equal("LO_261130_TEST01", batch.BatchCode);
            Assert.Equal(secondHcmWarehouseId, batch.DestinationWarehouseId);
            Assert.Null(batch.ShipperId);
        });

        // 2. Admin edits back to firstHcmWarehouseId and assigns shipperId (omits BatchCode)
        using var adminClient = await factory.CreateAuthenticatedClientAsync("admin@test.local", "Admin@1234");
        var adminToken = await GetAntiForgeryTokenAsync(adminClient, $"/ShipmentBatch/Edit/{data.ShipmentBatchId}");

        var adminForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = adminToken,
            ["Id"] = data.ShipmentBatchId.ToString(),
            ["DestinationWarehouseId"] = firstHcmWarehouseId.ToString(),
            ["ShipperId"] = shipperId.ToString()
        });

        var adminPost = await adminClient.PostAsync($"/ShipmentBatch/Edit/{data.ShipmentBatchId}", adminForm);
        Assert.Equal(HttpStatusCode.Redirect, adminPost.StatusCode);

        await factory.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<ApplicationDbContext>();
            var batch = await db.ShipmentBatches.AsNoTracking().SingleAsync(b => b.Id == data.ShipmentBatchId);
            Assert.Equal("LO_261130_TEST01", batch.BatchCode);
            Assert.Equal(firstHcmWarehouseId, batch.DestinationWarehouseId);
            Assert.Equal(shipperId, batch.ShipperId);
        });
    }

    [Fact]
    public async Task AreaCreateAndEdit_HttpPost_ByAdmin_WithoutAreaCode_Succeeds()
    {
        await using var factory = new TestWebApplicationFactory();
        await factory.SeedBasicScenarioAsync();
        using var adminClient = await factory.CreateAuthenticatedClientAsync("admin@test.local", "Admin@1234");

        // 1. POST /Area/Create without AreaCode
        var createToken = await GetAntiForgeryTokenAsync(adminClient, "/Area/Create");
        var createForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = createToken,
            ["AreaName"] = "Cần Thơ"
        });

        var createResponse = await adminClient.PostAsync("/Area/Create", createForm);
        Assert.Equal(HttpStatusCode.Redirect, createResponse.StatusCode);

        int createdAreaId = 0;
        await factory.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<ApplicationDbContext>();
            var created = await db.Areas.AsNoTracking().SingleAsync(a => a.AreaName == "Cần Thơ");
            Assert.True(created.IsActive);
            createdAreaId = created.AreaId;
        });

        // 2. POST /Area/Edit/{id} without AreaCode
        var editToken = await GetAntiForgeryTokenAsync(adminClient, $"/Area/Edit/{createdAreaId}");
        var editForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = editToken,
            ["AreaId"] = createdAreaId.ToString(),
            ["AreaName"] = "Thành phố Cần Thơ"
        });

        var editResponse = await adminClient.PostAsync($"/Area/Edit/{createdAreaId}", editForm);
        Assert.Equal(HttpStatusCode.Redirect, editResponse.StatusCode);

        await factory.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<ApplicationDbContext>();
            var updated = await db.Areas.AsNoTracking().SingleAsync(a => a.AreaId == createdAreaId);
            Assert.Equal("Thành phố Cần Thơ", updated.AreaName);
        });
    }

    [Fact]
    public async Task OtherAdminAndCustomerForms_HttpPost_SucceedUnderNullableEnable()
    {
        await using var factory = new TestWebApplicationFactory();
        await factory.SeedBasicScenarioAsync();

        int areaHnId = 0;
        int customerId = 0;
        int shipperId = 0;
        await factory.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<ApplicationDbContext>();
            areaHnId = await db.Areas.Where(a => a.AreaCode == "HN").Select(a => a.AreaId).SingleAsync();
            customerId = await db.Customers.Select(c => c.Id).FirstAsync();
            shipperId = await db.Employees.Where(e => e.Role == EmployeeRole.Shipper).Select(e => e.Id).FirstAsync();
        });

        using var adminClient = await factory.CreateAuthenticatedClientAsync("admin@test.local", "Admin@1234");
        using var customerClient = await factory.CreateAuthenticatedClientAsync("customer@test.local", "Customer@1234");

        // 1. Warehouse Create
        var whToken = await GetAntiForgeryTokenAsync(adminClient, "/Warehouse/Create");
        var whCreate = await adminClient.PostAsync("/Warehouse/Create", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = whToken,
            ["Name"] = "Kho Tây Hồ",
            ["Address"] = "10 Lạc Long Quân, HN",
            ["AreaId"] = areaHnId.ToString()
        }));
        Assert.Equal(HttpStatusCode.Redirect, whCreate.StatusCode);

        // 2. Customer Edit (Admin)
        var custEditToken = await GetAntiForgeryTokenAsync(adminClient, $"/Customer/Edit/{customerId}");
        var custEdit = await adminClient.PostAsync($"/Customer/Edit/{customerId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = custEditToken,
            ["Id"] = customerId.ToString(),
            ["User.FullName"] = "Nguyen Van Khach Updated",
            ["User.PhoneNumber"] = "0912345678",
            ["Address"] = "100 Updated Address"
        }));
        Assert.Equal(HttpStatusCode.Redirect, custEdit.StatusCode);

        // 3. Customer Info (Customer)
        var infoToken = await GetAntiForgeryTokenAsync(customerClient, "/Customer/Info");
        var infoPost = await customerClient.PostAsync("/Customer/Info", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = infoToken,
            ["Id"] = customerId.ToString(),
            ["User.FullName"] = "Nguyen Van Khach Self",
            ["User.Email"] = "customer@test.local",
            ["User.PhoneNumber"] = "0912345678",
            ["Address"] = "200 Self Address"
        }));
        Assert.Equal(HttpStatusCode.Redirect, infoPost.StatusCode);

        // 4. Employee Edit (Admin)
        var empEditToken = await GetAntiForgeryTokenAsync(adminClient, $"/Employee/Edit/{shipperId}");
        var empEdit = await adminClient.PostAsync($"/Employee/Edit/{shipperId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = empEditToken,
            ["Id"] = shipperId.ToString(),
            ["User.FullName"] = "Shipper Updated",
            ["User.Email"] = "shipper@test.local",
            ["Role"] = "Shipper",
            ["AreaId"] = areaHnId.ToString()
        }));
        Assert.Equal(HttpStatusCode.Redirect, empEdit.StatusCode);
    }
}
