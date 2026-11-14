namespace BMSBT.ViewModels;

public class TwoMonthUnpaidReportViewModel
{
    public bool HasResults { get; set; }
    public string MonthOne { get; set; } = "";
    public string YearOne { get; set; } = "";
    public string MonthTwo { get; set; } = "";
    public string YearTwo { get; set; } = "";
    public string ScopeLabel { get; set; } = "";
    public bool UsedCurrentMonth { get; set; }
    public string? Project { get; set; }
    public List<string> ProjectOptions { get; set; } = new();
    public List<TwoMonthUnpaidRow> Rows { get; set; } = new();
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 50;
    public int TotalRecords { get; set; }
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalRecords / (double)PageSize);
}

public class TwoMonthUnpaidRow
{
    public string? BtNo { get; set; }
    public string? CustomerName { get; set; }
    public string? PlotNo { get; set; }
    public string? Block { get; set; }
    public int? Arrears { get; set; }
    public int? AmountInDueDate { get; set; }
    public int? AfterDueDate { get; set; }
    public string? BillingMonth { get; set; }
    public string? BillingYear { get; set; }
    public DateOnly? DueDate { get; set; }
    public string? BillStatus { get; set; }
    public string? MeterNo { get; set; }
    public int? Fine { get; set; }
}
