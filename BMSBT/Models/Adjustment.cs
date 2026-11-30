using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace BMSBT.Models
{
    [Table("Discount")]
    public class Adjustment
    {
        [Key]
        [Column("AdjustmentId")]
        public int AdjustmentId { get; set; }

        [Required]
        [StringLength(50)]
        public string BTNo { get; set; } = string.Empty;

        [Required]
        [StringLength(50)]
        public string BillingType { get; set; } = string.Empty;

        [Required]
        [StringLength(50)]
        [Column("DiscountName")]
        [Display(Name = "Discount Name")]
        public string DiscountName { get; set; } = string.Empty;

        [Column("DiscountAmount")]
        [Display(Name = "Discount Amount")]
        public int? DiscountAmount { get; set; }

        [Required]
        [StringLength(50)]
        [Column("DiscountType")]
        [Display(Name = "Discount Type")]
        public string DiscountType { get; set; } = string.Empty;

        [StringLength(50)]
        [Display(Name = "Frequency")]
        public string? Frequency { get; set; }

        [Column("BillAmount")]
        [Display(Name = "Bill Amount")]
        public int? BillAmount { get; set; }

        [Required]
        [Column("DiscountTax")]
        [Display(Name = "Discount Tax")]
        public int DiscountTax { get; set; }

        [StringLength(100)]
        [Column("DiscountTitle")]
        [Display(Name = "Discount Title")]
        public string? DiscountTitle { get; set; }

        [Column("Taxamount")]
        public int? Taxamount { get; set; }

        [StringLength(150)]
        public string? CustomerName { get; set; }

        [StringLength(255)]
        public string? Address { get; set; }

        [DataType(DataType.Date)]
        [Display(Name = "Discount Start Date")]
        public DateTime? DiscountStartDate { get; set; }

        [DataType(DataType.Date)]
        [Display(Name = "Discount End Date")]
        public DateTime? DiscountEndDate { get; set; }

        /// <summary>UI-only: Start Month name (e.g. September). Maps to DiscountStartDate.</summary>
        [NotMapped]
        [Display(Name = "Start Month")]
        public string? StartMonth { get; set; }

        /// <summary>UI-only: Start Year. Maps to DiscountStartDate.</summary>
        [NotMapped]
        [Display(Name = "Start Year")]
        public int? StartYear { get; set; }

        /// <summary>UI-only: End Month name. Maps to DiscountEndDate.</summary>
        [NotMapped]
        [Display(Name = "End Month")]
        public string? EndMonth { get; set; }

        /// <summary>UI-only: End Year. Maps to DiscountEndDate.</summary>
        [NotMapped]
        [Display(Name = "End Year")]
        public int? EndYear { get; set; }

        [StringLength(100)]
        [Display(Name = "Discount Entered By")]
        public string? DiscountEnteredBy { get; set; }

        [StringLength(100)]
        [Display(Name = "Discount Approved By")]
        public string? DiscountApprovedBy { get; set; }

        [DataType(DataType.Date)]
        [Display(Name = "Discount Approved Date")]
        public DateTime? DiscountApprovedDate { get; set; }

        [DataType(DataType.Date)]
        [Display(Name = "Discount Entered Date")]
        public DateTime? DiscountEnteredDate { get; set; }
    }
}
