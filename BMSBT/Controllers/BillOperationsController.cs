using System.Globalization;
using BMSBT.Models;
using BMSBT.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace BMSBT.Controllers
{
    public class BillOperationsController : Controller
    {
        private readonly BmsbtContext _dbContext;
        private readonly IAuditLogService _auditLogService;

        public BillOperationsController(BmsbtContext dbContext, IAuditLogService auditLogService)
        {
            _dbContext = dbContext;
            _auditLogService = auditLogService;
        }

        private bool EnsureLoggedIn()
        {
            if (HttpContext.Session.GetString("UserName") == null)
            {
                return false;
            }

            ViewBag.UserName = HttpContext.Session.GetString("UserName");
            ViewBag.LoginTime = HttpContext.Session.GetString("LoginTime");
            return true;
        }

        private string CurrentUser =>
            HttpContext.Session.GetString("UserName")
            ?? HttpContext.Session.GetString("Username")
            ?? "Unknown User";

        private void PopulateMonthYearLookups()
        {
            ViewBag.Months = new SelectList(new[]
            {
                "January", "February", "March", "April", "May", "June",
                "July", "August", "September", "October", "November", "December"
            });

            var currentYear = DateTime.Now.Year;
            ViewBag.Years = new SelectList(
                Enumerable.Range(currentYear - 10, 12).Select(y => y.ToString()).Reverse().ToList());
        }

        public IActionResult Index()
        {
            if (!EnsureLoggedIn())
            {
                return RedirectToAction("Index", "Login");
            }

            return RedirectToAction(nameof(ModifyDate));
        }

        [HttpGet]
        public async Task<IActionResult> ModifyDate(string? btNo, string? billingMonth, string? billingYear)
        {
            if (!EnsureLoggedIn())
            {
                return RedirectToAction("Index", "Login");
            }

            PopulateMonthYearLookups();
            ViewBag.BtNo = btNo;
            ViewBag.BillingMonth = billingMonth;
            ViewBag.BillingYear = billingYear;

            if (string.IsNullOrWhiteSpace(btNo) &&
                string.IsNullOrWhiteSpace(billingMonth) &&
                string.IsNullOrWhiteSpace(billingYear))
            {
                return View(model: null);
            }

            var bill = await FindBillAsync(btNo, billingMonth, billingYear);
            if (bill == null)
            {
                ViewBag.Message = "No bill found for the selected criteria.";
            }

            return View(bill);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ModifyDate(int uid, string? billingDate)
        {
            if (!EnsureLoggedIn())
            {
                return RedirectToAction("Index", "Login");
            }

            PopulateMonthYearLookups();

            var bill = await _dbContext.MaintenanceBills.FirstOrDefaultAsync(b => b.Uid == uid);
            if (bill == null)
            {
                ViewBag.Message = "Bill not found.";
                return View(model: null);
            }

            ViewBag.BtNo = bill.Btno;
            ViewBag.BillingMonth = bill.BillingMonth;
            ViewBag.BillingYear = bill.BillingYear;

            if (!TryParseBillingDate(billingDate, out var parsedBillingDate))
            {
                ViewBag.Error = "Please select a valid Billing Date.";
                return View(bill);
            }

            var oldDate = bill.BillingDate;
            if (oldDate == parsedBillingDate)
            {
                ViewBag.Message = "Billing Date is unchanged.";
                return View(bill);
            }

            var oldDateText = oldDate?.ToString("dd-MMM-yyyy") ?? "(none)";
            var newDateText = parsedBillingDate.ToString("dd-MMM-yyyy");
            var timestamp = DateTime.Now.ToString("dd-MMM-yyyy HH:mm");
            var changedBy = CurrentUser;
            var historyEntry =
                $"Old Date: {oldDateText} | New Date: {newDateText} | Changed by: {changedBy} on {timestamp}";

            bill.BillingDate = parsedBillingDate;
            bill.LastUpdated = DateTime.Now;
            bill.History = string.IsNullOrWhiteSpace(bill.History)
                ? historyEntry
                : bill.History + Environment.NewLine + historyEntry;

            // One intentional audit row only (skip EF auto-audit so History/LastUpdated are not logged separately).
            HttpContext.Items["SkipEfAudit"] = true;
            try
            {
                await _dbContext.SaveChangesAsync();
            }
            finally
            {
                HttpContext.Items.Remove("SkipEfAudit");
            }

            await _auditLogService.LogAsync(
                "MaintenanceBills",
                "UPDATE",
                string.IsNullOrWhiteSpace(bill.Btno) ? bill.Uid.ToString() : bill.Btno,
                new Dictionary<string, object?>
                {
                    ["BillingDate"] = oldDateText
                },
                new Dictionary<string, object?>
                {
                    ["BillingDate"] = newDateText,
                    ["ChangedBy"] = changedBy
                },
                "Bill Operations");

            ViewBag.Success = "Billing Date updated successfully.";
            return View(bill);
        }

        private static bool TryParseBillingDate(string? input, out DateOnly date)
        {
            date = default;
            if (string.IsNullOrWhiteSpace(input))
            {
                return false;
            }

            var formats = new[] { "yyyy-MM-dd", "dd-MMM-yyyy", "d-MMM-yyyy", "dd-MMM-yy", "d-MMM-yy" };
            if (DateTime.TryParseExact(
                    input.Trim(),
                    formats,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var parsed))
            {
                date = DateOnly.FromDateTime(parsed);
                return true;
            }

            return false;
        }

        [HttpGet]
        public async Task<IActionResult> DeleteBill(string? btNo, string? billingMonth, string? billingYear)
        {
            if (!EnsureLoggedIn())
            {
                return RedirectToAction("Index", "Login");
            }

            PopulateMonthYearLookups();
            ViewBag.BtNo = btNo;
            ViewBag.BillingMonth = billingMonth;
            ViewBag.BillingYear = billingYear;

            if (string.IsNullOrWhiteSpace(btNo) &&
                string.IsNullOrWhiteSpace(billingMonth) &&
                string.IsNullOrWhiteSpace(billingYear))
            {
                return View(model: null);
            }

            var bill = await FindBillAsync(btNo, billingMonth, billingYear);
            if (bill == null)
            {
                ViewBag.Message = "No bill found for the selected criteria.";
            }

            return View(bill);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteBill(int uid)
        {
            if (!EnsureLoggedIn())
            {
                return RedirectToAction("Index", "Login");
            }

            PopulateMonthYearLookups();

            var bill = await _dbContext.MaintenanceBills.FirstOrDefaultAsync(b => b.Uid == uid);
            if (bill == null)
            {
                ViewBag.Message = "Bill not found.";
                return View(model: null);
            }

            ViewBag.BtNo = bill.Btno;
            ViewBag.BillingMonth = bill.BillingMonth;
            ViewBag.BillingYear = bill.BillingYear;

            if (!string.IsNullOrEmpty(bill.Btno) && bill.Btno.EndsWith("-Delete", StringComparison.OrdinalIgnoreCase))
            {
                ViewBag.Message = "This bill is already deleted.";
                return View(bill);
            }

            var oldBtno = bill.Btno;
            var oldMonth = bill.BillingMonth;
            var timestamp = DateTime.Now.ToString("dd-MMM-yyyy HH:mm");

            if (!string.IsNullOrEmpty(bill.Btno) && !bill.Btno.EndsWith("-Delete"))
            {
                bill.Btno += "-Delete";
            }

            if (!string.IsNullOrEmpty(bill.BillingMonth) && !bill.BillingMonth.EndsWith("-Delete"))
            {
                bill.BillingMonth += "-Delete";
            }

            var historyEntry = $"Soft deleted by {CurrentUser} on {timestamp}";
            bill.History = string.IsNullOrWhiteSpace(bill.History)
                ? historyEntry
                : bill.History + Environment.NewLine + historyEntry;
            bill.LastUpdated = DateTime.Now;

            HttpContext.Items["SkipEfAudit"] = true;
            try
            {
                await _dbContext.SaveChangesAsync();
            }
            finally
            {
                HttpContext.Items.Remove("SkipEfAudit");
            }

            await _auditLogService.LogAsync(
                "MaintenanceBills",
                "DELETE",
                oldBtno ?? bill.Uid.ToString(),
                new Dictionary<string, object?>
                {
                    ["Btno"] = oldBtno,
                    ["BillingMonth"] = oldMonth
                },
                new Dictionary<string, object?>
                {
                    ["Btno"] = bill.Btno,
                    ["BillingMonth"] = bill.BillingMonth
                },
                "Bill Operations");

            ViewBag.Success = "Bill deleted successfully.";
            return View(bill);
        }

        private async Task<MaintenanceBill?> FindBillAsync(string? btNo, string? billingMonth, string? billingYear)
        {
            var query = _dbContext.MaintenanceBills.AsQueryable();

            if (!string.IsNullOrWhiteSpace(btNo))
            {
                query = query.Where(b => b.Btno == btNo.Trim());
            }

            if (!string.IsNullOrWhiteSpace(billingMonth))
            {
                query = query.Where(b => b.BillingMonth == billingMonth);
            }

            if (!string.IsNullOrWhiteSpace(billingYear))
            {
                query = query.Where(b => b.BillingYear == billingYear);
            }

            return await query.OrderByDescending(b => b.Uid).FirstOrDefaultAsync();
        }
    }
}
