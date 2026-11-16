using BMSBT.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace BMSBT.Controllers
{
    public class FineController : Controller
    {
        private readonly BmsbtContext _dbContext;

        public FineController(BmsbtContext context)
        {
            _dbContext = context;
        }

        public override void OnActionExecuting(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context)
        {
            ViewBag.UserName = HttpContext.Session.GetString("UserName");
            ViewBag.LoginTime = HttpContext.Session.GetString("LoginTime");
            base.OnActionExecuting(context);
        }

        /// <summary>
        /// Loads Department options from Configuration (ConfigKey = Departments).
        /// Values may be stored as one comma-separated ConfigValue row.
        /// </summary>
        private void PopulateDepartmentDropdown(string? selectedDepartment = null)
        {
            // Prefer Departments; fall back to Fine-specific keys if empty
            var rawValues = _dbContext.Configurations
                .AsNoTracking()
                .Where(c => c.ConfigKey == "Departments")
                .Select(c => c.ConfigValue)
                .ToList();

            if (rawValues.Count == 0 || rawValues.All(string.IsNullOrWhiteSpace))
            {
                rawValues = _dbContext.Configurations
                    .AsNoTracking()
                    .Where(c => c.ConfigKey == "EFineDepartments" || c.ConfigKey == "MFineDepartment")
                    .Select(c => c.ConfigValue)
                    .ToList();
            }

            var departments = SplitCommaValues(rawValues);
            ViewBag.Departments = new SelectList(departments, selectedDepartment);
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




        public IActionResult Index(string BTNo, string FineService, string FineMonth, string FineYear)
        {
            // Initially return empty list if no filters are provided
            bool hasFilters = !string.IsNullOrEmpty(BTNo) ||
                              !string.IsNullOrEmpty(FineService) ||
                              !string.IsNullOrEmpty(FineMonth) ||
                              !string.IsNullOrEmpty(FineYear);

            if (!hasFilters)
            {
                return View(new List<Fine>());
            }

            var fines = _dbContext.Fine.AsQueryable();

            if (!string.IsNullOrEmpty(BTNo))
                fines = fines.Where(f => f.BTNo != null && f.BTNo.Contains(BTNo));

            if (!string.IsNullOrEmpty(FineService))
                fines = fines.Where(f => f.FineService == FineService);

            if (!string.IsNullOrEmpty(FineMonth))
                fines = fines.Where(f => f.FineMonth == FineMonth);

            if (!string.IsNullOrEmpty(FineYear))
                fines = fines.Where(f => f.FineYear.ToString() == FineYear);

            var model = fines.ToList();

            return View(model);
        }


        // GET: Fine/Summary
        public IActionResult Summary(string FineMonth, string FineYear, string FineService)
        {
            ViewBag.ActiveReport = "FineSummary";
            ViewBag.FineMonth = FineMonth;
            ViewBag.FineYear = FineYear;
            ViewBag.FineService = FineService;

            bool hasFilters = !string.IsNullOrEmpty(FineMonth) &&
                              !string.IsNullOrEmpty(FineYear) &&
                              !string.IsNullOrEmpty(FineService);

            ViewBag.HasFilters = hasFilters;

            if (!hasFilters)
            {
                ViewBag.HasResult = false;
                ViewBag.TotalFine = 0;
                ViewBag.Breakdown = null;
                return View();
            }

            var query = _dbContext.Fine.AsQueryable();

            query = query.Where(f =>
                f.FineMonth == FineMonth &&
                f.FineYear.ToString() == FineYear &&
                f.FineService == FineService);

            var fineRows = query
                .AsNoTracking()
                .ToList();

            bool any = fineRows.Any();
            decimal total = any ? fineRows.Sum(f => (decimal)f.FineToCharge) : 0;

            // Breakdown by Fine Type
            Dictionary<string, decimal>? breakdown = null;
            if (any)
            {
                breakdown = fineRows
                    .GroupBy(
                        f => string.IsNullOrWhiteSpace(f.FineType) ? "Other" : f.FineType.Trim(),
                        StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(
                        g => g.Key,
                        g => (decimal)g.Sum(x => x.FineToCharge),
                        StringComparer.OrdinalIgnoreCase
                    );
            }

            ViewBag.HasResult = any;
            ViewBag.TotalFine = total;
            ViewBag.Breakdown = breakdown;

            return View();
        }






        //public IActionResult GetCustomerByBTNo(string btNo, string project)
        //{
        //    if (string.IsNullOrEmpty(btNo) || string.IsNullOrEmpty(project))
        //    {
        //        return Json(new { success = false, message = "BT No or Project is missing." });
        //    }

        //    object customer = null;

        //    if (project == "Orchards")
        //    {
        //        customer = _dbContext.CustomersDetails.FirstOrDefault(c => c.Btno == btNo);
        //    }
        //    else if (project == "Mohlanwal")
        //    {
        //        customer = _dbContext.CustomersMaintenance.FirstOrDefault(c => c.BTNo == btNo);
        //    }

        //    if (customer == null)
        //    {
        //        return Json(new { success = false, message = "Customer not found." });
        //    }

        //    // You may need to map to a view model depending on your schema
        //    return Json(new
        //    {
        //        success = true,
        //        model = new
        //        {
        //            projectName = project,
        //            CustomerName = customer.customerName,
        //            Block = customer.Block,
        //            Sector = customer.sector,
        //            BTNo = customer.Btno
        //        }
        //    });
        //}




        // CONTROLLER CODE - Fixed to return JSON instead of View
        [HttpGet]
        public JsonResult GetCustomerByBTNo(string btNo, string project)
        {
            try
            {
                if (string.IsNullOrEmpty(btNo) || string.IsNullOrEmpty(project))
                {
                    return Json(new { success = false, message = "BT No or Fine Service is missing." });
                }

                var customerInfo = FindCustomerByBtNo(btNo.Trim(), project);
                if (customerInfo == null)
                {
                    return Json(new
                    {
                        success = false,
                        message = project == "Electricity"
                            ? "Customer not found in Electricity records."
                            : "Customer not found in Maintenance records."
                    });
                }

                return Json(new { success = true, model = BuildFineCustomerModel(customerInfo.Value) });
            }
            catch (Exception)
            {
                return Json(new { success = false, message = "Server error occurred." });
            }
        }

        /// <summary>
        /// Blocks from Configurations where ConfigKey = "Block" + project name
        /// (e.g. Mohlanwal → BlockMohlanwal, Orchards → BlockOrchards).
        /// </summary>
        [HttpGet]
        public JsonResult GetBlocksByConfigProject(string project)
        {
            if (string.IsNullOrWhiteSpace(project))
                return Json(new List<string>());

            var configKey = "Block" + project.Trim();
            var rawValues = _dbContext.Configurations
                .AsNoTracking()
                .Where(c => c.ConfigKey == configKey)
                .Select(c => c.ConfigValue)
                .ToList();

            var blocks = SplitCommaValues(rawValues)
                .OrderBy(b => b, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return Json(blocks);
        }

        /// <summary>
        /// Find customer by Project + Block + House No (PloNo) for the selected Fine Service.
        /// </summary>
        [HttpGet]
        public JsonResult GetCustomerByBlockAndHouseNo(string block, string houseNo, string project, string projectName)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(block) ||
                    string.IsNullOrWhiteSpace(houseNo) ||
                    string.IsNullOrWhiteSpace(project) ||
                    string.IsNullOrWhiteSpace(projectName))
                {
                    return Json(new { success = false, message = "Project, Block, House No and Fine Service are required." });
                }

                var customerInfo = FindCustomerByBlockAndHouse(
                    block.Trim(), houseNo.Trim(), project, projectName.Trim());
                if (customerInfo == null)
                {
                    return Json(new
                    {
                        success = false,
                        message = $"No customer found for Project '{projectName.Trim()}', Block '{block.Trim()}' and House No '{houseNo.Trim()}'."
                    });
                }

                return Json(new { success = true, model = BuildFineCustomerModel(customerInfo.Value) });
            }
            catch (Exception)
            {
                return Json(new { success = false, message = "Server error occurred." });
            }
        }

        private (string BtNo, string ProjectName, string CustomerName, string Block, string Sector)? FindCustomerByBtNo(
            string btNo, string project)
        {
            if (string.Equals(project, "Electricity", StringComparison.OrdinalIgnoreCase))
            {
                var customer = _dbContext.CustomersDetails
                    .AsNoTracking()
                    .FirstOrDefault(c => c.Btno == btNo);
                if (customer == null)
                    return null;

                return (customer.Btno, customer.Project, customer.CustomerName, customer.Block, customer.Sector);
            }

            if (string.Equals(project, "Maintenance", StringComparison.OrdinalIgnoreCase))
            {
                var customer = _dbContext.CustomersMaintenance
                    .AsNoTracking()
                    .FirstOrDefault(c =>
                        c.BTNo == btNo ||
                        (c.BTNoMaintenance != null && c.BTNoMaintenance == btNo));
                if (customer == null)
                    return null;

                var bt = !string.IsNullOrWhiteSpace(customer.BTNoMaintenance)
                    ? customer.BTNoMaintenance
                    : customer.BTNo;
                return (bt, customer.Project, customer.CustomerName, customer.Block, customer.Sector);
            }

            return null;
        }

        private (string BtNo, string ProjectName, string CustomerName, string Block, string Sector)? FindCustomerByBlockAndHouse(
            string block, string houseNo, string fineService, string projectName)
        {
            var blockKey = block.Trim();
            var houseKey = houseNo.Trim();
            var projectKey = projectName.Trim();

            if (string.Equals(fineService, "Electricity", StringComparison.OrdinalIgnoreCase))
            {
                var customer = _dbContext.CustomersDetails
                    .AsNoTracking()
                    .FirstOrDefault(c =>
                        c.Project != null &&
                        c.Block != null &&
                        c.PloNo != null &&
                        c.Project.Trim() == projectKey &&
                        c.Block.Trim() == blockKey &&
                        c.PloNo.Trim() == houseKey);
                if (customer == null)
                    return null;

                return (customer.Btno, customer.Project, customer.CustomerName, customer.Block, customer.Sector);
            }

            if (string.Equals(fineService, "Maintenance", StringComparison.OrdinalIgnoreCase))
            {
                var customer = _dbContext.CustomersMaintenance
                    .AsNoTracking()
                    .FirstOrDefault(c =>
                        c.Project != null &&
                        c.Block != null &&
                        c.PloNo != null &&
                        c.Project.Trim() == projectKey &&
                        c.Block.Trim() == blockKey &&
                        c.PloNo.Trim() == houseKey);
                if (customer == null)
                    return null;

                var bt = !string.IsNullOrWhiteSpace(customer.BTNoMaintenance)
                    ? customer.BTNoMaintenance
                    : customer.BTNo;
                return (bt, customer.Project, customer.CustomerName, customer.Block, customer.Sector);
            }

            return null;
        }

        private Fine BuildFineCustomerModel(
            (string BtNo, string ProjectName, string CustomerName, string Block, string Sector) info)
        {
            var userName = HttpContext.Session.GetString("UserName")
                           ?? HttpContext.Session.GetString("Username")
                           ?? User.Identity?.Name
                           ?? "System";

            return new Fine
            {
                BTNo = info.BtNo,
                ProjectName = info.ProjectName,
                CustomerName = info.CustomerName,
                Block = info.Block,
                Sector = info.Sector,
                FineMonth = DateTime.Now.ToString("MMMM"),
                FineYear = DateTime.Now.Year,
                DateFine = DateTime.Now,
                FineEnterDate = DateTime.Now,
                FineEnteredBy = userName
            };
        }









        //// CONTROLLER CODE - Fixed to return JSON instead of View
        //[HttpGet]
        //public IActionResult GetCustomerByBTNo(string btNo)
        //{
        //    try
        //    {
        //        if (string.IsNullOrEmpty(btNo))
        //        {
        //            return Json(new { success = false, message = "BT No is required" });
        //        }

        //        var customer = _dbContext.CustomersDetails
        //            .FirstOrDefault(c => c.Btno == btNo);

        //        if (customer == null)
        //        {
        //            return Json(new { success = false, message = "Customer not found" });
        //        }

        //        // Create a Fine model with customer data populated
        //        var fineModel = new Fine
        //        {
        //            BTNo = customer.Btno,
        //            ProjectName = customer.Project,
        //            CustomerName = customer.CustomerName,
        //            Block = customer.Block,
        //            Sector = customer.Sector,
        //            // Set default values for other required fields
        //            FineMonth = DateTime.Now.Month.ToString(), // Default month
        //            FineYear = DateTime.Now.Year,
        //            DateFine = DateTime.Now,
        //            FineEnterDate = DateTime.Now,
        //            FineEnteredBy = User.Identity.Name ?? "System" // Current user
        //        };

        //        return Json(new
        //        {
        //            success = true,
        //            model = fineModel // Return the entire model as JSON
        //        });
        //    }
        //    catch (Exception ex)
        //    {
        //        // Log the exception (you should implement proper logging)
        //        return Json(new { success = false, message = "Server error occurred" });
        //    }
        //}




        // GET: Fine/Create
        public IActionResult Create(string btNo)
        {
            // Clear any existing ModelState errors on GET request
            ModelState.Clear();
            
            var fine = new Fine
            {
                BTNo = btNo // pre-fill the BTNo field if value exists
            };

            PopulateDepartmentDropdown();
            PopulateProjectDropdown();
            return View(fine);
        }

        private void PopulateProjectDropdown(string? selectedProject = null)
        {
            var projects = SplitCommaValues(
                _dbContext.Configurations
                    .AsNoTracking()
                    .Where(c => c.ConfigKey == "Project")
                    .Select(c => c.ConfigValue)
                    .ToList());

            ViewBag.Projects = new SelectList(projects, selectedProject);
        }


        // POST: Fine/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(Fine fine)
        {
            // Get the session value
            var userName = HttpContext.Session.GetString("UserName");
            
            // Set FineEnteredBy before saving
            fine.FineEnteredBy = userName ?? "Unknown";

            if (ModelState.IsValid)
            {
                try
                {
                    _dbContext.Fine.Add(fine);
                    await _dbContext.SaveChangesAsync();

                    TempData["SuccessMessage"] = "Fine record saved successfully!";
                    return RedirectToAction("Index");
                }
                catch (Exception ex)
                {
                    ModelState.AddModelError("", "An error occurred while saving: " + ex.Message);
                    PopulateDepartmentDropdown(fine.Department);
                    PopulateProjectDropdown(fine.ProjectName);
                    return View(fine);
                }
            }
            
            // If validation fails, return view with errors
            PopulateDepartmentDropdown(fine.Department);
            PopulateProjectDropdown(fine.ProjectName);
            return View(fine);
        }




        // GET: Fine/Details/5
        public IActionResult Details(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var fine = _dbContext.Fine.FirstOrDefault(f => f.FineID == id);

            if (fine == null)
            {
                return NotFound();
            }

            return View(fine);
        }




        // GET: Fine/Edit/5
        public async Task<IActionResult> Edit(int? id)
        {
            if (id == null)
                return NotFound();

            var fine = await _dbContext.Fine.FindAsync(id);
            if (fine == null)
                return NotFound();

            PopulateDepartmentDropdown(fine.Department);
            return View(fine);
        }

        // POST: Fine/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, Fine fine)
        {
            if (id != fine.FineID)
                return NotFound();

            if (ModelState.IsValid)
            {
                try
                {
                    _dbContext.Update(fine);
                    await _dbContext.SaveChangesAsync();
                    return RedirectToAction(nameof(Index));
                }
                catch (DbUpdateConcurrencyException)
                {
                    if (!_dbContext.Fine.Any(e => e.FineID == id))
                        return NotFound();
                    else
                        throw;
                }
            }
            PopulateDepartmentDropdown(fine.Department);
            return View(fine);
        }

        // GET: Fine/Delete/5
        public async Task<IActionResult> Delete(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var fine = await _dbContext.Fine.FirstOrDefaultAsync(f => f.FineID == id);
            if (fine == null)
            {
                return NotFound();
            }

            return View(fine);
        }

        // POST: Fine/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int FineID)
        {
            var fine = await _dbContext.Fine.FindAsync(FineID);
            if (fine == null)
            {
                return NotFound();
            }

            _dbContext.Fine.Remove(fine);
            await _dbContext.SaveChangesAsync();
            TempData["SuccessMessage"] = "Fine record deleted successfully.";
            return RedirectToAction(nameof(Index));
        }
    }
}
