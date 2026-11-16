namespace BMSBT.ViewModels;

public class ExcelPaymentPreviewViewModel
{
    public string? FileName { get; set; }
    public int TotalRows { get; set; }
    public int ReadyCount { get; set; }
    public int SkipCount { get; set; }
    public int FailCount { get; set; }
    public List<ExcelPaymentPreviewRow> Rows { get; set; } = new();
    public List<string> Messages { get; set; } = new();
}

public class ExcelPaymentPreviewRow
{
    public int ExcelRow { get; set; }
    public string Status { get; set; } = "Ready"; // Ready / Skip / Fail
    public string? Message { get; set; }

    public string? SrNo { get; set; }
    public string? Btno { get; set; }
    /// <summary>Raw Excel value, e.g. October 2026.</summary>
    public string? ExcelBillingMonth { get; set; }
    public string? BillingMonth { get; set; }
    public string? BillingYear { get; set; }
    public DateTime? PaidOn { get; set; }
    public string? PaymentMethod { get; set; }
    public string? PreviousStatus { get; set; }
    /// <summary>Column G — status to apply (PaymentStatus).</summary>
    public string? CurrentStatus { get; set; }
    public string? AccountDept { get; set; }

    /// <summary>Status currently on the matched bill in DB.</summary>
    public string? DbPaymentStatus { get; set; }
    public int? AmountInDue { get; set; }
    public int? AmountAfterDue { get; set; }
    public string? BillSource { get; set; }
    public int? BillUid { get; set; }
}

public class ExcelPaymentResultViewModel
{
    public int Applied { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    public List<string> Messages { get; set; } = new();
}
