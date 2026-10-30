namespace BMSBT.ViewModels;

public class CustomerImportResultViewModel
{
    public string Title { get; set; } = "Import Customers";
    public string Mode { get; set; } = "M"; // M or E
    public int Inserted { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    public List<string> Messages { get; set; } = new();
}

public class MCustomerImportPreviewViewModel
{
    public string? FileName { get; set; }
    public int TotalRows { get; set; }
    public int ReadyCount { get; set; }
    public int SkipCount { get; set; }
    public int FailCount { get; set; }
    public List<MCustomerImportPreviewRow> Rows { get; set; } = new();
    public List<string> Messages { get; set; } = new();
}

public class MCustomerImportPreviewRow
{
    public int ExcelRow { get; set; }
    public string Status { get; set; } = "Ready"; // Ready / Skip / Fail
    public string? Message { get; set; }

    public string? SrNo { get; set; }
    public string? Block { get; set; }
    public string? CustomerName { get; set; }
    public string? PloNo { get; set; }
    public string? OccupancyStatus { get; set; }
    public string? Size { get; set; }
    public string? Sector { get; set; }
    public string? Category { get; set; }
    public string? BarCode { get; set; }
    public string? Project { get; set; }
    public string? MeterNo { get; set; }
    public string? BillsStartDate { get; set; }
    public string? PlazaFloor { get; set; }

    // Derived CustomersMaintenance fields
    public string? CustomerNo { get; set; }
    public string? BTNo { get; set; }
    public string? BTNoMaintenance { get; set; }
    public string? SubProject { get; set; }
    public string? TariffName { get; set; }
    public string? PlotType { get; set; }
}

public class ECustomerImportPreviewViewModel
{
    public string? FileName { get; set; }
    public int TotalRows { get; set; }
    public int ReadyCount { get; set; }
    public int SkipCount { get; set; }
    public int FailCount { get; set; }
    public List<ECustomerImportPreviewRow> Rows { get; set; } = new();
    public List<string> Messages { get; set; } = new();
}

public class ECustomerImportPreviewRow
{
    public int ExcelRow { get; set; }
    public string Status { get; set; } = "Ready"; // Ready / Skip / Fail
    public string? Message { get; set; }

    public string? SrNo { get; set; }
    public string? Block { get; set; }
    public string? CustomerName { get; set; }
    public string? PloNo { get; set; }
    public string? OccupancyStatus { get; set; }
    public string? Sector { get; set; }
    public string? Category { get; set; }
    public string? BarCode { get; set; }
    public string? MeterNo { get; set; }
    public string? MobileNo { get; set; }
    public string? CnicNo { get; set; }
    public string? InstalledOn { get; set; }
    public string? MeterType { get; set; }
    public string? FurtherTax { get; set; }
    public string? SalesTax { get; set; }
    public string? IncomeTax { get; set; }
    public string? ExtraTax { get; set; }
    public string? TariffType { get; set; }
    public string? Multi { get; set; }
    public string? Project { get; set; }
    public string? TariffName { get; set; }
    public string? Size { get; set; }
    public string? Ami { get; set; }

    // Derived CustomersDetail fields
    public string? CustomerNo { get; set; }
    public string? BTNo { get; set; }
    public string? SubProject { get; set; }
    public string? PlotType { get; set; }
}
