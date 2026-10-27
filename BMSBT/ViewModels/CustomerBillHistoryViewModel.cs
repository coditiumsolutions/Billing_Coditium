namespace BMSBT.ViewModels;

public class CustomerBillHistoryViewModel
{
    /// <summary>"E" for electricity, "M" for maintenance.</summary>
    public string Mode { get; set; } = "E";

    public string Title { get; set; } = "";
    public string? BtNo { get; set; }
    public bool Searched { get; set; }
    public string? Message { get; set; }
    public bool IsError { get; set; }

    public string? CustomerName { get; set; }
    public string? CustomerNo { get; set; }
    public string? Project { get; set; }
    public string? Sector { get; set; }
    public string? Block { get; set; }

    public List<CustomerBillHistoryRow> Bills { get; set; } = new();
}

public class CustomerBillHistoryRow
{
    public int Uid { get; set; }
    public string? InvoiceNo { get; set; }
    public string? BillingMonth { get; set; }
    public string? BillingYear { get; set; }
    public string? PaymentStatus { get; set; }
    public decimal AmountInDue { get; set; }
    public decimal AmountPaid { get; set; }
    public decimal Surcharge { get; set; }
    public DateOnly? DueDate { get; set; }
    public DateOnly? PaymentDate { get; set; }
    public DateOnly? IssueDate { get; set; }
}
