namespace BMSBT.ViewModels;

public class FineImportResultViewModel
{
    public int Inserted { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    public List<string> Messages { get; set; } = new();
    public List<int> InsertedExcelRows { get; set; } = new();
    public List<int> AlreadyUploadedExcelRows { get; set; } = new();
    public List<int> NoMatchExcelRows { get; set; } = new();
}

public class FineImportPreviewViewModel
{
    public string? FileName { get; set; }
    public int TotalRows { get; set; }
    public int ReadyCount { get; set; }
    public int SkipCount { get; set; }
    public int FailCount { get; set; }
    public int NoMatchCount { get; set; }
    public List<FineImportPreviewRow> Rows { get; set; } = new();
    public List<string> Messages { get; set; } = new();

    public int WillUploadCount => ReadyCount;
    public int WillNotUploadCount => SkipCount + NoMatchCount + FailCount;

    public List<int> ReadyExcelRows =>
        Rows.Where(r => r.Status == "Ready").Select(r => r.ExcelRow).ToList();

    public List<int> AlreadyUploadedExcelRows =>
        Rows.Where(r => r.Status == "Skip").Select(r => r.ExcelRow).ToList();

    public List<int> NoMatchExcelRows =>
        Rows.Where(r => r.Status == "NoMatch").Select(r => r.ExcelRow).ToList();

    public List<int> FailedExcelRows =>
        Rows.Where(r => r.Status == "Fail").Select(r => r.ExcelRow).ToList();

    public List<int> WillNotUploadExcelRows =>
        Rows.Where(r => r.Status != "Ready").Select(r => r.ExcelRow).ToList();

    public List<FineImportIssueGroup> IssueGroups =>
        Rows.Where(r => r.Status != "Ready")
            .GroupBy(r => string.IsNullOrWhiteSpace(r.Message) ? r.Status : r.Message!.Trim(),
                StringComparer.OrdinalIgnoreCase)
            .Select(g => new FineImportIssueGroup
            {
                Issue = g.Key,
                Count = g.Count(),
                ExcelRows = g.Select(x => x.ExcelRow).OrderBy(x => x).ToList()
            })
            .OrderByDescending(g => g.Count)
            .ToList();
}

public class FineImportIssueGroup
{
    public string Issue { get; set; } = "";
    public int Count { get; set; }
    public List<int> ExcelRows { get; set; } = new();
}

public class FineImportPreviewRow
{
    public int ExcelRow { get; set; }
    /// <summary>Ready / Skip (already uploaded) / NoMatch (customer missing) / Fail</summary>
    public string Status { get; set; } = "Ready";
    public string? Message { get; set; }

    public string? SrNo { get; set; }
    public string? HouseNo { get; set; }
    public string? BTNo { get; set; }
    public string? ProjectName { get; set; }
    public string? CustomerName { get; set; }
    public string? Block { get; set; }
    public string? Sector { get; set; }
    public string? FineMonth { get; set; }
    public int FineYear { get; set; }
    public DateTime DateFine { get; set; }
    public string? Department { get; set; }
    public string? FineType { get; set; }
    public string? FineCategory { get; set; }
    public string? FineService { get; set; }
    public int FineAmount { get; set; }
    public int WaivedAmount { get; set; }
    public int AdjustmentAmount { get; set; }
    public int FineToCharge { get; set; }
    public string? Comments { get; set; }
}
