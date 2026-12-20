using BTLWebVanChuyen.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace BTLWebVanChuyen.Data
{
    public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        // DbSet
        public DbSet<Customer> Customers { get; set; }
        public DbSet<Employee> Employees { get; set; }
        public DbSet<Area> Areas { get; set; }
        public DbSet<PriceTable> PriceTables { get; set; }
        public DbSet<Order> Orders { get; set; }
        public DbSet<OrderLog> OrderLogs { get; set; }
        public DbSet<Report> Reports { get; set; }
        public DbSet<Warehouse> Warehouses { get; set; }
        public DbSet<Notification> Notifications { get; set; }
        public DbSet<Wallet> Wallets { get; set; }
        public DbSet<WalletTransaction> WalletTransactions { get; set; }
        public DbSet<ShipmentBatch> ShipmentBatches { get; set; }
        public DbSet<ShipmentBatchLog> ShipmentBatchLogs { get; set; }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            // 1. User - Customer 1-1
            builder.Entity<ApplicationUser>()
                .HasOne(u => u.Customer)
                .WithOne(c => c.User)
                .HasForeignKey<Customer>(c => c.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            // 2. User - Employee 1-1
            builder.Entity<ApplicationUser>()
                .HasOne(u => u.Employee)
                .WithOne(e => e.User)
                .HasForeignKey<Employee>(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            // 3. Area - Order
            builder.Entity<Order>()
                .HasOne(o => o.PickupArea)
                .WithMany(a => a.PickupOrders)
                .HasForeignKey(o => o.PickupAreaId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Order>()
                .HasOne(o => o.DeliveryArea)
                .WithMany(a => a.DeliveryOrders)
                .HasForeignKey(o => o.DeliveryAreaId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Order>()
                .HasIndex(o => o.TrackingCode)
                .IsUnique()
                .HasFilter("\"TrackingCode\" <> ''");

            // 4. Area - Warehouse (Restrict)
            builder.Entity<Warehouse>()
                .HasOne(w => w.Area)
                .WithMany(a => a.Warehouses)
                .HasForeignKey(w => w.AreaId)
                .OnDelete(DeleteBehavior.Restrict);

            // 5. Area - PriceTable (Restrict + Unique AreaId)
            builder.Entity<PriceTable>()
                .HasOne(p => p.Area)
                .WithMany(a => a.PriceTables)
                .HasForeignKey(p => p.AreaId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<PriceTable>()
                .HasIndex(p => p.AreaId)
                .IsUnique();

            // 6. Order - Dispatcher (Restrict để tránh multiple cascade)
            builder.Entity<Order>()
                .HasOne(o => o.Dispatcher)
                .WithMany(e => e.OrdersAsDispatcher)
                .HasForeignKey(o => o.DispatcherId)
                .OnDelete(DeleteBehavior.Restrict);

            // 7. Order - Shipper (Restrict)
            builder.Entity<Order>()
                .HasOne(o => o.Shipper)
                .WithMany(e => e.OrdersAsShipper)
                .HasForeignKey(o => o.ShipperId)
                .OnDelete(DeleteBehavior.Restrict);

            // 8. Order - Customer (Restrict để bảo toàn dữ liệu đơn hàng)
            builder.Entity<Order>()
                .HasOne(o => o.Customer)
                .WithMany(c => c.Orders)
                .HasForeignKey(o => o.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);

            // 9. OrderLog - Order 1-n (Cascade khi admin xóa đơn)
            builder.Entity<OrderLog>()
                .HasOne(l => l.Order)
                .WithMany(o => o.OrderLogs)
                .HasForeignKey(l => l.OrderId)
                .OnDelete(DeleteBehavior.Cascade);

            // 10. Notification - User (ApplicationUser) 1-n
            builder.Entity<Notification>()
                .HasOne(n => n.User)
                .WithMany()
                .HasForeignKey(n => n.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            // 11. Notification - Order (tùy chọn) 1-n
            builder.Entity<Notification>()
                .HasOne(n => n.Order)
                .WithMany()
                .HasForeignKey(n => n.OrderId)
                .OnDelete(DeleteBehavior.Restrict);

            // 12. User - Wallet (1-1, Restrict để bảo toàn dữ liệu tài chính)
            builder.Entity<ApplicationUser>()
                .HasOne<Wallet>()
                .WithOne(w => w.User)
                .HasForeignKey<Wallet>(w => w.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            // 13. WalletTransaction - Wallet (Restrict) & RelatedOrder (SetNull)
            builder.Entity<WalletTransaction>()
                .HasOne(wt => wt.Wallet)
                .WithMany()
                .HasForeignKey(wt => wt.WalletId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<WalletTransaction>()
                .HasOne(wt => wt.RelatedOrder)
                .WithMany()
                .HasForeignKey(wt => wt.RelatedOrderId)
                .OnDelete(DeleteBehavior.SetNull);

            // 14. Config Lô hàng
            builder.Entity<ShipmentBatch>()
                .HasIndex(b => b.BatchCode)
                .IsUnique();

            builder.Entity<ShipmentBatch>()
                .HasOne(b => b.OriginWarehouse)
                .WithMany()
                .HasForeignKey(b => b.OriginWarehouseId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<ShipmentBatch>()
                .HasOne(b => b.DestinationWarehouse)
                .WithMany()
                .HasForeignKey(b => b.DestinationWarehouseId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Order>()
                .HasOne(o => o.ShipmentBatch)
                .WithMany(b => b.Orders)
                .HasForeignKey(o => o.ShipmentBatchId)
                .OnDelete(DeleteBehavior.SetNull); // Xóa lô thì đơn không mất, chỉ rời khỏi lô

            // 15. Config BatchLog
            builder.Entity<ShipmentBatchLog>()
                .HasOne(l => l.ShipmentBatch)
                .WithMany(b => b.BatchLogs)
                .HasForeignKey(l => l.ShipmentBatchId)
                .OnDelete(DeleteBehavior.Cascade);
        }

        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            UpdateConcurrencyStamps();
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }

        public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            UpdateConcurrencyStamps();
            return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        private void UpdateConcurrencyStamps()
        {
            foreach (var entry in ChangeTracker.Entries())
            {
                if (entry.State != EntityState.Added && entry.State != EntityState.Modified)
                    continue;

                if (entry.Entity is Wallet or Order or ShipmentBatch or PriceTable)
                {
                    var prop = entry.Property("ConcurrencyStamp");
                    if (entry.State == EntityState.Modified ||
                        (prop.CurrentValue is Guid current && current == Guid.Empty))
                    {
                        prop.CurrentValue = Guid.NewGuid();
                    }
                }
            }
        }
    }
}
