using BMSBT.Models;
using BMSBT.Roles;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;


namespace BMSBT.Controllers
{
    public class OperatorSetupController : Controller
    {
        private readonly BmsbtContext _context;
        public OperatorSetupController(BmsbtContext context)
        {
            _context = context;

        }

        public override void OnActionExecuting(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context)
        {
            ViewBag.UserName = HttpContext.Session.GetString("UserName");
            ViewBag.LoginTime = HttpContext.Session.GetString("LoginTime");
            base.OnActionExecuting(context);
        }

        public async Task<IActionResult> Index()
        {
            ViewBag.CurrentUserName = GetCurrentUserName();
            ViewBag.CanDeleteOperatorSetup = CanDeleteOperatorSetup();
            var data = await _context.OperatorsSetups.ToListAsync(); // ✅ works with EF Core
            return View(data);
        }

        private string? GetCurrentUserName() =>
            User.Identity?.Name
            ?? HttpContext.Session.GetString("UserName")
            ?? HttpContext.Session.GetString("Username");

        /// <summary>Only Software role may delete Operator Setup records.</summary>
        private bool CanDeleteOperatorSetup() =>
            RoleHelper.CanAccessSoftwareSetup(RoleHelper.GetRolesFromHttpContext(HttpContext));

        /// <summary>
        /// Only the logged-in user may edit their own OperatorsSetup row (OperatorName match).
        /// </summary>
        private bool CanEditOperatorRecord(OperatorsSetup? record)
        {
            if (record == null) return false;
            var currentUser = GetCurrentUserName();
            if (string.IsNullOrWhiteSpace(currentUser) || string.IsNullOrWhiteSpace(record.OperatorName))
                return false;

            return string.Equals(
                record.OperatorName.Trim(),
                currentUser.Trim(),
                StringComparison.OrdinalIgnoreCase);
        }


        private void PopulateDropdowns()
        {
            var months = new List<SelectListItem>
            {
                new("January", "January"),
                new("February", "February"),
                new("March", "March"),
                new("April", "April"),
                new("May", "May"),
                new("June", "June"),
                new("July", "July"),
                new("August", "August"),
                new("September", "September"),
                new("October", "October"),
                new("November", "November"),
                new("December", "December")
            };

            var years = new List<SelectListItem>
            {
                new("2025", "2025"),
                new("2026", "2026")
            };

            var banks = SplitCommaValues(
                    _context.Configurations
                        .Where(c => c.ConfigKey == "Banks" || c.ConfigKey == "Bank")
                        .Select(c => c.ConfigValue)
                        .ToList())
                .Select(bank => new SelectListItem
                {
                    Text = bank,
                    Value = bank
                })
                .ToList();

            ViewBag.MonthList = months;
            ViewBag.YearList = years;
            ViewBag.BankList = banks;
            // Also set for Create view compatibility
            ViewBag.Months = months;
            ViewBag.Years = years;
            ViewBag.Banks = banks;
        }



        private static List<string> SplitCommaValues(IEnumerable<string?> values)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<string>();
            foreach (var raw in values)
            {
                foreach (var part in (raw ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (part.Length == 0 || !seen.Add(part))
                        continue;
                    result.Add(part);
                }
            }
            return result;
        }

        public IActionResult Create()
        {
            PopulateDropdowns();
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(OperatorsSetup model)
        {
            ModelState.Remove(nameof(OperatorsSetup.FPARate1));
            ModelState.Remove(nameof(OperatorsSetup.FPARate2));
            if (string.IsNullOrWhiteSpace(Request.Form[nameof(OperatorsSetup.FPARate1)]))
                model.FPARate1 = null;
            if (string.IsNullOrWhiteSpace(Request.Form[nameof(OperatorsSetup.FPARate2)]))
                model.FPARate2 = null;

            if (ModelState.IsValid)
            {
                _context.Add(model);
                await _context.SaveChangesAsync();
                return RedirectToAction(nameof(Index));
            }

            PopulateDropdowns();
            return View(model);
        }

        public async Task<IActionResult> Edit(int? id)
        {
            if (id == null) return NotFound();

            var data = await _context.OperatorsSetups.FirstOrDefaultAsync(o => o.Uid == id);
            if (data == null) return NotFound();

            if (!CanEditOperatorRecord(data))
            {
                TempData["ErrorMessage"] = "You can only edit your own operator record.";
                return RedirectToAction(nameof(Index));
            }

            PopulateDropdowns();
            return View(data);
        }



        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, OperatorsSetup model)
        {
            if (id != model.Uid) return NotFound();

            // FPA rates are optional — ignore client/server binding noise for empty values.
            ModelState.Remove(nameof(OperatorsSetup.FPARate1));
            ModelState.Remove(nameof(OperatorsSetup.FPARate2));
            if (string.IsNullOrWhiteSpace(Request.Form[nameof(OperatorsSetup.FPARate1)]))
                model.FPARate1 = null;
            if (string.IsNullOrWhiteSpace(Request.Form[nameof(OperatorsSetup.FPARate2)]))
                model.FPARate2 = null;

            if (ModelState.IsValid)
            {
                try
                {
                    // Fetch old record using AsNoTracking() for audit log
                    var oldRecord = await _context.OperatorsSetups
                        .AsNoTracking()
                        .FirstOrDefaultAsync(o => o.Uid == id);

                    if (oldRecord == null) return NotFound();

                    if (!CanEditOperatorRecord(oldRecord))
                    {
                        TempData["ErrorMessage"] = "You can only edit your own operator record.";
                        return RedirectToAction(nameof(Index));
                    }

                    var existing = await _context.OperatorsSetups.FirstOrDefaultAsync(o => o.Uid == id);
                    if (existing == null) return NotFound();

                    // Update fields (keep OperatorName locked to the logged-in user)
                    existing.OperatorID = model.OperatorID;
                    existing.OperatorName = oldRecord.OperatorName;
                    existing.BillingMonth = model.BillingMonth;
                    existing.BillingYear = model.BillingYear;
                    existing.BankName = model.BankName;
                    existing.ReadingDate = model.ReadingDate;
                    existing.IssueDate = model.IssueDate;
                    existing.DueDate = model.DueDate;
                    existing.PaidDate = model.PaidDate;
                    existing.ValidDate = model.ValidDate;
                    existing.History = model.History;
                    existing.FPARate1 = model.FPARate1;
                    existing.FPAMonth1 = model.FPAMonth1;
                    existing.FPAYEAR1 = model.FPAYEAR1;
                    existing.FPARate2 = model.FPARate2;
                    existing.FPAMonth2 = model.FPAMonth2;
                    existing.FPAYEAR2 = model.FPAYEAR2;

                    await _context.SaveChangesAsync();

                    // --- AUDIT LOG START ---
                    try
                    {
                        var newRecord = await _context.OperatorsSetups
                            .AsNoTracking()
                            .FirstOrDefaultAsync(o => o.Uid == id);

                        var auditLog = new AuditLog
                        {
                            TableName = "OperatorsSetup",
                            Operation = "UPDATE",
                            RecordId = id.ToString(),
                            OldData = JsonSerializer.Serialize(oldRecord),
                            NewData = JsonSerializer.Serialize(newRecord),
                            ModuleName = "Operators Setup",
                            ChangedBy = User.Identity?.Name ?? HttpContext.Session.GetString("UserName") ?? "System",
                            ChangedAt = DateTime.Now,
                            IPAddress = HttpContext.Connection.RemoteIpAddress?.ToString()
                        };

                        _context.AuditLogs.Add(auditLog);
                        await _context.SaveChangesAsync();
                    }
                    catch (Exception ex)
                    {
                        // Log audit failure but don't stop the main transaction
                        Console.WriteLine($"Audit log failed: {ex.Message}");
                    }
                    // --- AUDIT LOG END ---

                    return RedirectToAction(nameof(Index));
                }
                catch (DbUpdateConcurrencyException)
                {
                    if (!_context.OperatorsSetups.Any(e => e.Uid == id))
                        return NotFound();
                    else
                        throw;
                }
            }

            PopulateDropdowns();
            return View(model);
        }




        public async Task<IActionResult> Delete(int? id)
        {
            if (!CanDeleteOperatorSetup())
            {
                TempData["ErrorMessage"] = "Only users with the Software role can delete Operator Setup records.";
                return RedirectToAction(nameof(Index));
            }

            if (id == null)
                return NotFound();

            var data = await _context.OperatorsSetups.FirstOrDefaultAsync(o => o.Uid == id);
            if (data == null)
                return NotFound();

            return View(data);
        }



        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            if (!CanDeleteOperatorSetup())
            {
                TempData["ErrorMessage"] = "Only users with the Software role can delete Operator Setup records.";
                return RedirectToAction(nameof(Index));
            }

            var record = await _context.OperatorsSetups.FirstOrDefaultAsync(o => o.Uid == id);
            if (record == null)
                return NotFound();

            _context.OperatorsSetups.Remove(record);
            await _context.SaveChangesAsync();

            return RedirectToAction(nameof(Index));
        }



    }
}
