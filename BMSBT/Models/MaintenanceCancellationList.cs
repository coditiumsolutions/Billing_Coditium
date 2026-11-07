using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace BMSBT.Models;

/// <summary>
/// Active rows exclude the BTNo from maintenance bill generation and billable reporting.
/// Soft-deactivate (IsActive=false) to restore billing without deleting history.
/// </summary>
[Table("MaintenanceCancellationList")]
public class MaintenanceCancellationList
{
    [Key]
    public int Uid { get; set; }

    [Required]
    [StringLength(50)]
    public string BTNo { get; set; } = string.Empty;

    [StringLength(50)]
    public string? BTNoMaintenance { get; set; }

    [StringLength(50)]
    public string? CustomerNo { get; set; }

    [StringLength(150)]
    public string? CustomerName { get; set; }

    [StringLength(50)]
    public string? Project { get; set; }

    [StringLength(100)]
    public string? Block { get; set; }

    [StringLength(100)]
    public string? Sector { get; set; }

    [StringLength(100)]
    public string? PloNo { get; set; }

    [StringLength(200)]
    public string? Reason { get; set; }

    public DateTime CancelledAt { get; set; }

    [StringLength(100)]
    public string? CancelledBy { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime? ReactivatedAt { get; set; }

    [StringLength(100)]
    public string? ReactivatedBy { get; set; }

    public string? History { get; set; }
}
