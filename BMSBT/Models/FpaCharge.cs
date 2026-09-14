using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace BMSBT.Models;

[Table("FpaCharges")]
public class FpaCharge
{
    [Key]
    public int Id { get; set; }

    [Column("FPAMonth")]
    public string? FpaMonth { get; set; }

    [Column("FPAYear")]
    public string? FpaYear { get; set; }

    [Column("FPARate", TypeName = "decimal(18,4)")]
    public decimal? FpaRate { get; set; }

    public bool? Status { get; set; }
}
