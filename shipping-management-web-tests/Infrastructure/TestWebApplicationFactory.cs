using System.Net;
using System.Text.RegularExpressions;
using BTLWebVanChuyen.Data;
using BTLWebVanChuyen.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BTLWebVanChuyen.Tests.Infrastructure;

/// <summary>
/// Isolated WebApplicationFactory backed by an in-memory SQLite connection.
/// Never reads or modifies BTLWebVanDung.db.
/// </summary>
internal sealed class TestWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection;

    public TestWebApplicationFactory()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("SeedDemoData", "false");
        builder.UseSetting("ConnectionStrings:DefaultConnection", "DataSource=:memory:");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.RemoveAll<DbContextOptions>();

            services.AddDbContext<ApplicationDbContext>(options =>
                options.UseSqlite(_connection));
        });
    }

    public HttpClient CreateNoRedirectClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        HandleCookies = true,
        BaseAddress = new Uri("https://localhost")
    });

    public async Task WithScopeAsync(Func<IServiceProvider, Task> action)
    {
        using var scope = Services.CreateScope();
        await action(scope.ServiceProvider);
    }

    public async Task<HttpClient> CreateAuthenticatedClientAsync(string email, string password)
    {
        var client = CreateNoRedirectClient();
        var loginPageResponse = await client.GetAsync("/Auth/Login");
        loginPageResponse.EnsureSuccessStatusCode();

        var html = await loginPageResponse.Content.ReadAsStringAsync();
        var tokenMatch = Regex.Match(
            html,
            @"name=""__RequestVerificationToken""[^>]*value=""([^""]+)""",
            RegexOptions.IgnoreCase);

        if (!tokenMatch.Success)
        {
            throw new InvalidOperationException("Could not find __RequestVerificationToken on /Auth/Login.");
        }

        var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email,
            ["Password"] = password,
            ["RememberMe"] = "false",
            ["__RequestVerificationToken"] = tokenMatch.Groups[1].Value
        });

        var postResponse = await client.PostAsync("/Auth/Login", form);
        if (postResponse.StatusCode != HttpStatusCode.Redirect)
        {
            var body = await postResponse.Content.ReadAsStringAsync();
            throw new InvalidOperationException($"Login failed for {email}: {(int)postResponse.StatusCode} - {body}");
        }

        return client;
    }

    public async Task<SeededIntegrationData> SeedBasicScenarioAsync()
    {
        var data = new SeededIntegrationData();

        await WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<ApplicationDbContext>();
            var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();

            var areaHn = new Area { AreaName = "Hà Nội", AreaCode = "HN", IsActive = true };
            var areaHcm = new Area { AreaName = "Hồ Chí Minh", AreaCode = "HCM", IsActive = true };
            db.Areas.AddRange(areaHn, areaHcm);
            await db.SaveChangesAsync();

            var whHn = new Warehouse { Name = "Kho HN", Address = "123 Cầu Giấy, HN", AreaId = areaHn.AreaId };
            var whHcm = new Warehouse { Name = "Kho HCM", Address = "456 Quận 1, HCM", AreaId = areaHcm.AreaId };
            db.Warehouses.AddRange(whHn, whHcm);

            var priceHn = new PriceTable
            {
                AreaId = areaHn.AreaId,
                BasePrice = 15000m,
                PricePerKm = 5000m,
                WeightPrice = 2000m
            };
            var priceHcm = new PriceTable
            {
                AreaId = areaHcm.AreaId,
                BasePrice = 20000m,
                PricePerKm = 6000m,
                WeightPrice = 3000m
            };
            db.PriceTables.AddRange(priceHn, priceHcm);

            var adminUser = new ApplicationUser
            {
                UserName = "admin@test.local",
                Email = "admin@test.local",
                FullName = "Admin Test",
                EmailConfirmed = true
            };
            await CreateUserAsync(userManager, adminUser, "Admin@1234", "Admin");

            var customerUser = new ApplicationUser
            {
                UserName = "customer@test.local",
                Email = "customer@test.local",
                FullName = "Nguyen Van Khach PII",
                PhoneNumber = "0912345678",
                EmailConfirmed = true,
                IsCustomer = true
            };
            await CreateUserAsync(userManager, customerUser, "Customer@1234", "Customer");

            var customer = new Customer
            {
                UserId = customerUser.Id,
                Address = "99 Secret Sender Street"
            };
            db.Customers.Add(customer);

            var shipperUser = new ApplicationUser
            {
                UserName = "shipper@test.local",
                Email = "shipper@test.local",
                FullName = "Shipper Test",
                EmailConfirmed = true,
                IsEmployee = true
            };
            await CreateUserAsync(userManager, shipperUser, "Shipper@1234", "Shipper");

            var shipper = new Employee
            {
                UserId = shipperUser.Id,
                Role = EmployeeRole.Shipper,
                AreaId = areaHn.AreaId
            };
            db.Employees.Add(shipper);
            await db.SaveChangesAsync();

            var order = new Order
            {
                CustomerId = customer.Id,
                PickupAreaId = areaHn.AreaId,
                DeliveryAreaId = areaHcm.AreaId,
                TrackingCode = "MVD202611300001",
                ReceiverName = "Tran Thi Nguoi Nhan PII",
                ReceiverPhone = "0987654321",
                PickupAddress = "10 Secret Pickup Addr",
                DeliveryAddress = "20 Secret Delivery Addr",
                DistanceKm = 10m,
                WeightKg = 2m,
                TotalPrice = 43000m,
                Payer = PayerType.Sender,
                PaymentMethod = "COD",
                PaymentStatus = PaymentStatus.Unpaid,
                Status = OrderStatus.PickupSuccess,
                PickupWarehouseId = whHn.Id,
                CreatedAt = new DateTime(2026, 11, 30, 10, 0, 0),
                OrderLogs = new List<OrderLog>
                {
                    new()
                    {
                        Status = OrderStatus.Pending,
                        Time = new DateTime(2026, 11, 30, 10, 0, 0),
                        Note = "Tạo đơn mới với thông tin nội bộ nhạy cảm",
                        UpdatedBy = customerUser.Email
                    }
                }
            };
            db.Orders.Add(order);
            await db.SaveChangesAsync();

            var batch = new ShipmentBatch
            {
                BatchCode = "LO_261130_TEST01",
                OriginWarehouseId = whHn.Id,
                DestinationWarehouseId = whHcm.Id,
                ShipperId = shipper.Id,
                Status = ShipmentBatchStatus.Created,
                CreatedAt = new DateTime(2026, 11, 30, 11, 0, 0)
            };
            db.ShipmentBatches.Add(batch);
            await db.SaveChangesAsync();

            order.ShipmentBatchId = batch.Id;
            await db.SaveChangesAsync();

            data.OrderId = order.Id;
            data.TrackingCode = order.TrackingCode;
            data.PriceTableId = priceHn.Id;
            data.ShipmentBatchId = batch.Id;
        });

        return data;
    }

    private static async Task CreateUserAsync(
        UserManager<ApplicationUser> userManager,
        ApplicationUser user,
        string password,
        string role)
    {
        var create = await userManager.CreateAsync(user, password);
        if (!create.Succeeded)
        {
            throw new InvalidOperationException(string.Join("; ", create.Errors.Select(e => e.Description)));
        }

        var addRole = await userManager.AddToRoleAsync(user, role);
        if (!addRole.Succeeded)
        {
            throw new InvalidOperationException(string.Join("; ", addRole.Errors.Select(e => e.Description)));
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _connection.Dispose();
        }
    }
}

internal sealed class SeededIntegrationData
{
    public int OrderId { get; set; }
    public string TrackingCode { get; set; } = string.Empty;
    public int PriceTableId { get; set; }
    public int ShipmentBatchId { get; set; }
}
