using BMSBT.Models;
using BMSBT.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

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
