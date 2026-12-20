using System.Security.Claims;
using BTLWebVanChuyen.Data;
using BTLWebVanChuyen.Models;
using BTLWebVanChuyen.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BTLWebVanChuyen.Tests.Infrastructure;

/// <summary>
/// Isolated per-test SQLite in-memory database and Identity/DI container.
/// Never touches BTLWebVanDung.db.
/// </summary>
public sealed class TestDatabaseScope : IAsyncDisposable
{
    private readonly SqliteConnection _connection;
    public ServiceProvider ServiceProvider { get; }
    public ApplicationDbContext DbContext { get; }
    public UserManager<ApplicationUser> UserManager { get; }
    public RoleManager<IdentityRole> RoleManager { get; }
    public IPricingService PricingService { get; }

    private TestDatabaseScope(SqliteConnection connection, ServiceProvider serviceProvider)
    {
        _connection = connection;
        ServiceProvider = serviceProvider;
        DbContext = serviceProvider.GetRequiredService<ApplicationDbContext>();
        UserManager = serviceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        RoleManager = serviceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        PricingService = serviceProvider.GetRequiredService<IPricingService>();
    }

    public static async Task<TestDatabaseScope> CreateAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(connection));
        services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.Password.RequiredLength = 8;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = false;
            })
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddDefaultTokenProviders();

        services.AddScoped<IPricingService, PricingService>();

        var provider = services.BuildServiceProvider();
        var scope = new TestDatabaseScope(connection, provider);

        await scope.DbContext.Database.MigrateAsync();
        foreach (var role in new[] { "Admin", "Dispatcher", "Shipper", "Customer" })
        {
            if (!await scope.RoleManager.RoleExistsAsync(role))
            {
                var result = await scope.RoleManager.CreateAsync(new IdentityRole(role));
                if (!result.Succeeded)
                {
                    throw new InvalidOperationException($"Failed creating role {role}");
                }
            }
        }

        return scope;
    }

    public async Task<ApplicationUser> CreateUserAsync(string email, string fullName, string role, bool isCustomer = false, bool isEmployee = false)
    {
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullName = fullName,
            EmailConfirmed = true,
            IsCustomer = isCustomer,
            IsEmployee = isEmployee
        };

        var createResult = await UserManager.CreateAsync(user, "Test@1234");
        if (!createResult.Succeeded)
        {
            throw new InvalidOperationException(string.Join("; ", createResult.Errors.Select(e => e.Description)));
        }

        var roleResult = await UserManager.AddToRoleAsync(user, role);
        if (!roleResult.Succeeded)
        {
            throw new InvalidOperationException(string.Join("; ", roleResult.Errors.Select(e => e.Description)));
        }

        return user;
    }

    public async Task<Customer> CreateCustomerAsync(string email, string fullName = "Test Customer", string address = "123 Street")
    {
        var user = await CreateUserAsync(email, fullName, "Customer", isCustomer: true);
        var customer = new Customer
        {
            UserId = user.Id,
            Address = address
        };
        DbContext.Customers.Add(customer);
        await DbContext.SaveChangesAsync();
        return customer;
    }

    public async Task<Employee> CreateEmployeeAsync(string email, string fullName, EmployeeRole role, int areaId)
    {
        var roleName = role == EmployeeRole.Dispatcher ? "Dispatcher" : "Shipper";
        var user = await CreateUserAsync(email, fullName, roleName, isEmployee: true);
        var employee = new Employee
        {
            UserId = user.Id,
            Role = role,
            AreaId = areaId
        };
        DbContext.Employees.Add(employee);
        await DbContext.SaveChangesAsync();
        return employee;
    }

    public async Task<(Area Area, Warehouse Warehouse, PriceTable PriceTable)> CreateAreaWithWarehouseAndPriceAsync(
        string name,
        string code,
        decimal basePrice = 15000m,
        decimal pricePerKm = 5000m,
        decimal weightPrice = 2000m)
    {
        var area = new Area { AreaName = name, AreaCode = code, IsActive = true };
        DbContext.Areas.Add(area);
        await DbContext.SaveChangesAsync();

        var warehouse = new Warehouse
        {
            Name = $"Kho {name}",
            Address = $"100 {name}",
            AreaId = area.AreaId
        };
        DbContext.Warehouses.Add(warehouse);

        var priceTable = new PriceTable
        {
            AreaId = area.AreaId,
            BasePrice = basePrice,
            PricePerKm = pricePerKm,
            WeightPrice = weightPrice
        };
        DbContext.PriceTables.Add(priceTable);

        await DbContext.SaveChangesAsync();
        return (area, warehouse, priceTable);
    }

    public static void AttachUser(Controller controller, ApplicationUser user, params string[] roles)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id),
            new(ClaimTypes.Name, user.UserName ?? user.Email ?? user.Id),
            new(ClaimTypes.Email, user.Email ?? string.Empty)
        };
        foreach (var role in roles)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        var identity = new ClaimsIdentity(claims, "TestAuth");
        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(identity)
        };

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = httpContext
        };
        controller.TempData = new TempDataDictionary(httpContext, new InMemoryTempDataProvider());
    }

    public async ValueTask DisposeAsync()
    {
        await DbContext.DisposeAsync();
        await ServiceProvider.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private sealed class InMemoryTempDataProvider : ITempDataProvider
    {
        private readonly Dictionary<string, object?> _data = new();

        public IDictionary<string, object?> LoadTempData(HttpContext context) => _data;

        public void SaveTempData(HttpContext context, IDictionary<string, object?> values)
        {
            _data.Clear();
            foreach (var kvp in values)
            {
                _data[kvp.Key] = kvp.Value;
            }
        }
    }
}
