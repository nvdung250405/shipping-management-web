using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace BTLWebVanChuyen.Models
{
    public class Area
    {
        public int AreaId { get; set; }

        [Required(ErrorMessage = "Vui lòng nhập tên khu vực.")]
        [MaxLength(100, ErrorMessage = "Tên khu vực tối đa 100 ký tự.")]
        public string AreaName { get; set; } = string.Empty;

        [ValidateNever]
        [MaxLength(20, ErrorMessage = "Mã khu vực tối đa 20 ký tự.")]
        public string AreaCode { get; set; } = string.Empty;

        public bool IsActive { get; set; } = true;

        // Orders pickup/delivery
        public ICollection<Order>? PickupOrders { get; set; }
        public ICollection<Order>? DeliveryOrders { get; set; }

        //kho
        public ICollection<Warehouse>? Warehouses { get; set; }

        // Price
        public ICollection<PriceTable>? PriceTables { get; set; }
    }
}
