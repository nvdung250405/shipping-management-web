using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace BTLWebVanChuyen.Models
{
    public class Order
    {
        public int Id { get; set; }

        // Customer
        public int CustomerId { get; set; }
        [ValidateNever]
        public Customer Customer { get; set; } = null!;

        // Employee
        public int? DispatcherId { get; set; }
        public Employee? Dispatcher { get; set; }

        public int? ShipperId { get; set; }
        public Employee? Shipper { get; set; }

        // Area
        [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn khu vực lấy hàng.")]
        public int PickupAreaId { get; set; }
        [ValidateNever]
        public Area PickupArea { get; set; } = null!;

        [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn khu vực giao hàng.")]
        public int DeliveryAreaId { get; set; }
        [ValidateNever]
        public Area DeliveryArea { get; set; } = null!;

        // Details
        [ValidateNever]
        [MaxLength(50)]
        public string TrackingCode { get; set; } = string.Empty;

        [Required(ErrorMessage = "Vui lòng nhập tên người nhận.")]
        [MaxLength(100, ErrorMessage = "Tên người nhận tối đa 100 ký tự.")]
        public string ReceiverName { get; set; } = string.Empty;   // Người nhận

        [Required(ErrorMessage = "Vui lòng nhập số điện thoại người nhận.")]
        [Phone(ErrorMessage = "Số điện thoại người nhận không hợp lệ.")]
        [MaxLength(20, ErrorMessage = "Số điện thoại tối đa 20 ký tự.")]
        public string ReceiverPhone { get; set; } = string.Empty;  // SĐT người nhận

        [Required(ErrorMessage = "Vui lòng nhập địa chỉ lấy hàng.")]
        [MaxLength(255, ErrorMessage = "Địa chỉ lấy hàng tối đa 255 ký tự.")]
        public string PickupAddress { get; set; } = string.Empty;

        [Required(ErrorMessage = "Vui lòng nhập địa chỉ giao hàng.")]
        [MaxLength(255, ErrorMessage = "Địa chỉ giao hàng tối đa 255 ký tự.")]
        public string DeliveryAddress { get; set; } = string.Empty;

        [Required(ErrorMessage = "Vui lòng nhập khoảng cách.")]
        [Column(TypeName = "decimal(18,2)")]
        [Range(0.01, 100000, ErrorMessage = "Khoảng cách phải lớn hơn 0 và không vượt quá 100.000 km.")]
        public decimal DistanceKm { get; set; } = 0;

        [Required(ErrorMessage = "Vui lòng nhập trọng lượng.")]
        [Column(TypeName = "decimal(18,2)")]
        [Range(0.01, 100000, ErrorMessage = "Trọng lượng phải lớn hơn 0 và không vượt quá 100.000 kg.")]
        public decimal WeightKg { get; set; } = 0;

        [Column(TypeName = "decimal(18,2)")]
        [Range(0, 1000000000, ErrorMessage = "Tổng tiền không được âm.")]
        public decimal TotalPrice { get; set; } = 0;

        //payment
        public PayerType Payer { get; set; } = PayerType.Sender;

        [MaxLength(30)]
        public string PaymentMethod { get; set; } = "COD"; // COD, Online

        public PaymentStatus PaymentStatus { get; set; } = PaymentStatus.Unpaid;

        [MaxLength(100)]
        public string? PaymentTransactionId { get; set; } = null;

        //kho
        public int? PickupWarehouseId { get; set; }
        [ValidateNever]
        public Warehouse? PickupWarehouse { get; set; }

        public int? DeliveryWarehouseId { get; set; }
        [ValidateNever]
        public Warehouse? DeliveryWarehouse { get; set; }

        public OrderStatus Status { get; set; } = OrderStatus.Pending;
        public DateTime CreatedAt { get; set; } = DateTime.Now;

        //ghi chú
        [MaxLength(500)]
        public string? FailureReason { get; set; }

        // [MỚI] Liên kết với Lô hàng
        public int? ShipmentBatchId { get; set; }
        public ShipmentBatch? ShipmentBatch { get; set; }

        [ConcurrencyCheck]
        public Guid ConcurrencyStamp { get; set; } = Guid.NewGuid();

        // Navigation
        public ICollection<OrderLog>? OrderLogs { get; set; }
    }
}
