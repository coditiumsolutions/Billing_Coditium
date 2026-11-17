using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace BMSBT.Models;

[Table("FpaCharges")]
public class FpaCharge
{
    [Key]
    public int Id { get; set; }

    [Column("FPAMonth")]
    [Display(Name = "FPA Month")]
    public string? FpaMonth { get; set; }

    [Column("FPAYear")]
    [Display(Name = "FPA Year")]
    public string? FpaYear { get; set; }

    [Column("FPARate", TypeName = "decimal(18,4)")]
    [Display(Name = "FPA Rate")]
    public decimal? FpaRate { get; set; }

    public bool? Status { get; set; }

    [Column("BillingMonth")]
    [Display(Name = "Billing Month")]
    public string? BillingMonth { get; set; }

    [Column("BillingYear")]
    [Display(Name = "Billing Year")]
    public string? BillingYear { get; set; }

    [Column("FPAText")]
    [Display(Name = "FPA Text")]
    [StringLength(500)]
    public string? FpaText { get; set; }
}
