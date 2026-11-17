using BMSBT.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace BMSBT.Controllers;

public class FpaRatesController : Controller
{
    private static readonly string[] Months =
    {
        "January", "February", "March", "April", "May", "June",
        "July", "August", "September", "October", "November", "December"
    };

    private readonly BmsbtContext _context;

    public FpaRatesController(BmsbtContext context)
    {
        _context = context;
    }

    public override void OnActionExecuting(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context)
    {
        ViewBag.UserName = HttpContext.Session.GetString("UserName");
        ViewBag.LoginTime = HttpContext.Session.GetString("LoginTime");
        base.OnActionExecuting(context);
    }

    private IActionResult? RequireLogin()
    {
        if (HttpContext.Session.GetString("UserName") == null)
            return RedirectToAction("Index", "Login");
        return null;
    }

    private void PopulateMonthYearLists(
        string? selectedFpaMonth = null,
        string? selectedFpaYear = null,
        string? selectedBillingMonth = null,
        string? selectedBillingYear = null)
    {
        ViewBag.FpaMonthList = BuildMonthList(selectedFpaMonth);
        ViewBag.BillingMonthList = BuildMonthList(selectedBillingMonth);
        ViewBag.FpaYearList = BuildYearList(selectedFpaYear);
        ViewBag.BillingYearList = BuildYearList(selectedBillingYear);
    }

    private static List<SelectListItem> BuildMonthList(string? selected)
    {
        return Months
            .Select(m => new SelectListItem
            {
                Text = m,
                Value = m,
                Selected = string.Equals(m, selected?.Trim(), StringComparison.OrdinalIgnoreCase)
            })
            .ToList();
    }

    private static List<SelectListItem> BuildYearList(string? selected)
    {
        var currentYear = DateTime.Now.Year;
        var years = Enumerable.Range(currentYear - 5, 11)
            .Select(y => y.ToString())
            .ToList();

        if (!string.IsNullOrWhiteSpace(selected)
            && !years.Contains(selected.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            years.Insert(0, selected.Trim());
        }

        return years
            .Select(y => new SelectListItem
            {
                Text = y,
                Value = y,
                Selected = string.Equals(y, selected?.Trim(), StringComparison.OrdinalIgnoreCase)
            })
            .ToList();
    }

    /// <summary>Uniqueness is on BillingMonth + BillingYear (not FPAMonth/FPAYear).</summary>
    private async Task<bool> BillingMonthYearExistsAsync(string month, string year, int? excludeId = null)
    {
        var m = month.Trim();
        var y = year.Trim();

        var rows = await _context.FpaCharges.AsNoTracking()
            .Where(f => f.BillingMonth != null && f.BillingYear != null)
            .ToListAsync();

        return rows.Any(f =>
            string.Equals(f.BillingMonth!.Trim(), m, StringComparison.OrdinalIgnoreCase)
            && string.Equals(f.BillingYear!.Trim(), y, StringComparison.OrdinalIgnoreCase)
            && (!excludeId.HasValue || f.Id != excludeId.Value));
    }

    private static string? TrimOrNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // GET: FpaRates
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var blocked = RequireLogin();
        if (blocked != null)
            return blocked;

        var rows = await _context.FpaCharges.AsNoTracking().ToListAsync();

        rows = rows
            .OrderByDescending(f => int.TryParse(f.BillingYear?.Trim(), out var y) ? y : 0)
            .ThenByDescending(f =>
            {
                var idx = Array.FindIndex(Months, m =>
                    string.Equals(m, f.BillingMonth?.Trim(), StringComparison.OrdinalIgnoreCase));
                return idx >= 0 ? idx : -1;
            })
            .ThenByDescending(f => f.Id)
            .ToList();

        return View(rows);
    }

    // GET: FpaRates/Details/5
    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var blocked = RequireLogin();
        if (blocked != null)
            return blocked;

        var row = await _context.FpaCharges.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id);
        if (row == null)
            return NotFound();

        return View(row);
    }

    // GET: FpaRates/Create
    [HttpGet]
    public IActionResult Create()
    {
        var blocked = RequireLogin();
        if (blocked != null)
            return blocked;

        PopulateMonthYearLists();
        return View(new FpaCharge { Status = true });
    }

    // POST: FpaRates/Create
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(FpaCharge model)
    {
        var blocked = RequireLogin();
        if (blocked != null)
            return blocked;

        NormalizeModel(model);
        ValidateModel(model);

        if (!string.IsNullOrWhiteSpace(model.BillingMonth)
            && !string.IsNullOrWhiteSpace(model.BillingYear)
            && await BillingMonthYearExistsAsync(model.BillingMonth, model.BillingYear))
        {
            ModelState.AddModelError(string.Empty,
                $"An FPA Rate already exists for Billing {model.BillingMonth} {model.BillingYear}. Billing Month and Year must be unique.");
        }

        if (!ModelState.IsValid)
        {
            PopulateMonthYearLists(model.FpaMonth, model.FpaYear, model.BillingMonth, model.BillingYear);
            return View(model);
        }

        model.Status ??= true;
        _context.FpaCharges.Add(model);
        await _context.SaveChangesAsync();

        TempData["SuccessMessage"] =
            $"FPA Rate for Billing {model.BillingMonth} {model.BillingYear} added successfully.";
        return RedirectToAction(nameof(Index));
    }

    // GET: FpaRates/Edit/5
    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var blocked = RequireLogin();
        if (blocked != null)
            return blocked;

        var row = await _context.FpaCharges.FirstOrDefaultAsync(f => f.Id == id);
        if (row == null)
            return NotFound();

        PopulateMonthYearLists(row.FpaMonth, row.FpaYear, row.BillingMonth, row.BillingYear);
        return View(row);
    }

    // POST: FpaRates/Edit/5
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, FpaCharge model)
    {
        var blocked = RequireLogin();
        if (blocked != null)
            return blocked;

        if (id != model.Id)
            return BadRequest();

        NormalizeModel(model);
        ValidateModel(model);

        if (!string.IsNullOrWhiteSpace(model.BillingMonth)
            && !string.IsNullOrWhiteSpace(model.BillingYear)
            && await BillingMonthYearExistsAsync(model.BillingMonth, model.BillingYear, model.Id))
        {
            ModelState.AddModelError(string.Empty,
                $"An FPA Rate already exists for Billing {model.BillingMonth} {model.BillingYear}. Billing Month and Year must be unique.");
        }

        if (!ModelState.IsValid)
        {
            PopulateMonthYearLists(model.FpaMonth, model.FpaYear, model.BillingMonth, model.BillingYear);
            return View(model);
        }

        var existing = await _context.FpaCharges.FirstOrDefaultAsync(f => f.Id == id);
        if (existing == null)
            return NotFound();

        existing.FpaMonth = model.FpaMonth;
        existing.FpaYear = model.FpaYear;
        existing.FpaRate = model.FpaRate;
        existing.Status = model.Status;
        existing.BillingMonth = model.BillingMonth;
        existing.BillingYear = model.BillingYear;
        existing.FpaText = model.FpaText;

        await _context.SaveChangesAsync();

        TempData["SuccessMessage"] =
            $"FPA Rate for Billing {existing.BillingMonth} {existing.BillingYear} updated successfully.";
        return RedirectToAction(nameof(Index));
    }

    private static void NormalizeModel(FpaCharge model)
    {
        model.FpaMonth = TrimOrNull(model.FpaMonth);
        model.FpaYear = TrimOrNull(model.FpaYear);
        model.BillingMonth = TrimOrNull(model.BillingMonth);
        model.BillingYear = TrimOrNull(model.BillingYear);
        model.FpaText = TrimOrNull(model.FpaText);
    }

    private void ValidateModel(FpaCharge model)
    {
        if (string.IsNullOrWhiteSpace(model.BillingMonth))
            ModelState.AddModelError(nameof(model.BillingMonth), "Billing Month is required.");
        if (string.IsNullOrWhiteSpace(model.BillingYear))
            ModelState.AddModelError(nameof(model.BillingYear), "Billing Year is required.");
        if (string.IsNullOrWhiteSpace(model.FpaMonth))
            ModelState.AddModelError(nameof(model.FpaMonth), "FPA Month is required.");
        if (string.IsNullOrWhiteSpace(model.FpaYear))
            ModelState.AddModelError(nameof(model.FpaYear), "FPA Year is required.");
        if (!model.FpaRate.HasValue)
            ModelState.AddModelError(nameof(model.FpaRate), "FPA Rate is required.");
        else if (model.FpaRate.Value < 0)
            ModelState.AddModelError(nameof(model.FpaRate), "FPA Rate cannot be negative.");
    }
}
