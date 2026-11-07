using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace BMSBT.Models;

/// <summary>
/// Archived copy of a cancelled maintenance bill (table: MaintenanceBillsArchived).
/// Live <see cref="MaintenanceBill"/> / <see cref="MBillComparison"/> rows are removed on cancel.
/// </summary>
[Table("MaintenanceBillsArchived")]
public class MaintenanceBillArchived
{
    [Key]
    public int Uid { get; set; }

    /// <summary>Original Uid from MaintenanceBills (or MBill_Comparison when only comparison existed).</summary>
    public int? OriginalUid { get; set; }

    /// <summary>MaintenanceBills or MBill_Comparison.</summary>
    [StringLength(40)]
    public string? SourceTable { get; set; }

    public DateTime CancelledAt { get; set; }

    [StringLength(100)]
    public string? CancelledBy { get; set; }

    [StringLength(500)]
    public string? CancelReason { get; set; }

    public string? InvoiceNo { get; set; }

    public string? CustomerNo { get; set; }

    public string? CustomerName { get; set; }

    public string? PlotStatus { get; set; }

    public string? MeterNo { get; set; }

    public string? Btno { get; set; }

    public string? BillingMonth { get; set; }

    public string? BillingYear { get; set; }

    public DateOnly? BillingDate { get; set; }

    public DateOnly? DueDate { get; set; }

    public DateOnly? IssueDate { get; set; }

    public DateOnly? ValidDate { get; set; }

    public string? PaymentStatus { get; set; }

    public DateOnly? PaymentDate { get; set; }

    public int? PaidAmount { get; set; }

    public int? AdvanceAmount { get; set; }

    public string? PaymentMethod { get; set; }

    public string? BankDetail { get; set; }

    public DateTime? LastUpdated { get; set; }

    public int? TaxAmount { get; set; }

    public int? BillAmountInDueDate { get; set; }

    public int? BillSurcharge { get; set; }

    public int? BillAmountAfterDueDate { get; set; }

    public int? Arrears { get; set; }

    public int? MaintCharges { get; set; }

    public int? Fine { get; set; }

    [StringLength(100)]
    public string? FineDept { get; set; }

    public int? OtherCharges { get; set; }

    public int? WaterCharges { get; set; }

    public string? History { get; set; }
}
