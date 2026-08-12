# 🚚 BTLWebVanChuyen - Hệ Thống Quản Lý Vận Chuyển Hàng Hóa

![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?style=flat-square&logo=dotnet)
![ASP.NET Core](https://img.shields.io/badge/ASP.NET%20Core-MVC-512BD4?style=flat-square)
![EF Core](https://img.shields.io/badge/EF%20Core-8.0-blueviolet?style=flat-square)
![SQLite](https://img.shields.io/badge/SQLite-Database-003B57?style=flat-square&logo=sqlite)
![Bootstrap](https://img.shields.io/badge/Bootstrap-5.3-7952B3?style=flat-square&logo=bootstrap)
![License](https://img.shields.io/badge/License-MIT-green?style=flat-square)

Website Quản lý Vận chuyển & Logistics được xây dựng trên nền tảng **ASP.NET Core 8.0 MVC**, **Entity Framework Core** và **SQLite Database**. Hệ thống cung cấp giải pháp toàn diện cho việc tạo đơn, tính phí tự động, gom lô hàng, điều phối giao vận, quản lý ví điện tử và báo cáo thống kê doanh thu.

---

## 🌟 Tính năng cốt lõi

### 👑 1. Phân quyền & Quản trị hệ thống (Multi-Role Authorization)
Hệ thống phân quyền nghiêm ngặt với 4 vai trò người dùng (tích hợp **ASP.NET Core Identity**):
- **Admin (Quản trị viên)**:
  - Quản lý khu vực hoạt động (Hà Nội, TP.HCM, Đà Nẵng,...).
  - Quản lý danh sách kho hàng (Warehouse) thuộc từng khu vực.
  - Quản lý bảng giá vận chuyển (cước cơ bản, giá theo km, giá theo kg).
  - Quản lý tài khoản nhân viên (Điều phối viên, Shipper) và Khách hàng.
  - Xem báo cáo & thống kê tổng quan doanh thu toàn hệ thống.
- **Dispatcher (Điều phối viên)**:
  - Tiếp nhận và duyệt các đơn hàng từ khách hàng trong khu vực quản lý.
  - Gom các đơn hàng lẻ thành lô hàng (Shipment Batch).
  - Phân công lô hàng/đơn hàng cho Shipper phụ trách.
  - Theo dõi và ghi nhật ký lộ trình di chuyển của lô hàng.
- **Shipper (Nhân viên giao hàng)**:
  - Tiếp nhận lô hàng/đơn hàng được phân công.
  - Cập nhật trạng thái giao hàng thực tế (Đang giao, Giao thành công, Giao thất bại).
  - Ghi nhận phản hồi và lý do nếu giao hàng không thành công.
- **Customer (Khách hàng)**:
  - Đăng ký, đăng nhập và quản lý thông tin cá nhân.
  - Tạo đơn gửi hàng mới (nhập địa chỉ gửi/nhận, khối lượng, kích thước).
  - Tra cứu cước phí vận chuyển tự động theo khoảng cách và khối lượng.
  - Quản lý Ví điện tử (Ví khách hàng): Nạp tiền, thanh toán cước phí đơn hàng.
  - Theo dõi hành trình đơn hàng theo thời gian thực & nhận thông báo nội bộ.

---

### 📦 2. Quản lý Đơn hàng & Lô hàng (Order & Shipment Management)
- **Tính phí vận chuyển thông minh**: Tự động tính toán chi phí dựa trên bảng giá khu vực (Giá cơ bản + Đơn giá/km + Đơn giá/kg).
- **Quy trình đơn hàng chuẩn**: `Khởi tạo` ➡️ `Đã xác nhận` ➡️ `Đang gom lô` ➡️ `Đang vận chuyển` ➡️ `Đã đến kho` ➡️ `Đang giao hàng` ➡️ `Giao thành công` / `Giao thất bại`.
- **Nhật ký chi tiết (Order Logs & Batch Logs)**: Ghi lại từng mốc thời gian và người thay đổi trạng thái đơn hàng/lô hàng.

---

### 💳 3. Ví điện tử & Thanh toán (Wallet & Transactions)
- Mỗi khách hàng được cấp một **Ví điện tử** riêng để quản lý số dư.
- Hỗ trợ thanh toán trực tiếp cước phí vận chuyển qua Ví.
- Lưu trữ lịch sử giao dịch chi tiết (Nạp tiền, Trừ tiền thanh toán đơn hàng).

---

### 📊 4. Báo cáo & Thống kê (Reports & Analytics)
- Thống kê tổng số lượng đơn hàng, tỉ lệ đơn giao thành công / thất bại.
- Biểu đồ và thống kê tổng doanh thu theo ngày, tháng, năm hoặc theo từng khu vực.

---

### 🔔 5. Hệ thống thông báo (Notification System)
- Tự động phát thông báo đến người dùng khi đơn hàng chuyển trạng thái hoặc có cập nhật mới từ Điều phối viên/Shipper.

---

## 🔑 Tài khoản thử nghiệm (Seeded Data)

Hệ thống tự động khởi tạo dữ liệu mẫu và các tài khoản thử nghiệm khi chạy ứng dụng lần đầu:

| Vai trò | Email đăng nhập | Mật khẩu | Phạm vi / Ghi chú |
| :--- | :--- | :--- | :--- |
| **Admin** | `admin@webvanchuyen.com` | `Admin@123` | Toàn quyền hệ thống |
| **Dispatcher** | `dispatcher.hn@webvanchuyen.com` | `Dispatcher@123` | Điều phối Khu vực Hà Nội |
| **Dispatcher** | `dispatcher.hcm@webvanchuyen.com` | `Dispatcher@123` | Điều phối Khu vực TP.HCM |
| **Dispatcher** | `dispatcher.dn@webvanchuyen.com` | `Dispatcher@123` | Điều phối Khu vực Đà Nẵng |
| **Shipper** | `shipper.hn@webvanchuyen.com` | `Shipper@123` | Shipper Khu vực Hà Nội |
| **Shipper** | `shipper.hcm@webvanchuyen.com` | `Shipper@123` | Shipper Khu vực TP.HCM |
| **Shipper** | `shipper.dn@webvanchuyen.com` | `Shipper@123` | Shipper Khu vực Đà Nẵng |
| **Customer** | `khach1@gmail.com` | `Customer@123` | Khách hàng mẫu 1 (Hà Nội) |
| **Customer** | `khach2@gmail.com` | `Customer@123` | Khách hàng mẫu 2 (TP.HCM) |

---

## 📂 Cấu trúc dự án

```text
BTLWEB/
├── BTLWebVanChuyen.sln                 # Solution File
└── BTLWebVanChuyen/                    # Web Application Project
    ├── Controllers/                    # Controllers xử lý nghiệp vụ
    │   ├── AreaController.cs           # Quản lý khu vực
    │   ├── AuthController.cs           # Xử lý xác thực người dùng
    │   ├── CustomerController.cs       # Nghiệp vụ khách hàng
    │   ├── EmployeeController.cs       # Quản lý nhân viên (Dispatcher/Shipper)
    │   ├── OrderController.cs          # Quản lý & xử lý đơn hàng
    │   ├── PriceController.cs          # Quản lý bảng giá vận chuyển
    │   ├── ReportController.cs         # Thống kê & Báo cáo doanh thu
    │   ├── ShipmentBatchController.cs  # Điều phối & Quản lý lô hàng
    │   ├── WalletController.cs         # Quản lý Ví điện tử
    │   └── WarehouseController.cs      # Quản lý kho hàng
    ├── Data/                           # Entity Framework DbContext & Seed Data
    │   ├── ApplicationDbContext.cs     # Cấu hình các DbSet & quan hệ cơ sở dữ liệu
    │   └── DbInitializer.cs            # Tự động tạo dữ liệu mẫu & nạp tài khoản ban đầu
    ├── Models/                         # Đối tượng thực thể (Entities) & ViewModels
    │   ├── ApplicationUser.cs          # Mở rộng thông tin người dùng Identity
    │   ├── Order.cs                    # Thông tin đơn hàng
    │   ├── ShipmentBatch.cs            # Thông tin lô hàng vận chuyển
    │   ├── Warehouse.cs                # Kho hàng
    │   ├── Area.cs                     # Khu vực
    │   ├── PriceTable.cs               # Bảng giá
    │   ├── Wallet.cs                   # Ví điện tử
    │   └── ViewModels/                 # Các model dành riêng cho View
    ├── Views/                          # Giao diện HTML Razor Views
    ├── Utility/                        # Lớp tiện ích & Enums (Role, OrderStatus...)
    ├── Migrations/                     # Entity Framework Core Migrations
    ├── wwwroot/                        # File tĩnh (CSS, JS, Images, Bootstrap...)
    ├── appsettings.json                # Cấu hình chuỗi kết nối SQLite
    └── Program.cs                      # Khai báo Middleware, Dependency Injection & Pipeline
```

---

## 🛠️ Yêu cầu hệ thống

- **.NET SDK**: SDK 8.0 trở lên (`dotnet --version`)
- **Cơ sở dữ liệu**: SQLite (Đã tích hợp sẵn file `.db` tự động khởi tạo)
- **Công cụ phát triển**: Visual Studio 2022 / VS Code / Rider

---

## 🚀 Hướng dẫn Cài đặt & Khởi chạy

### 1. Clone Repository
```bash
git clone https://github.com/nvdung250405/BTLWEB.git
cd BTLWEB/BTLWebVanChuyen
```

### 2. Khôi phục Packages (Restore Dependencies)
```bash
dotnet restore
```

### 3. Khởi chạy Ứng dụng
```bash
dotnet run
```

Sau khi ứng dụng khởi chạy thành công, mở trình duyệt web và truy cập địa chỉ:
- `https://localhost:7045` (hoặc port được hiển thị trên Terminal).

> 💡 **Lưu ý**: Lần đầu tiên chạy, ứng dụng sẽ tự động chạy Migrations và nạp dữ liệu tài khoản mẫu vào SQLite database (`BTLWebVanDung.db`). Bạn có thể sử dụng ngay các tài khoản mẫu trong bảng ở trên để trải nghiệm hệ thống.

---

## 💻 Công nghệ sử dụng

- **Framework**: .NET 8.0 (ASP.NET Core MVC)
- **ORM**: Entity Framework Core 8.0
- **Database**: SQLite
- **Security**: ASP.NET Core Identity & Role-Based Authorization
- **Mapping**: AutoMapper
- **UI Framework**: Bootstrap 5, HTML5, CSS3, JavaScript, jQuery, FontAwesome
