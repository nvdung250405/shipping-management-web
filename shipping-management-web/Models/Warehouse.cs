using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace BTLWebVanChuyen.Models
{
    public class Warehouse
    {
        [Key]
        public int Id { get; set; }

        [Required(ErrorMessage = "Vui lòng nhập tên kho")]
        [MaxLength(100, ErrorMessage = "Tên kho tối đa 100 ký tự")]
        [Display(Name = "Tên kho hàng")]
        public string Name { get; set; } = string.Empty;

        [Required(ErrorMessage = "Vui lòng nhập địa chỉ kho")]
        [MaxLength(255, ErrorMessage = "Địa chỉ kho tối đa 255 ký tự")]
        [Display(Name = "Địa chỉ")]
        public string Address { get; set; } = string.Empty;

        // Liên kết với Khu vực
        [Display(Name = "Thuộc khu vực")]
        [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn khu vực")]
        public int AreaId { get; set; }

        [ForeignKey("AreaId")]
        public Area? Area { get; set; }
    }
}
