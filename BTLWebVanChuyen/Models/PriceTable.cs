using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace BTLWebVanChuyen.Models
{
    public class PriceTable
    {
        public int Id { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn khu vực.")]
        public int AreaId { get; set; }

        [ValidateNever]
        public Area? Area { get; set; }

        [Column(TypeName = "decimal(18, 2)")]
        [Range(0, 100000000, ErrorMessage = "Giá cơ bản không được âm.")]
        public decimal BasePrice { get; set; }

        [Column(TypeName = "decimal(18, 2)")]
        [Range(0, 100000000, ErrorMessage = "Giá mỗi km không được âm.")]
        public decimal PricePerKm { get; set; }

        [Column(TypeName = "decimal(18, 2)")]
        [Range(0, 100000000, ErrorMessage = "Giá theo kg không được âm.")]
        public decimal WeightPrice { get; set; }

        [ConcurrencyCheck]
        public Guid ConcurrencyStamp { get; set; } = Guid.NewGuid();
    }
}
