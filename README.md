# 🚚 BTLWebVanChuyen (FASTERSHIP) - Hệ Thống Quản Lý Vận Chuyển Hàng Hóa

![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?style=flat-square&logo=dotnet)
![ASP.NET Core](https://img.shields.io/badge/ASP.NET%20Core-MVC-512BD4?style=flat-square)
![EF Core](https://img.shields.io/badge/EF%20Core-8.0-blueviolet?style=flat-square)
![SQLite](https://img.shields.io/badge/SQLite-Database-003B57?style=flat-square&logo=sqlite)
![Bootstrap](https://img.shields.io/badge/Bootstrap-5.3-7952B3?style=flat-square&logo=bootstrap)
![License](https://img.shields.io/badge/License-MIT-green?style=flat-square)

Website Quản lý Vận chuyển & Logistics được xây dựng trên nền tảng **ASP.NET Core 8.0 MVC**, **Entity Framework Core 8.0** và **SQLite Database**. Hệ thống cung cấp giải pháp toàn diện cho việc tạo đơn, tính cước phí tự động phía máy chủ, gom lô hàng liên khu vực, điều phối giao vận, quản lý ví điện tử nội bộ và báo cáo thống kê doanh thu.

---

## 🌟 Tính năng cốt lõi

### 👑 1. Phân quyền & Quản trị hệ thống (Multi-Role Authorization)
Hệ thống phân quyền theo vai trò dựa trên **ASP.NET Core Identity** với 4 vai trò chính:
- **Admin (Quản trị viên)**:
  - Quản lý khu vực hoạt động (Hà Nội, Hồ Chí Minh, Đà Nẵng,...).
  - Quản lý danh sách kho hàng (`Warehouse`) thuộc từng khu vực.
  - Quản lý bảng giá vận chuyển (`PriceTable`: cước cơ bản, giá theo km, giá theo kg).
  - Quản lý tài khoản nhân viên (Điều phối viên, Shipper) và Khách hàng.
  - Xem báo cáo & thống kê đơn hàng, doanh thu theo ngày, theo khu vực và tổng hợp.
- **Dispatcher (Điều phối viên)**:
  - Tiếp nhận, điều phối và phân công đơn hàng trong khu vực quản lý.
  - Gom các đơn hàng liên khu vực thành lô hàng (`ShipmentBatch`) và quản lý lộ trình (`Created` → `InTransit` → `Completed`).
  - Phân công Shipper lấy hàng, giao hàng và xử lý hoàn trả.
- **Shipper (Nhân viên giao hàng)**:
  - Tiếp nhận đơn hàng được phân công theo từng chặng (lấy hàng, giao hàng, hoàn trả).
  - Cập nhật trạng thái thực tế, lý do thất bại và xác nhận thu tiền COD.
- **Customer (Khách hàng)**:
  - Đăng ký, đăng nhập và quản lý thông tin cá nhân / đổi mật khẩu.
  - Tạo đơn gửi hàng mới, chỉnh sửa hoặc hủy đơn khi đang chờ xử lý.
  - Xem bảng giá vận chuyển và ước tính cước phí theo khu vực, khoảng cách, khối lượng.
  - Quản lý Ví điện tử cá nhân: Nạp tiền, Rút tiền, Thanh toán đơn hàng qua Ví và nhận Hoàn tiền tự động.
  - Tra cứu hành trình đơn hàng theo mã vận đơn và nhận thông báo nội bộ.

---

### 📦 2. Quản lý Đơn hàng & Lô hàng (Order & Shipment Management)
- **Tính phí vận chuyển tập trung (`PricingService`)**: Tự động tính toán cước phí phía máy chủ dựa trên bảng giá khu vực (Giá cơ bản + Đơn giá/km + Đơn giá/kg).
- **Quy trình trạng thái đơn hàng (`OrderStatus`)**:
  1. **Khởi tạo & Lấy hàng**: `Pending` (Đang chờ xử lý) → `AssignedPickupShipper` (Đã giao cho shipper khu vực lấy) → `Picking` (Đang lấy hàng) → `PickupSuccess` (Lấy hàng thành công - đã về kho khu vực lấy) hoặc `PickupFailed` (Lấy hàng thất bại).
  2. **Trung chuyển liên khu vực**: `PickupSuccess` → `InterAreaTransporting` (Đang vận chuyển liên khu vực qua `ShipmentBatch`) → `ArrivedDeliveryHub` (Đã đến kho khu vực giao).
  3. **Giao hàng**: `AssignedDeliveryShipper` (Đã giao cho shipper khu vực giao) → `Delivering` (Đang giao hàng) → `Delivered` (Giao thành công) hoặc `DeliveryFailed` (Giao thất bại - đã về kho giao).
  4. **Hoàn trả & Hủy**: `ReadyToReturn` (Chờ hoàn trả) → `Returning` (Đang hoàn trả về kho lấy) → `ArrivedPickupTerminal` (Đã về kho lấy - chờ hoàn trả) → `AssignedReturnShipper` (Đã giao shipper hoàn trả) → `ReturningToSender` (Đang hoàn trả về người gửi) → `Returned` (Trả hàng thành công) / `ReturnFailed` (Trả hàng thất bại), hoặc `Cancelled` (Đã hủy).
- **Nhật ký chi tiết (`OrderLog` & `ShipmentBatchLog`)**: Lưu vết thời gian, trạng thái và người thực hiện ở từng bước xử lý.

---

### 💳 3. Ví điện tử & Thanh toán nội bộ (Wallet & Transactions)
- Hệ thống sử dụng **Ví điện tử nội bộ** (`Wallet` & `WalletTransaction`), **không tích hợp cổng thanh toán VNPay**.
- Các nghiệp vụ hỗ trợ:
  - **Nạp tiền (Deposit)**: Bổ sung số dư vào ví tài khoản.
  - **Rút tiền (Withdraw)**: Rút số dư khả dụng từ ví.
  - **Thanh toán đơn hàng qua Ví (Pay order via Wallet)**: Thanh toán cước phí vận chuyển trực tiếp từ số dư ví khi người dùng chọn thanh toán qua ví.
  - **Hoàn tiền tự động (Refund)**: Tự động hoàn tiền về ví khách hàng khi đơn hàng đã thanh toán bị hủy hoặc hoàn trả thành công (`PaymentStatus.Refunded`).
  - **Đối soát COD**: Ghi nhận giao dịch thu hộ / đối soát COD khi Shipper xác nhận thu tiền mặt.

---

### 📊 4. Báo cáo & Thống kê (Reports & Analytics)
- Thống kê số lượng đơn hàng (tổng đơn, đang vận chuyển, giao thành công, hủy/thất bại) và doanh thu đã thanh toán theo ngày (`DailyReport`), theo khu vực (`AreaReport`) và tổng hợp theo khoảng thời gian (`SummaryReport`).

---

### 🔔 5. Hệ thống thông báo (Notification System)
- Tự động phát thông báo nội bộ đến Khách hàng, Điều phối viên và Shipper khi có đơn hàng mới hoặc khi trạng thái đơn hàng thay đổi.

---

## 🔑 Tài khoản thử nghiệm (Seeded Data)

Trong môi trường phát triển, ứng dụng tự động khởi tạo dữ liệu mẫu (`DbInitializer`) gồm khu vực, kho hàng, bảng giá và 10 tài khoản thử nghiệm:

| Vai trò | Email đăng nhập | Mật khẩu | Phạm vi / Ghi chú |
| :--- | :--- | :--- | :--- |
| **Admin** | `admin@webvanchuyen.com` | `Admin@123` | Toàn quyền hệ thống |
| **Dispatcher** | `dispatcher.hn@webvanchuyen.com` | `Dispatcher@123` | Điều phối Khu vực Hà Nội |
| **Dispatcher** | `dispatcher.hcm@webvanchuyen.com` | `Dispatcher@123` | Điều phối Khu vực Hồ Chí Minh |
| **Dispatcher** | `dispatcher.dn@webvanchuyen.com` | `Dispatcher@123` | Điều phối Khu vực Đà Nẵng |
| **Shipper** | `shipper.hn@webvanchuyen.com` | `Shipper@123` | Shipper Khu vực Hà Nội |
| **Shipper** | `shipper.hcm@webvanchuyen.com` | `Shipper@123` | Shipper Khu vực Hồ Chí Minh |
| **Shipper** | `shipper.dn@webvanchuyen.com` | `Shipper@123` | Shipper Khu vực Đà Nẵng |
| **Customer** | `khach1@gmail.com` | `Customer@123` | Khách hàng mẫu 1 (Hà Nội) |
| **Customer** | `khach2@gmail.com` | `Customer@123` | Khách hàng mẫu 2 (TP.HCM) |
| **Customer** | `khach3@gmail.com` | `Customer@123` | Khách hàng mẫu 3 (Đà Nẵng) |

---

## 📂 Cấu trúc dự án

```text
shipping-management-web/
├── shipping-management-web.sln         # Solution File
├── shipping-management-web/            # Web Application Project
└── shipping-management-web-tests/      # Test Project
    ├── Controllers/                    # Controllers xử lý nghiệp vụ
    │   ├── AreaController.cs           # Quản lý khu vực
    │   ├── AuthController.cs           # Đăng ký, đăng nhập, đăng xuất, phân quyền từ chối
    │   ├── CustomerController.cs       # Quản lý khách hàng & hồ sơ cá nhân
    │   ├── EmployeeController.cs       # Quản lý nhân viên (Dispatcher/Shipper)
    │   ├── HomeController.cs           # Trang chủ, chính sách bảo mật & trang lỗi
    │   ├── NotificationController.cs   # Quản lý thông báo người dùng
    │   ├── OrderController.cs          # Quản lý đơn hàng, điều phối, giao hàng & tra cứu
    │   ├── PriceController.cs          # Quản lý bảng giá vận chuyển
    │   ├── ReportController.cs         # Thống kê & báo cáo doanh thu
    │   ├── ShipmentBatchController.cs  # Gom lô & điều phối vận chuyển liên khu vực
    │   ├── WalletController.cs         # Quản lý Ví điện tử (Nạp/Rút/Lịch sử)
    │   └── WarehouseController.cs      # Quản lý kho hàng
    ├── Data/                           # Entity Framework DbContext & Seed Data
    │   ├── ApplicationDbContext.cs     # Cấu hình DbSet, quan hệ & chỉ mục dữ liệu
    │   └── DbInitializer.cs            # Tự động migrate & nạp dữ liệu mẫu khi khởi chạy
    ├── Models/                         # Entities, Enums & ViewModels
    │   ├── ApplicationUser.cs          # Mở rộng IdentityUser
    │   ├── Area.cs                     # Khu vực hoạt động
    │   ├── Customer.cs                 # Thông tin khách hàng
    │   ├── Employee.cs                 # Thông tin nhân viên
    │   ├── Notification.cs             # Thông báo nội bộ
    │   ├── Order.cs                    # Đơn hàng
    │   ├── OrderLog.cs                 # Nhật ký xử lý đơn hàng
    │   ├── OrderStatus.cs              # Enum quy trình trạng thái đơn hàng
    │   ├── PaymentStatus.cs            # Enum trạng thái thanh toán & người trả phí
    │   ├── PriceTable.cs               # Bảng giá theo khu vực
    │   ├── ShipmentBatch.cs            # Lô hàng liên khu vực
    │   ├── ShipmentBatchLog.cs         # Nhật ký lộ trình lô hàng
    │   ├── ShipmentBatchStatus.cs      # Enum trạng thái lô hàng
    │   ├── Wallet.cs                   # Ví điện tử người dùng
    │   ├── WalletTransaction.cs        # Lịch sử giao dịch ví
    │   ├── Warehouse.cs                # Kho hàng
    │   └── ViewModels/                 # Các ViewModel phục vụ View & Form
    ├── Services/                       # Lớp nghiệp vụ dùng chung
    │   ├── IPricingService.cs          # Interface dịch vụ tính cước phí
    │   └── PricingService.cs           # Cài đặt công thức tính giá cước vận chuyển
    ├── Utility/                        # Lớp tiện ích
    │   └── EnumExtensions.cs           # Đọc thuộc tính Display Name từ Enum
    ├── Views/                          # Giao diện Razor Views theo từng module
    │   ├── Area/                       # Views quản lý khu vực
    │   ├── Auth/                       # Login, Register, AccessDenied
    │   ├── Customer/                   # Views khách hàng & hồ sơ
    │   ├── Employee/                   # Views nhân viên
    │   ├── Home/                       # Index, Privacy
    │   ├── Notification/               # Danh sách thông báo
    │   ├── Order/                      # Tạo, sửa, chi tiết, tra cứu đơn hàng
    │   ├── Price/                      # Bảng giá
    │   ├── Report/                     # Báo cáo theo ngày, khu vực, tổng hợp
    │   ├── Shared/                     # _Layout, Error, ValidationScriptsPartial
    │   ├── ShipmentBatch/              # Quản lý lô hàng
    │   ├── Wallet/                     # Ví điện tử & giao dịch
    │   └── Warehouse/                  # Kho hàng
    ├── Migrations/                     # Entity Framework Core Migrations
    ├── wwwroot/                        # Tài nguyên tĩnh (CSS, JS, thư viện frontend)
    ├── Properties/
    │   └── launchSettings.json         # Cấu hình URL & cổng chạy cục bộ
    ├── appsettings.json                # Cấu hình chuỗi kết nối SQLite & Logging
    └── Program.cs                      # Cấu hình DI, Identity, Middleware & Routing
```

---

## 🛠️ Yêu cầu hệ thống

- **.NET SDK**: .NET 8.0 SDK trở lên (`dotnet --version`)
- **Cơ sở dữ liệu**: SQLite (tự động tạo file database và chạy Migrations khi khởi động)
- **Công cụ phát triển**: Visual Studio 2022 / VS Code / JetBrains Rider

---

## 🚀 Hướng dẫn Cài đặt & Khởi chạy

### 1. Clone Repository
```bash
git clone https://github.com/nvdung250405/shipping-management-web.git
cd shipping-management-web/shipping-management-web
```

### 2. Khôi phục Packages (Restore Dependencies)
```bash
dotnet restore
```

### 3. Khởi chạy Ứng dụng
```bash
dotnet run
```

Sau khi ứng dụng khởi chạy thành công, mở trình duyệt web và truy cập một trong các địa chỉ sau (theo `Properties/launchSettings.json`):
- **HTTPS**: `https://localhost:7155`
- **HTTP**: `http://localhost:5120`

> 💡 **Lưu ý**: Khi chạy ở môi trường `Development`, ứng dụng sẽ tự động áp dụng EF Core Migrations và khởi tạo dữ liệu mẫu vào SQLite (`BTLWebVanDung.db`). Bạn có thể đăng nhập ngay bằng các tài khoản mẫu trong bảng trên.

---

## 💻 Công nghệ sử dụng

- **Framework**: .NET 8.0 (ASP.NET Core MVC)
- **ORM**: Entity Framework Core 8.0
- **Database**: SQLite
- **Security**: ASP.NET Core Identity, Cookie Authentication & Role-Based Authorization
- **UI Framework**: Bootstrap 5, HTML5, CSS3, JavaScript, jQuery, FontAwesome
