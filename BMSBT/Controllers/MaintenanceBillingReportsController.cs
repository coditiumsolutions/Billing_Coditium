using BMSBT.Models;
using BMSBT.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OfficeOpenXml;
using OfficeOpenXml.Style;

namespace BMSBT.Controllers;

/// <summary>
/// Maintenance billing reports hub (Summary, Collections, Recovery, Customers, Billing, Users).
/// </summary>
public class MaintenanceBillingReportsController : Controller
{
    private readonly BmsbtContext _dbContext;

    private static readonly string[] MonthNames =
    {
        "January", "February", "March", "April", "May", "June",
        "July", "August", "September", "October", "November", "December"
    };

    private static readonly string[] ProjectOptionsFixed = { "Mohlanwal", "Orchards" };

    private static readonly string[] BillingYearOptionsFixed =
    {
        "2026", "2025", "2024", "2023", "2022"
    };

    public MaintenanceBillingReportsController(BmsbtContext context)
    {
        _dbContext = context;
    }

    public override void OnActionExecuting(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context)
    {
        ViewBag.UserName = HttpContext.Session.GetString("UserName");
        ViewBag.LoginTime = HttpContext.Session.GetString("LoginTime");
        base.OnActionExecuting(context);
    }

    public IActionResult Index() => RedirectToAction(nameof(Summary));

    public IActionResult Summary(string? billingYear, string? billingMonth, string? project, bool load = false)
    {
        ViewBag.ActiveReport = "Summary";
        if (!load)
            return View(CreateFilterShell(billingYear, billingMonth, project));

        // Summary UI only needs customer + status counts (skip amount aggregates).
        return View(BuildSummaryReport(billingYear, billingMonth, project, includeAmounts: false));
    }

    public IActionResult Collections(string? billingYear, string? billingMonth, string? project, bool load = false)
    {
        ViewBag.ActiveReport = "Collections";
        return View(ResolveReport(billingYear, billingMonth, project, load, PopulateCollectionCharts));
    }

    public IActionResult Recovery(string? billingYear, string? billingMonth, string? project, bool load = false)
    {
        ViewBag.ActiveReport = "Recovery";
        return View(ResolveReport(billingYear, billingMonth, project, load, PopulateRecoveryCharts));
    }

    public IActionResult Customers(string? billingYear, string? billingMonth, string? project, bool load = false)
    {
        ViewBag.ActiveReport = "Customers";
        return View(ResolveReport(billingYear, billingMonth, project, load, (vm, _, _, _) => PopulateCustomerCharts(vm)));
    }

    public IActionResult Billing(string? billingYear, string? billingMonth, string? project, bool load = false)
    {
        ViewBag.ActiveReport = "Billing";
        return View(ResolveReport(billingYear, billingMonth, project, load, PopulateBillingCharts));
    }

    public IActionResult Users(string? billingYear, string? billingMonth, string? project, bool load = false)
    {
        ViewBag.ActiveReport = "Users";
        return View(ResolveReport(billingYear, billingMonth, project, load, (vm, _, _, _) => PopulateUserCharts(vm)));
    }

    /// <summary>
    /// Customers unpaid for the last two billing months.
    /// If the current calendar month has generated bills, use current + previous month;
    /// otherwise use previous + the month before that.
    /// Loads only when load=true (Load Report button).
    /// </summary>
    public IActionResult TwoMonth(string? project, bool load = false, int page = 1)
    {
        ViewBag.ActiveReport = "TwoMonth";
        if (!load)
            return View(CreateTwoMonthShell(project));

        return View(BuildTwoMonthUnpaidReport(project, page));
    }

    [HttpGet]
    public IActionResult ExportTwoMonthExcel(string? project)
    {
        var (monthOne, yearOne, monthTwo, yearTwo, _) = ResolveTwoMonthWindow();
        var projectNormalized = NormalizeProject(project);
        var rows = BuildTwoMonthUnpaidRows(projectNormalized, monthOne, yearOne, monthTwo, yearTwo);

        ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
        using var package = new ExcelPackage();
        var worksheet = package.Workbook.Worksheets.Add("Two Month Unpaid");

        var headers = new[]
        {
            "BT No", "Customer Name", "Plot No", "Block", "Arrears",
            "Amount In Due Date", "After Due Date", "Billing Month",
            "Due Date", "Bill Status", "Meter No", "Fine"
        };

        for (var col = 0; col < headers.Length; col++)
        {
            worksheet.Cells[1, col + 1].Value = headers[col];
            worksheet.Cells[1, col + 1].Style.Font.Bold = true;
            worksheet.Cells[1, col + 1].Style.Fill.PatternType = ExcelFillStyle.Solid;
            worksheet.Cells[1, col + 1].Style.Fill.BackgroundColor.SetColor(System.Drawing.Color.LightGray);
        }

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var excelRow = i + 2;
            worksheet.Cells[excelRow, 1].Value = row.BtNo ?? "";
            worksheet.Cells[excelRow, 2].Value = row.CustomerName ?? "";
            worksheet.Cells[excelRow, 3].Value = row.PlotNo ?? "";
            worksheet.Cells[excelRow, 4].Value = row.Block ?? "";
            worksheet.Cells[excelRow, 5].Value = row.Arrears;
            worksheet.Cells[excelRow, 6].Value = row.AmountInDueDate;
            worksheet.Cells[excelRow, 7].Value = row.AfterDueDate;
            worksheet.Cells[excelRow, 8].Value = string.IsNullOrWhiteSpace(row.BillingYear)
                ? (row.BillingMonth ?? "")
                : $"{row.BillingMonth} {row.BillingYear}";
            worksheet.Cells[excelRow, 9].Value = row.DueDate?.ToString("dd-MMM-yyyy") ?? "";
            worksheet.Cells[excelRow, 10].Value = row.BillStatus ?? "";
            worksheet.Cells[excelRow, 11].Value = row.MeterNo ?? "";
            worksheet.Cells[excelRow, 12].Value = row.Fine;
        }

        if (worksheet.Dimension != null)
            worksheet.Cells[worksheet.Dimension.Address].AutoFitColumns();

        var projectPart = string.IsNullOrWhiteSpace(projectNormalized) ? "All" : projectNormalized;
        var fileName = $"TwoMonthUnpaid_{projectPart}_{monthOne}{yearOne}_{monthTwo}{yearTwo}_{DateTime.Now:yyyyMMddHHmmss}.xlsx";

        return File(
            package.GetAsByteArray(),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            fileName);
    }

    private TwoMonthUnpaidReportViewModel CreateTwoMonthShell(string? project)
    {
        return new TwoMonthUnpaidReportViewModel
        {
            HasResults = false,
            Project = NormalizeProject(project),
            ProjectOptions = ProjectOptionsFixed.ToList(),
            ScopeLabel = "Select filters and click Load Report"
        };
    }

    private TwoMonthUnpaidReportViewModel BuildTwoMonthUnpaidReport(string? project, int page = 1)
    {
        const int pageSize = 50;
        if (page < 1) page = 1;

        var projectNormalized = NormalizeProject(project);
        var (monthOne, yearOne, monthTwo, yearTwo, usedCurrent) = ResolveTwoMonthWindow();

        var unpaidBtNosQuery = BuildUnpaidBothMonthsBtNoQuery(projectNormalized, monthOne, yearOne, monthTwo, yearTwo);
        var totalRecords = unpaidBtNosQuery.Count();
        var totalPages = totalRecords == 0 ? 0 : (int)Math.Ceiling(totalRecords / (double)pageSize);
        if (totalPages > 0 && page > totalPages)
            page = totalPages;

        var pageBtNos = unpaidBtNosQuery
            .OrderBy(bt => bt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        var rows = pageBtNos.Count == 0
            ? new List<TwoMonthUnpaidRow>()
            : BuildTwoMonthUnpaidRowsForBtNos(pageBtNos, monthOne, yearOne, monthTwo, yearTwo);

        var scopeLabel = $"2 Months Unpaid Billing Report for {monthOne} {yearOne} and {monthTwo} {yearTwo}";

        return new TwoMonthUnpaidReportViewModel
        {
            HasResults = true,
            MonthOne = monthOne,
            YearOne = yearOne,
            MonthTwo = monthTwo,
            YearTwo = yearTwo,
            UsedCurrentMonth = usedCurrent,
            Project = projectNormalized,
            ProjectOptions = ProjectOptionsFixed.ToList(),
            ScopeLabel = scopeLabel,
            Rows = rows,
            Page = page,
            PageSize = pageSize,
            TotalRecords = totalRecords
        };
    }

    private List<TwoMonthUnpaidRow> BuildTwoMonthUnpaidRows(
        string? projectNormalized, string monthOne, string yearOne, string monthTwo, string yearTwo)
    {
        var unpaidBtNos = BuildUnpaidBothMonthsBtNoQuery(projectNormalized, monthOne, yearOne, monthTwo, yearTwo)
            .OrderBy(bt => bt)
            .ToList();

        if (unpaidBtNos.Count == 0)
            return new List<TwoMonthUnpaidRow>();

        return BuildTwoMonthUnpaidRowsForBtNos(unpaidBtNos, monthOne, yearOne, monthTwo, yearTwo);
    }

    private IQueryable<string> BuildUnpaidBothMonthsBtNoQuery(
        string? projectNormalized, string monthOne, string yearOne, string monthTwo, string yearTwo)
    {
        var monthOneBtNos = BuildUnpaidBillsByMonthQuery(yearOne, monthOne, projectNormalized)
            .Select(b => b.Btno!)
            .Distinct();

        var monthTwoBtNos = BuildUnpaidBillsByMonthQuery(yearTwo, monthTwo, projectNormalized)
            .Select(b => b.Btno!)
            .Distinct();

        return monthOneBtNos.Intersect(monthTwoBtNos);
    }

    private List<TwoMonthUnpaidRow> BuildTwoMonthUnpaidRowsForBtNos(
        List<string> btNos, string monthOne, string yearOne, string monthTwo, string yearTwo)
    {
        // monthOne/yearOne = latest month (e.g. October); monthTwo/yearTwo = prior month (e.g. September).
        var bills = _dbContext.MaintenanceBills.AsNoTracking()
            .Where(b =>
                b.Btno != null
                && btNos.Contains(b.Btno)
                && ((b.BillingMonth == monthOne && b.BillingYear == yearOne)
                    || (b.BillingMonth == monthTwo && b.BillingYear == yearTwo)))
            .Select(b => new
            {
                b.Btno,
                b.CustomerName,
                b.MeterNo,
                b.Arrears,
                b.BillAmountInDueDate,
                b.BillAmountAfterDueDate,
                b.BillingMonth,
                b.BillingYear,
                b.DueDate,
                b.PaymentStatus,
                b.Fine,
                b.Uid
            })
            .ToList();

        // Prefer one bill per BTNo + month/year (highest Uid if duplicates).
        var billByKey = bills
            .GroupBy(b => $"{b.Btno}|{b.BillingMonth}|{b.BillingYear}", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(x => x.Uid).First(),
                StringComparer.OrdinalIgnoreCase);

        var customers = _dbContext.CustomersMaintenance.AsNoTracking()
            .Where(c =>
                (c.BTNo != null && btNos.Contains(c.BTNo)) ||
                (c.BTNoMaintenance != null && btNos.Contains(c.BTNoMaintenance)))
            .Select(c => new { c.BTNo, c.BTNoMaintenance, c.CustomerName, c.PloNo, c.Block })
            .ToList();

        var customerByBt = new Dictionary<string, (string? Name, string? Plot, string? Block)>(
            StringComparer.OrdinalIgnoreCase);
        foreach (var c in customers)
        {
            void Map(string? key)
            {
                if (string.IsNullOrWhiteSpace(key)) return;
                var k = key.Trim();
                if (!customerByBt.ContainsKey(k))
                    customerByBt[k] = (c.CustomerName, c.PloNo, c.Block);
            }

            Map(c.BTNo);
            Map(c.BTNoMaintenance);
        }

        var rows = new List<TwoMonthUnpaidRow>(btNos.Count);
        foreach (var bt in btNos.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            customerByBt.TryGetValue(bt, out var cust);

            var latestKey = $"{bt}|{monthOne}|{yearOne}";
            var priorKey = $"{bt}|{monthTwo}|{yearTwo}";
            if (!billByKey.TryGetValue(latestKey, out var latestBill))
                continue;

            billByKey.TryGetValue(priorKey, out var priorBill);
            // Prior unpaid month amount is shown in Arrears (e.g. September unpaid → October Arrears).
            var priorUnpaidAmount = priorBill?.BillAmountInDueDate;

            rows.Add(new TwoMonthUnpaidRow
            {
                BtNo = bt,
                CustomerName = !string.IsNullOrWhiteSpace(cust.Name) ? cust.Name : latestBill.CustomerName,
                PlotNo = cust.Plot,
                Block = cust.Block,
                Arrears = priorUnpaidAmount ?? latestBill.Arrears,
                AmountInDueDate = latestBill.BillAmountInDueDate,
                AfterDueDate = latestBill.BillAmountAfterDueDate,
                BillingMonth = latestBill.BillingMonth,
                BillingYear = latestBill.BillingYear,
                DueDate = latestBill.DueDate,
                BillStatus = string.IsNullOrWhiteSpace(latestBill.PaymentStatus) ? "Unpaid" : latestBill.PaymentStatus,
                MeterNo = latestBill.MeterNo,
                Fine = latestBill.Fine
            });
        }

        return rows;
    }

    /// <summary>
    /// Unpaid bills for one billing month/year, filtered in SQL.
    /// </summary>
    private IQueryable<MaintenanceBill> BuildUnpaidBillsByMonthQuery(
        string year, string month, string? projectNormalized)
    {
        var bills = _dbContext.MaintenanceBills.AsNoTracking()
            .Where(b =>
                b.BillingYear == year
                && b.BillingMonth == month
                && b.Btno != null
                && b.Btno != ""
                && (b.PaymentStatus == null
                    || b.PaymentStatus == ""
                    || (b.PaymentStatus.ToLower() != "paid"
                        && b.PaymentStatus.ToLower() != "paid with surcharge"
                        && b.PaymentStatus.ToLower() != "paidwithsurcharge"
                        && b.PaymentStatus.ToLower() != "partially paid"
                        && b.PaymentStatus.ToLower() != "paritally paid")));

        if (!string.IsNullOrEmpty(projectNormalized))
        {
            bills =
                from b in bills
                join c in _dbContext.CustomersMaintenance.AsNoTracking()
                    on b.Btno equals c.BTNo
                where c.Project == projectNormalized
                select b;
        }

        return bills;
    }

    private (string MonthOne, string YearOne, string MonthTwo, string YearTwo, bool UsedCurrent) ResolveTwoMonthWindow()
    {
        var now = DateTime.Now;
        var currentMonth = MonthNames[now.Month - 1];
        var currentYear = now.Year.ToString();

        var currentMonthHasBills = _dbContext.MaintenanceBills.AsNoTracking()
            .Any(b => b.BillingYear == currentYear && b.BillingMonth == currentMonth);

        if (currentMonthHasBills)
        {
            var (prevMonth, prevYear) = AddMonths(currentMonth, currentYear, -1);
            return (currentMonth, currentYear, prevMonth, prevYear, true);
        }

        var (monthOne, yearOne) = AddMonths(currentMonth, currentYear, -1);
        var (monthTwo, yearTwo) = AddMonths(currentMonth, currentYear, -2);
        return (monthOne, yearOne, monthTwo, yearTwo, false);
    }

    private static (string Month, string Year) AddMonths(string monthName, string year, int offset)
    {
        var monthIndex = Array.FindIndex(MonthNames, m =>
            string.Equals(m, monthName, StringComparison.OrdinalIgnoreCase));
        if (monthIndex < 0)
            monthIndex = DateTime.Now.Month - 1;

        if (!int.TryParse(year, out var yearNum))
            yearNum = DateTime.Now.Year;

        var dt = new DateTime(yearNum, monthIndex + 1, 1).AddMonths(offset);
        return (MonthNames[dt.Month - 1], dt.Year.ToString());
    }

    private MaintenanceBillingReportViewModel ResolveReport(
        string? billingYear,
        string? billingMonth,
        string? project,
        bool load,
        Action<MaintenanceBillingReportViewModel, string?, string?, string?>? populateCharts)
    {
        if (!load)
            return CreateFilterShell(billingYear, billingMonth, project);

        var vm = BuildSummaryReport(billingYear, billingMonth, project, includeAmounts: true);
        populateCharts?.Invoke(vm, billingYear, billingMonth, project);
        return vm;
    }

    private MaintenanceBillingReportViewModel CreateFilterShell(string? billingYear, string? billingMonth, string? project)
    {
        var yearOptions = GetBillingYearOptions();
        var year = string.IsNullOrWhiteSpace(billingYear)
            ? DateTime.Now.Year.ToString()
            : billingYear.Trim();
        if (!yearOptions.Contains(year))
        {
            yearOptions = yearOptions.ToList();
            yearOptions.Insert(0, year);
            yearOptions = yearOptions.Distinct()
                .OrderByDescending(y => int.TryParse(y, out var n) ? n : 0).ToList();
        }

        return new MaintenanceBillingReportViewModel
        {
            HasResults = false,
            BillingYear = year,
            BillingMonth = NormalizeBillingMonth(billingMonth),
            Project = NormalizeProject(project),
            ScopeLabel = "Select filters and click Load Report",
            YearOptions = yearOptions,
            MonthOptions = MonthNames.ToList(),
            ProjectOptions = ProjectOptionsFixed.ToList()
        };
    }

    /// <summary>
    /// Fast path: aggregates status counts in SQL instead of loading all bill rows.
    /// </summary>
    private MaintenanceBillingReportViewModel BuildSummaryReport(
        string? billingYear, string? billingMonth, string? project, bool includeAmounts)
    {
        var yearOptions = GetBillingYearOptions();
        var year = string.IsNullOrWhiteSpace(billingYear)
            ? DateTime.Now.Year.ToString()
            : billingYear.Trim();
        if (!yearOptions.Contains(year))
        {
            yearOptions = yearOptions.ToList();
            yearOptions.Insert(0, year);
            yearOptions = yearOptions.Distinct()
                .OrderByDescending(y => int.TryParse(y, out var n) ? n : 0).ToList();
        }

        var monthNormalized = NormalizeBillingMonth(billingMonth);
        var projectNormalized = NormalizeProject(project);

        var customerQuery = _dbContext.CustomersMaintenance.AsNoTracking().AsQueryable();
        if (!string.IsNullOrEmpty(projectNormalized))
        {
            customerQuery = customerQuery.Where(c => c.Project == projectNormalized);
        }

        var billsQuery = BuildBillsQuery(year, monthNormalized, projectNormalized);

        // Aggregate count + billed/collected amounts per PaymentStatus in SQL (~few rows).
        var statusGroups = billsQuery
            .GroupBy(b => b.PaymentStatus)
            .Select(g => new
            {
                Status = g.Key,
                Count = g.Count(),
                Billed = g.Sum(b => (double)(b.BillAmountInDueDate ?? 0)),
                Collected = g.Sum(b => (double)(b.PaidAmount ?? 0))
            })
            .ToList();

        var totalBills = statusGroups.Sum(x => x.Count);
        var paid = statusGroups.Where(x => IsPaidStatus(x.Status)).Sum(x => x.Count);
        var surcharge = statusGroups.Where(x => IsSurchargeStatus(x.Status)).Sum(x => x.Count);
        var partial = statusGroups.Where(x => IsPartialStatus(x.Status)).Sum(x => x.Count);
        var unpaid = statusGroups.Where(x => IsUnpaidStatus(x.Status)).Sum(x => x.Count);
        var generated = statusGroups.Where(x => IsGeneratedStatus(x.Status)).Sum(x => x.Count);

        var paidBilled = statusGroups.Where(x => IsPaidStatus(x.Status)).Sum(x => x.Billed);
        var surchargeBilled = statusGroups.Where(x => IsSurchargeStatus(x.Status)).Sum(x => x.Billed);
        var partialBilled = statusGroups.Where(x => IsPartialStatus(x.Status)).Sum(x => x.Billed);
        var unpaidBilled = statusGroups.Where(x => IsUnpaidStatus(x.Status)).Sum(x => x.Billed);

        var paidCollected = statusGroups.Where(x => IsPaidStatus(x.Status)).Sum(x => x.Collected);
        var surchargeCollected = statusGroups.Where(x => IsSurchargeStatus(x.Status)).Sum(x => x.Collected);
        var partialCollected = statusGroups.Where(x => IsPartialStatus(x.Status)).Sum(x => x.Collected);
        var unpaidCollected = statusGroups.Where(x => IsUnpaidStatus(x.Status)).Sum(x => x.Collected);

        double totalBilled = 0, totalCollected = 0, totalOutstanding = 0, recovery = 0;
        if (includeAmounts)
        {
            totalBilled = statusGroups.Sum(x => x.Billed);
            totalCollected = paidCollected + surchargeCollected + partialCollected;
            totalOutstanding = unpaidBilled;
            recovery = totalBilled > 0
                ? Math.Round(totalCollected / totalBilled * 100, 1)
                : 0;
        }

        var scopeParts = new List<string>();
        if (!string.IsNullOrEmpty(projectNormalized))
            scopeParts.Add(projectNormalized);
        scopeParts.Add(string.IsNullOrEmpty(monthNormalized)
            ? $"All months in {year}"
            : $"{monthNormalized} {year}");

        return new MaintenanceBillingReportViewModel
        {
            HasResults = true,
            BillingYear = year,
            BillingMonth = monthNormalized,
            Project = projectNormalized,
            ScopeLabel = string.Join(" · ", scopeParts),
            YearOptions = yearOptions,
            MonthOptions = MonthNames.ToList(),
            ProjectOptions = ProjectOptionsFixed.ToList(),
            TotalCustomers = customerQuery.Count(),
            TotalBills = totalBills,
            GeneratedBillsCount = generated,
            PaidBillsCount = paid,
            PaidWithSurchargeBillsCount = surcharge,
            PartiallyPaidBillsCount = partial,
            UnpaidBillsCount = unpaid,
            TotalBilledAmount = totalBilled,
            TotalCollected = totalCollected,
            TotalOutstanding = totalOutstanding,
            RecoveryPercent = recovery,
            TotalUsers = 0,
            PaidBilledAmount = paidBilled,
            PaidWithSurchargeBilledAmount = surchargeBilled,
            PartiallyPaidBilledAmount = partialBilled,
            UnpaidBilledAmount = unpaidBilled,
            PaidCollectedAmount = paidCollected,
            PaidWithSurchargeCollectedAmount = surchargeCollected,
            PartiallyPaidCollectedAmount = partialCollected,
            UnpaidCollectedAmount = unpaidCollected
        };
    }

    private IQueryable<MaintenanceBill> BuildBillsQuery(string year, string? monthNormalized, string? projectNormalized)
    {
        var bills = _dbContext.MaintenanceBills.AsNoTracking()
            .Where(b => b.BillingYear == year);

        if (!string.IsNullOrEmpty(monthNormalized))
            bills = bills.Where(b => b.BillingMonth == monthNormalized);

        if (!string.IsNullOrEmpty(projectNormalized))
        {
            // Server-side join — avoids loading tens of thousands of BTNos into memory.
            bills =
                from b in bills
                join c in _dbContext.CustomersMaintenance.AsNoTracking()
                    on b.Btno equals c.BTNo
                where c.Project == projectNormalized
                select b;
        }

        return bills;
    }

    private void PopulateCollectionCharts(
        MaintenanceBillingReportViewModel vm, string? billingYear, string? billingMonth, string? project)
    {
        var year = vm.BillingYear;
        var rows = BuildBillsQuery(year, null, vm.Project)
            .Select(b => new { b.BillingMonth, b.PaymentStatus, Due = b.BillAmountInDueDate ?? 0, Paid = b.PaidAmount ?? b.BillAmountInDueDate ?? 0 })
            .ToList();

        ViewBag.Chart1Labels = MonthNames.ToList();
        ViewBag.Chart1Values = MonthNames.Select(m =>
            rows.Where(b => MonthEquals(b.BillingMonth, m) && HasCollectedPaymentStatus(b.PaymentStatus))
                .Sum(b => (double)b.Paid)).ToList();
        ViewBag.Chart1DatasetLabel = "Amount (PKR)";

        ViewBag.Chart2Labels = new List<string> { "Collected", "Outstanding" };
        ViewBag.Chart2Values = new List<double> { vm.TotalCollected, vm.TotalOutstanding };
        ViewBag.Chart2DatasetLabel = "Amount (PKR)";
    }

    private void PopulateRecoveryCharts(
        MaintenanceBillingReportViewModel vm, string? billingYear, string? billingMonth, string? project)
    {
        var year = vm.BillingYear;
        var rows = BuildBillsQuery(year, null, vm.Project)
            .Select(b => new { b.BillingMonth, b.PaymentStatus, Due = b.BillAmountInDueDate ?? 0, Paid = b.PaidAmount ?? b.BillAmountInDueDate ?? 0 })
            .ToList();

        ViewBag.Chart1Labels = MonthNames.ToList();
        ViewBag.Chart1Values = MonthNames.Select(m =>
        {
            var inMonth = rows.Where(b => MonthEquals(b.BillingMonth, m)).ToList();
            var billed = inMonth.Sum(b => (double)b.Due);
            var collected = inMonth.Where(b => HasCollectedPaymentStatus(b.PaymentStatus))
                .Sum(b => (double)b.Paid);
            return billed > 0 ? Math.Round(collected / billed * 100, 1) : 0;
        }).ToList();
        ViewBag.Chart1DatasetLabel = "Recovery %";

        ViewBag.Chart2Labels = new List<string> { "Recovered amount", "Outstanding amount" };
        ViewBag.Chart2Values = new List<double> { vm.TotalCollected, vm.TotalOutstanding };
        ViewBag.Chart2DatasetLabel = "Amount (PKR)";
    }

    private void PopulateCustomerCharts(MaintenanceBillingReportViewModel vm)
    {
        var query = _dbContext.CustomersMaintenance.AsNoTracking().AsQueryable();
        if (!string.IsNullOrEmpty(vm.Project))
            query = query.Where(c => c.Project == vm.Project);

        var byProject = query
            .Where(c => c.Project != null && c.Project != "")
            .GroupBy(c => c.Project!)
            .Select(g => new { Label = g.Key, Count = g.Count() })
            .OrderBy(x => x.Label)
            .Take(12)
            .ToList();

        ViewBag.Chart1Labels = byProject.Select(x => x.Label).ToList();
        ViewBag.Chart1Values = byProject.Select(x => (double)x.Count).ToList();
        ViewBag.Chart1DatasetLabel = "Customers";

        var byBlock = query
            .GroupBy(c => c.Block)
            .Select(g => new { Label = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .Take(12)
            .ToList();

        ViewBag.Chart2Labels = byBlock.Select(x => x.Label ?? "").ToList();
        ViewBag.Chart2Values = byBlock.Select(x => (double)x.Count).ToList();
        ViewBag.Chart2DatasetLabel = "Customers";
    }

    private void PopulateBillingCharts(
        MaintenanceBillingReportViewModel vm, string? billingYear, string? billingMonth, string? project)
    {
        var year = vm.BillingYear;
        var monthCounts = BuildBillsQuery(year, null, vm.Project)
            .GroupBy(b => b.BillingMonth)
            .Select(g => new { Month = g.Key, Count = g.Count() })
            .ToList();

        ViewBag.Chart1Labels = MonthNames.ToList();
        ViewBag.Chart1Values = MonthNames
            .Select(m => (double)(monthCounts.FirstOrDefault(x => MonthEquals(x.Month, m))?.Count ?? 0))
            .ToList();
        ViewBag.Chart1DatasetLabel = "Bill count";

        ViewBag.Chart2Labels = new List<string>
            { "Paid", "Paid w/ surcharge", "Partially paid", "Unpaid" };
        ViewBag.Chart2Values = new List<double>
        {
            vm.PaidBillsCount,
            vm.PaidWithSurchargeBillsCount,
            vm.PartiallyPaidBillsCount,
            vm.UnpaidBillsCount
        };
        ViewBag.Chart2DatasetLabel = "Bill count";
    }

    private void PopulateUserCharts(MaintenanceBillingReportViewModel vm)
    {
        var roleGroups = _dbContext.Users.AsNoTracking()
            .GroupBy(u => string.IsNullOrWhiteSpace(u.Role) ? "(No role)" : u.Role!.Trim())
            .Select(g => new { Role = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .ToList();

        vm.TotalUsers = roleGroups.Sum(x => x.Count);

        ViewBag.Chart1Labels = roleGroups.Select(x => x.Role).ToList();
        ViewBag.Chart1Values = roleGroups.Select(x => (double)x.Count).ToList();
        ViewBag.Chart1DatasetLabel = "Users";

        var withRole = _dbContext.Users.AsNoTracking().Count(u => !string.IsNullOrWhiteSpace(u.Role));
        var withoutRole = vm.TotalUsers - withRole;

        ViewBag.Chart2Labels = new List<string> { "With role", "Without role" };
        ViewBag.Chart2Values = new List<double> { withRole, withoutRole };
        ViewBag.Chart2DatasetLabel = "Users";
    }

    private static bool HasCollectedPaymentStatus(string? s) =>
        IsPaidStatus(s) || IsSurchargeStatus(s) || IsPartialStatus(s);

    private static bool IsGeneratedStatus(string? s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        return string.Equals(s.Trim(), "generated", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPaidStatus(string? s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        return string.Equals(s.Trim(), "paid", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSurchargeStatus(string? s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        var t = s.Trim();
        return t.Equals("paid with surcharge", StringComparison.OrdinalIgnoreCase)
               || t.Equals("PaidWithSurcharge", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPartialStatus(string? s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        var t = s.Trim();
        return t.Equals("paritally paid", StringComparison.OrdinalIgnoreCase)
               || t.Equals("Partially Paid", StringComparison.OrdinalIgnoreCase)
               || t.Equals("partially paid", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUnpaidStatus(string? s)
    {
        if (string.IsNullOrEmpty(s)) return true;
        var t = s.Trim();
        return t.Equals("unpaid", StringComparison.OrdinalIgnoreCase);
    }

    private static List<string> GetBillingYearOptions() =>
        BillingYearOptionsFixed.ToList();

    private static string? NormalizeBillingMonth(string? billingMonth)
    {
        if (string.IsNullOrWhiteSpace(billingMonth)) return null;
        return MonthNames.FirstOrDefault(m =>
            string.Equals(m, billingMonth.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static string? NormalizeProject(string? project)
    {
        if (string.IsNullOrWhiteSpace(project)) return null;
        return ProjectOptionsFixed.FirstOrDefault(p =>
            string.Equals(p, project.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static bool MonthEquals(string? dbMonth, string canonicalMonth)
    {
        if (string.IsNullOrWhiteSpace(dbMonth)) return false;
        return string.Equals(dbMonth.Trim(), canonicalMonth, StringComparison.OrdinalIgnoreCase);
    }
}
