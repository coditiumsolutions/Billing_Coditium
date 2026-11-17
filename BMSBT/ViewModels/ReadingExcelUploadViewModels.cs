namespace BMSBT.ViewModels;

public class ReadingExcelPreviewViewModel
{
    public string? FileName { get; set; }
    public int TotalRows { get; set; }
    public int ReadyCount { get; set; }
    public int SkipCount { get; set; }
    public int FailCount { get; set; }
    public List<ReadingExcelPreviewRow> Rows { get; set; } = new();
    public List<string> Messages { get; set; } = new();
}

public class ReadingExcelPreviewRow
{
    public int ExcelRow { get; set; }
    public string Status { get; set; } = "Ready"; // Ready / Skip / Fail
    public string? Message { get; set; }

    public string? Btno { get; set; }
    public string? Month { get; set; }
    public string? Year { get; set; }
    public int? Previous1 { get; set; }
    public int? Present1 { get; set; }
    public int? Previous2 { get; set; }
    public int? Present2 { get; set; }
    public int? Previous3 { get; set; }
    public int? Present3 { get; set; }
    public decimal? MdiReading { get; set; }
}

public class ReadingExcelUploadResultViewModel
{
    public int Applied { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    public List<string> Messages { get; set; } = new();
}
