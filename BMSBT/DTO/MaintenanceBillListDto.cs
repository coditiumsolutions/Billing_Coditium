namespace BMSBT.DTO;

/// <summary>
/// Lightweight row for Maintenance All Bills / MBillsComparison grids.
/// </summary>
public class MaintenanceBillListDto
{
    public int Uid { get; set; }
    public string? Btno { get; set; }
    public string? HouseNo { get; set; }
    public string? CustomerName { get; set; }
    public string? Project { get; set; }
    public string? Block { get; set; }
    public string? BillingMonth { get; set; }
    public string? BillingYear { get; set; }
    public decimal? BillAmountInDueDate { get; set; }
    public decimal? BillAmountAfterDueDate { get; set; }
    public decimal? Arrears { get; set; }
    public decimal? PaidAmount { get; set; }
    public decimal? MaintCharges { get; set; }
    public string? PaymentStatus { get; set; }
}
