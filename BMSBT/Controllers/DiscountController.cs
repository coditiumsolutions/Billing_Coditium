using BMSBT.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using X.PagedList;
using X.PagedList.Extensions;

namespace BMSBT.Controllers
{
    public class DiscountController : Controller
    {
        private readonly BmsbtContext _dbContext;

        public DiscountController(BmsbtContext context)
        {
            _dbContext = context;
        }

        public override void OnActionExecuting(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context)
        {
            ViewBag.UserName = HttpContext.Session.GetString("UserName");
            ViewBag.LoginTime = HttpContext.Session.GetString("LoginTime");
            base.OnActionExecuting(context);
        }

        private void LoadAdjustmentTitleOptions(string? selectedValue = null)
        {
            var titles = SplitConfigValues("DiscountNames");
            ViewBag.AdjustmentTitles = titles
                .Select(v => new SelectListItem
                {
                    Text = v,
                    Value = v,
                    Selected = !string.IsNullOrEmpty(selectedValue)
                        && string.Equals(v, selectedValue, StringComparison.OrdinalIgnoreCase)
                })
                .ToList();
        }

        private List<string> SplitConfigValues(params string[] configKeys)
        {
            var rawValues = _dbContext.Configurations
                .AsNoTracking()
                .Where(c => c.ConfigKey != null && configKeys.Contains(c.ConfigKey))
                .Select(c => c.ConfigValue)
                .ToList();

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<string>();
            foreach (var raw in rawValues)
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

        // GET: Discount
        public IActionResult Index(string? btNoSearch, string? billingType, int? page)
        {
            int pageSize = 20;
            int pageNumber = page ?? 1;
            btNoSearch = string.IsNullOrWhiteSpace(btNoSearch) ? null : btNoSearch.Trim();
            billingType = string.IsNullOrWhiteSpace(billingType) ? null : billingType.Trim();

            var query = _dbContext.Adjustments.AsNoTracking().AsQueryable();
            if (!string.IsNullOrEmpty(btNoSearch))
            {
                query = query.Where(a => a.BTNo != null && a.BTNo.Contains(btNoSearch));
            }

            if (!string.IsNullOrEmpty(billingType))
            {
                query = query.Where(a => a.BillingType != null && a.BillingType == billingType);
            }

            var items = query
                .OrderBy(a => a.BTNo)
                .ThenBy(a => a.BillingType)
                .ThenBy(a => a.DiscountName)
                .ToPagedList(pageNumber, pageSize);

            ViewBag.BTNoSearch = btNoSearch;
            ViewBag.BillingType = billingType;
            return View(items);
        }

        // GET: Adjustments/Details/5
        public async Task<IActionResult> Details(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var item = await _dbContext.Adjustments
                .FirstOrDefaultAsync(m => m.AdjustmentId == id);

            if (item == null)
            {
                return NotFound();
            }

            return View(item);
        }

        // GET: Adjustments/Create
        public IActionResult Create()
        {
            LoadAdjustmentTitleOptions();
            return View(new Adjustment
            {
                DiscountEnteredBy = HttpContext.Session.GetString("UserName") ?? User.Identity?.Name,
                DiscountEnteredDate = DateTime.Today
            });
        }

        // POST: Adjustments/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(Adjustment model)
        {
            if (ModelState.IsValid)
            {
                model.DiscountEnteredBy ??= HttpContext.Session.GetString("UserName") ?? User.Identity?.Name ?? "System";
                model.DiscountEnteredDate ??= DateTime.Today;
                _dbContext.Adjustments.Add(model);
                await _dbContext.SaveChangesAsync();
                TempData["SuccessMessage"] = "Discount record created successfully.";
                return RedirectToAction(nameof(Index));
            }

            LoadAdjustmentTitleOptions(model.DiscountTitle);
            return View(model);
        }

        // GET: Adjustments/Edit/5
        public async Task<IActionResult> Edit(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var item = await _dbContext.Adjustments.FindAsync(id);
            if (item == null)
            {
                return NotFound();
            }

            LoadAdjustmentTitleOptions(item.DiscountTitle);
            return View(item);
        }

        // POST: Adjustments/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, Adjustment model)
        {
            if (id != model.AdjustmentId)
            {
                return NotFound();
            }

            if (ModelState.IsValid)
            {
                try
                {
                    _dbContext.Update(model);
                    await _dbContext.SaveChangesAsync();
                    TempData["SuccessMessage"] = "Discount record updated successfully.";
                    return RedirectToAction(nameof(Index));
                }
                catch (DbUpdateConcurrencyException)
                {
                    if (!AdjustmentExists(model.AdjustmentId))
                    {
                        return NotFound();
                    }

                    throw;
                }
            }

            LoadAdjustmentTitleOptions(model.DiscountTitle);
            return View(model);
        }

        // GET: Adjustments/Delete/5
        public async Task<IActionResult> Delete(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var item = await _dbContext.Adjustments
                .FirstOrDefaultAsync(m => m.AdjustmentId == id);

            if (item == null)
            {
                return NotFound();
            }

            return View(item);
        }

        // POST: Adjustments/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var item = await _dbContext.Adjustments.FindAsync(id);
            if (item != null)
            {
                _dbContext.Adjustments.Remove(item);
                await _dbContext.SaveChangesAsync();
                TempData["SuccessMessage"] = "Discount record deleted successfully.";
            }

            return RedirectToAction(nameof(Index));
        }

        private bool AdjustmentExists(int id)
        {
            return _dbContext.Adjustments.Any(e => e.AdjustmentId == id);
        }

        [HttpGet]
        public JsonResult GetCustomerByBTNo(string btNo, string? billingType = null)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(btNo))
                {
                    return Json(new { success = false, message = "Please enter BT No." });
                }

                btNo = btNo.Trim();
                string? customerName = null;
                string? address = null;
                string? matchedBillingType = null;

                bool preferElectricity = string.Equals(billingType, "Electricity", StringComparison.OrdinalIgnoreCase);
                bool preferMaintenance = string.Equals(billingType, "Maintenance", StringComparison.OrdinalIgnoreCase);

                if (!preferMaintenance)
                {
                    var elec = _dbContext.CustomersDetails.AsNoTracking()
                        .FirstOrDefault(c => c.Btno == btNo);
                    if (elec != null)
                    {
                        customerName = elec.CustomerName;
                        address = BuildAddress(elec.Project, elec.Block, elec.Sector, elec.PloNo, elec.City);
                        matchedBillingType = "Electricity";
                    }
                }

                if (customerName == null && !preferElectricity)
                {
                    var maint = _dbContext.CustomersMaintenance.AsNoTracking()
                        .FirstOrDefault(c => c.BTNo == btNo);
                    if (maint != null)
                    {
                        customerName = maint.CustomerName;
                        address = BuildAddress(maint.Project, maint.Block, maint.Sector, maint.PloNo, maint.City);
                        matchedBillingType = "Maintenance";
                    }
                }

                if (customerName == null && address == null)
                {
                    return Json(new { success = false, message = "Customer not found for this BT No." });
                }

                return Json(new
                {
                    success = true,
                    customerName,
                    address,
                    billingType = matchedBillingType
                });
            }
            catch
            {
                return Json(new { success = false, message = "Server error occurred while looking up customer." });
            }
        }

        private static string BuildAddress(string? project, string? block, string? sector, string? plotNo, string? city)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(project)) parts.Add(project.Trim());
            if (!string.IsNullOrWhiteSpace(block)) parts.Add("Block " + block.Trim());
            if (!string.IsNullOrWhiteSpace(sector)) parts.Add("Sector " + sector.Trim());
            if (!string.IsNullOrWhiteSpace(plotNo)) parts.Add("Plot " + plotNo.Trim());
            if (!string.IsNullOrWhiteSpace(city)) parts.Add(city.Trim());
            return string.Join(", ", parts);
        }
    }
}
