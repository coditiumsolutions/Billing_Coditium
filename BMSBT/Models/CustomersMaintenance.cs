using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace BMSBT.Models
{
    public class CustomersMaintenance
    {
        [Key]
        public int Uid { get; set; }

        [Required]
        [StringLength(20)]
        public string CustomerNo { get; set; }

        [StringLength(20)]
        public string? BTNo { get; set; }

        [StringLength(70)]
        public string? CustomerName { get; set; }

        [StringLength(50)]
        public string? GeneratedMonthYear { get; set; }

        [StringLength(50)]
        public string? LocationSeqNo { get; set; }

        [StringLength(50)]
        public string? CNICNo { get; set; }

        [StringLength(70)]
        public string? FatherName { get; set; }

        [StringLength(20)]
        public string? InstalledOn { get; set; }

        [StringLength(50)]
        public string? MobileNo { get; set; }

        [StringLength(50)]
        public string? TelephoneNo { get; set; }

        [StringLength(50)]
        public string? MeterType { get; set; }

        [StringLength(50)]
        public string? NTNNumber { get; set; }

        [StringLength(50)]
        public string? City { get; set; }

        [Required]
        [StringLength(50)]
        public string Project { get; set; }

        [Required]
        [StringLength(50)]
        public string SubProject { get; set; }

        [Required]
        [StringLength(50)]
        public string TariffName { get; set; }

        [StringLength(50)]
        public string? BankNo { get; set; }

        [StringLength(30)]
        public string? BTNoMaintenance { get; set; }

        [Required]
        [StringLength(100)]
        public string Category { get; set; }

        [Required]
        [StringLength(100)]
        public string Block { get; set; }

        /// <summary>DB column PlotStatus (formerly PlotType).</summary>
        [Display(Name = "Plot Status")]
        [StringLength(50)]
        public string? PlotStatus { get; set; }

        [StringLength(50)]
        public string? Size { get; set; }

        [Required]
        [StringLength(100)]
        public string Sector { get; set; }

        [Required]
        [StringLength(100)]
        public string PloNo { get; set; }

        public string? BillStatusMaint { get; set; }

        public string? BillStatus { get; set; }

        public string? History { get; set; }

        [StringLength(50)]
        public string? BillGenerationStatus { get; set; }

        [StringLength(50)]
        public string? MeterNo { get; set; }

        [StringLength(50)]
        public string? PlazaFloor { get; set; }

        [Display(Name = "Temporary Comments")]
        public string? TemporaryComments { get; set; }

        [Display(Name = "Important Comments")]
        public string? ImportantComments { get; set; }

        /// <summary>
        /// One-time opening arrears applied only when generating for PreviousArrearsMonth/Year.
        /// </summary>
        [Display(Name = "Previous Arrears")]
        [Column(TypeName = "decimal(18, 2)")]
        public decimal? PreviousArrears { get; set; }

        [Display(Name = "Previous Arrears Month")]
        [StringLength(50)]
        public string? PreviousArrearsMonth { get; set; }

        [Display(Name = "Previous Arrears Year")]
        [StringLength(10)]
        public string? PreviousArrearsYear { get; set; }

        /// <summary>True after opening arrears were consumed by a successful bill generate.</summary>
        [Display(Name = "Previous Arrears Applied")]
        public bool PreviousArrearsApplied { get; set; }
    }


}

