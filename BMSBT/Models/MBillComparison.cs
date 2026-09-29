using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace BMSBT.Models;

/// <summary>
/// Comparison / generation-status copy of maintenance bills (table: MBill_Comparison).
/// Used to decide Generated vs Not Generated on MaintenanceNew/GenerateBill.
/// </summary>
[Table("MBill_Comparison")]
public partial class MBillComparison
{
    [Key]
    [Column("uid")]
    public int Uid { get; set; }

    public string? InvoiceNo { get; set; }

    public string? CustomerNo { get; set; }

    public string? CustomerName { get; set; }

    public string? PlotStatus { get; set; }

    public string? MeterNo { get; set; }

    [Column("BTNo")]
    public string? Btno { get; set; }

    public string? BillingMonth { get; set; }

    public string? BillingYear { get; set; }

    public DateOnly? BillingDate { get; set; }

    public DateOnly? DueDate { get; set; }

    public DateOnly? IssueDate { get; set; }

    public DateOnly? ValidDate { get; set; }

    public string? PaymentStatus { get; set; }

    public DateOnly? PaymentDate { get; set; }

    public string? PaymentMethod { get; set; }

    public string? BankDetail { get; set; }

    public DateTime? LastUpdated { get; set; }

    public decimal? MaintCharges { get; set; }

    public int? BillAmountInDueDate { get; set; }

    public int? BillSurcharge { get; set; }

    public int? BillAmountAfterDueDate { get; set; }

    public decimal? Arrears { get; set; }

    public string? History { get; set; }

    public int? TaxAmount { get; set; }

    public int? Fine { get; set; }

    public int? OtherCharges { get; set; }

    public int? WaterCharges { get; set; }

    public string? FineDept { get; set; }

    /// <summary>Amount actually paid (DB column: PaidAmount).</summary>
    public int? PaidAmount { get; set; }

    /// <summary>Advance / overpayment amount (DB column: AdvanceAmount).</summary>
    public int? AdvanceAmount { get; set; }
}
