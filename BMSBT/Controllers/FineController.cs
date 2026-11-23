using System.Globalization;
using BMSBT.Models;
using BMSBT.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using OfficeOpenXml;

namespace BMSBT.Controllers
{
    public class FineController : Controller
    {
        private readonly BmsbtContext _dbContext;
        private const string FineImportPreviewSessionKey = "FineImportPreview";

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
            PopulateFineServiceDropdown(FineService);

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

            var model = fines
                .OrderByDescending(f => f.FineEnterDate)
                .ThenByDescending(f => f.FineID)
                .ToList();

            return View(model);
        }

        private void PopulateFineServiceDropdown(string? selectedFineService = null)
        {
            var services = SplitCommaValues(
                _dbContext.Configurations
                    .AsNoTracking()
                    .Where(c => c.ConfigKey == "FineService")
                    .Select(c => c.ConfigValue)
                    .ToList());

            if (services.Count == 0)
            {
                services = new List<string> { "Electricity", "Maintenance" };
            }

            ViewBag.FineServices = new SelectList(services, selectedFineService);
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

        // GET: Fine/ImportExcel
        public IActionResult ImportExcel()
        {
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PreviewImportExcel(IFormFile file)
        {
            if (file == null || file.Length == 0)
            {
                TempData["ErrorMessage"] = "Please select an Excel file.";
                return View("ImportExcel");
            }

            try
            {
                ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
                using var stream = file.OpenReadStream();
                using var package = new ExcelPackage(stream);
                var worksheet = package.Workbook.Worksheets.FirstOrDefault();
                if (worksheet?.Dimension == null)
                {
                    TempData["ErrorMessage"] = "Excel sheet is empty.";
                    return View("ImportExcel");
                }

                if (!TryFindFineImportHeader(worksheet, out var headerRow, out var headerMap)
                    || !headerMap.ContainsKey("projectname")
                    || !headerMap.ContainsKey("block")
                    || !headerMap.ContainsKey("houseno")
                    || !headerMap.ContainsKey("finetype"))
                {
                    TempData["ErrorMessage"] =
                        "Could not find required headers. Expected: PROJECT, BLOCK, House/Shop No, Type of Violation, Fine Amount.";
                    return View("ImportExcel");
                }

                var preview = await BuildFineImportPreviewAsync(worksheet, headerRow, headerMap, file.FileName);
                HttpContext.Session.SetString(
                    FineImportPreviewSessionKey,
                    System.Text.Json.JsonSerializer.Serialize(preview));

                return View("ImportExcel", preview);
            }
            catch (Exception ex)
            {
                TempData["ErrorMessage"] = "Failed to read Excel: " + ex.Message;
                return View("ImportExcel");
            }
        }

        // GET: Fine/ExportImportPreviewExcel
        public IActionResult ExportImportPreviewExcel(string? scope = "all")
        {
            var json = HttpContext.Session.GetString(FineImportPreviewSessionKey);
            if (string.IsNullOrWhiteSpace(json))
            {
                TempData["ErrorMessage"] = "No preview data found. Please upload/preview the Excel first.";
                return RedirectToAction(nameof(ImportExcel));
            }

            FineImportPreviewViewModel? preview;
            try
            {
                preview = System.Text.Json.JsonSerializer.Deserialize<FineImportPreviewViewModel>(json);
            }
            catch
            {
                preview = null;
            }

            if (preview?.Rows == null || preview.Rows.Count == 0)
            {
                TempData["ErrorMessage"] = "Preview data is empty. Please upload/preview again.";
                return RedirectToAction(nameof(ImportExcel));
            }

            var rows = preview.Rows.OrderBy(r => r.ExcelRow).AsEnumerable();
            var onlyNotUploaded = string.Equals(scope, "notuploaded", StringComparison.OrdinalIgnoreCase);
            if (onlyNotUploaded)
                rows = rows.Where(r => !string.Equals(r.Status, "Ready", StringComparison.OrdinalIgnoreCase));

            var list = rows.ToList();
            if (list.Count == 0)
            {
                TempData["ErrorMessage"] = onlyNotUploaded
                    ? "No 'will not upload' rows to export."
                    : "No preview rows to export.";
                return RedirectToAction(nameof(ImportExcel));
            }

            ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
            using var package = new ExcelPackage();
            var ws = package.Workbook.Worksheets.Add("Fine Import Preview");

            var headers = new[]
            {
                "Sr", "Excel Row", "Status", "Issue / Reason", "House/Shop",
                "Project", "Month", "Year", "Block", "BT No", "Customer",
                "Department", "Violation", "Amount", "Date of Violation", "Comments"
            };
            for (var c = 0; c < headers.Length; c++)
                ws.Cells[1, c + 1].Value = headers[c];

            using (var headerRange = ws.Cells[1, 1, 1, headers.Length])
            {
                headerRange.Style.Font.Bold = true;
            }

            static string StatusLabel(string? status) => status switch
            {
                "Ready" => "Will Upload",
                "Skip" => "Will NOT Upload",
                "NoMatch" => "Will NOT Upload",
                "Fail" => "Will NOT Upload",
                _ => status ?? ""
            };

            var rowIdx = 2;
            foreach (var r in list)
            {
                var willUpload = string.Equals(r.Status, "Ready", StringComparison.OrdinalIgnoreCase);
                var issue = willUpload
                    ? "OK — will upload"
                    : (string.IsNullOrWhiteSpace(r.Message) ? StatusLabel(r.Status) : r.Message);

                ws.Cells[rowIdx, 1].Value = r.SrNo;
                ws.Cells[rowIdx, 2].Value = r.ExcelRow;
                ws.Cells[rowIdx, 3].Value = StatusLabel(r.Status);
                ws.Cells[rowIdx, 4].Value = issue;
                ws.Cells[rowIdx, 5].Value = r.HouseNo;
                ws.Cells[rowIdx, 6].Value = r.ProjectName;
                ws.Cells[rowIdx, 7].Value = r.FineMonth;
                ws.Cells[rowIdx, 8].Value = r.FineYear;
                ws.Cells[rowIdx, 9].Value = r.Block;
                ws.Cells[rowIdx, 10].Value = r.BTNo;
                ws.Cells[rowIdx, 11].Value = r.CustomerName;
                ws.Cells[rowIdx, 12].Value = r.Department;
                ws.Cells[rowIdx, 13].Value = r.FineType;
                ws.Cells[rowIdx, 14].Value = r.FineAmount;
                ws.Cells[rowIdx, 15].Value = r.DateFine == default ? "" : r.DateFine.ToString("dd-MMM-yyyy");
                ws.Cells[rowIdx, 16].Value = r.Comments;
                rowIdx++;
            }

            ws.Cells[ws.Dimension.Address].AutoFitColumns();

            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var fileName = onlyNotUploaded
                ? $"FineImport_NotUploaded_{stamp}.xlsx"
                : $"FineImport_Preview_{stamp}.xlsx";

            return File(
                package.GetAsByteArray(),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                fileName);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ConfirmImportExcel()
        {
            var json = HttpContext.Session.GetString(FineImportPreviewSessionKey);
            if (string.IsNullOrWhiteSpace(json))
            {
                TempData["ErrorMessage"] = "No preview data found. Please upload the Excel again.";
                return View("ImportExcel");
            }

            FineImportPreviewViewModel? preview;
            try
            {
                preview = System.Text.Json.JsonSerializer.Deserialize<FineImportPreviewViewModel>(json);
            }
            catch
            {
                preview = null;
            }

            if (preview?.Rows == null || preview.Rows.Count == 0)
            {
                TempData["ErrorMessage"] = "Preview data is empty. Please upload again.";
                return View("ImportExcel");
            }

            var userName = HttpContext.Session.GetString("UserName")
                           ?? HttpContext.Session.GetString("Username")
                           ?? User.Identity?.Name
                           ?? "System";

            var result = new FineImportResultViewModel();
            var toInsert = new List<Fine>();

            foreach (var row in preview.Rows)
            {
                if (!string.Equals(row.Status, "Ready", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.Equals(row.Status, "Skip", StringComparison.OrdinalIgnoreCase))
                    {
                        result.Skipped++;
                        result.AlreadyUploadedExcelRows.Add(row.ExcelRow);
                    }
                    else if (string.Equals(row.Status, "NoMatch", StringComparison.OrdinalIgnoreCase))
                    {
                        result.Failed++;
                        result.NoMatchExcelRows.Add(row.ExcelRow);
                    }
                    else
                    {
                        result.Failed++;
                    }

                    if (!string.IsNullOrWhiteSpace(row.Message))
                        result.Messages.Add($"Excel row {row.ExcelRow}: {row.Message}");
                    continue;
                }

                var fineType = (row.FineType ?? "").Trim();
                var comments = row.Comments?.Trim();
                // Keep full violation text: FineType nvarchar(500); overflow goes to Comments.
                if (fineType.Length > 500)
                {
                    var overflow = fineType;
                    fineType = Truncate(fineType, 500)!;
                    comments = string.IsNullOrWhiteSpace(comments)
                        ? overflow
                        : $"{comments} | {overflow}";
                }

                toInsert.Add(new Fine
                {
                    BTNo = Truncate(row.BTNo, 50) ?? "",
                    ProjectName = Truncate(row.ProjectName, 100) ?? "",
                    CustomerName = Truncate(row.CustomerName, 100) ?? "",
                    Block = Truncate(row.Block, 100) ?? "",
                    Sector = Truncate(row.Sector, 50) ?? "",
                    FineMonth = Truncate(row.FineMonth ?? DateTime.Now.ToString("MMMM"), 20) ?? "",
                    FineYear = row.FineYear <= 0 ? DateTime.Now.Year : row.FineYear,
                    DateFine = row.DateFine == default ? DateTime.Now.Date : row.DateFine.Date,
                    Department = Truncate(row.Department, 100) ?? "",
                    FineType = Truncate(fineType, 500) ?? "",
                    FineCategory = Truncate(row.FineCategory, 50),
                    FineService = Truncate(row.FineService ?? "Maintenance", 100) ?? "Maintenance",
                    FineAmount = row.FineAmount,
                    WaivedAmount = row.WaivedAmount,
                    AdjustmentAmount = row.AdjustmentAmount,
                    FineToCharge = row.FineToCharge,
                    Comments = comments,
                    FineEnteredBy = Truncate(userName, 100),
                    FineEnterDate = DateTime.Now.Date
                });
            }

            // Keep Excel row numbers aligned with inserts for result reporting.
            var readyRows = preview.Rows
                .Where(r => string.Equals(r.Status, "Ready", StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (toInsert.Count > 0)
            {
                // Save one-by-one so we can report exact Excel rows that failed to save.
                for (var i = 0; i < toInsert.Count; i++)
                {
                    var fine = toInsert[i];
                    var excelRow = i < readyRows.Count ? readyRows[i].ExcelRow : 0;
                    try
                    {
                        _dbContext.Fine.Add(fine);
                        await _dbContext.SaveChangesAsync();
                        result.Inserted++;
                        if (excelRow > 0)
                            result.InsertedExcelRows.Add(excelRow);
                    }
                    catch (Exception rowEx)
                    {
                        _dbContext.ChangeTracker.Clear();
                        result.Failed++;
                        result.Messages.Add(
                            $"Excel row {excelRow} (BTNo {fine.BTNo}): save failed — {rowEx.InnerException?.Message ?? rowEx.Message}");
                    }
                }
            }

            HttpContext.Session.Remove(FineImportPreviewSessionKey);
            TempData["SuccessMessage"] =
                $"Import finished. Inserted {result.Inserted}, already uploaded {result.Skipped}, no match {result.NoMatchExcelRows.Count}, failed {result.Failed - result.NoMatchExcelRows.Count}.";
            ViewBag.ImportResult = result;
            // Keep unmatched / already-uploaded detail visible after confirm
            ViewBag.LastPreview = preview;
            return View("ImportExcel");
        }

        private async Task<FineImportPreviewViewModel> BuildFineImportPreviewAsync(
            ExcelWorksheet worksheet,
            int headerRow,
            Dictionary<string, int> headerMap,
            string? fileName)
        {
            var preview = new FineImportPreviewViewModel { FileName = fileName };
            var rowCount = worksheet.Dimension!.End.Row;
            var now = DateTime.Now;

            var customerLookup = await BuildMaintenanceCustomerLookupAsync();
            var existingFineKeys = await LoadExistingFineKeysAsync();

            for (var row = headerRow + 1; row <= rowCount; row++)
            {
                string Cell(string key) => GetFineImportCell(worksheet, row, headerMap, key);

                var projectName = NullIfEmpty(Cell("projectname"));
                var block = NullIfEmpty(Cell("block"));
                var houseNo = NullIfEmpty(Cell("houseno"));
                var fineType = NullIfEmpty(Cell("finetype"));
                var department = NullIfEmpty(Cell("department"));
                var amountText = Cell("fineamount");
                var monthText = NullIfEmpty(Cell("finemonth"));
                var yearText = Cell("fineyear");

                if (projectName == null && block == null && houseNo == null
                    && fineType == null && department == null && string.IsNullOrWhiteSpace(amountText)
                    && monthText == null && string.IsNullOrWhiteSpace(yearText))
                {
                    continue;
                }

                preview.TotalRows++;
                var dateFine = ParseDateOrDefault(Cell("datefine"), now.Date);
                var fineAmount = ParseIntOrDefault(amountText, 0);
                var fineMonth = NormalizeFineMonth(monthText)
                                ?? dateFine.ToString("MMMM", CultureInfo.InvariantCulture);
                var fineYear = ParseIntOrDefault(yearText, 0);
                if (fineYear <= 0)
                    fineYear = dateFine.Year;

                var item = new FineImportPreviewRow
                {
                    ExcelRow = row,
                    SrNo = NullIfEmpty(Cell("srno")),
                    HouseNo = houseNo,
                    ProjectName = projectName,
                    Block = block,
                    FineMonth = fineMonth,
                    FineYear = fineYear,
                    DateFine = dateFine,
                    Department = department,
                    FineType = fineType,
                    FineService = "Maintenance",
                    FineAmount = fineAmount,
                    WaivedAmount = 0,
                    AdjustmentAmount = 0,
                    FineToCharge = fineAmount,
                    Comments = NullIfEmpty(Cell("comments"))
                };

                if (string.IsNullOrWhiteSpace(item.ProjectName)
                    || string.IsNullOrWhiteSpace(item.Block)
                    || string.IsNullOrWhiteSpace(item.HouseNo)
                    || string.IsNullOrWhiteSpace(item.FineType))
                {
                    item.Status = "Fail";
                    item.Message = "PROJECT, BLOCK, House/Shop No and Type of Violation are required";
                    preview.FailCount++;
                    preview.Rows.Add(item);
                    continue;
                }

                if (string.IsNullOrWhiteSpace(item.FineMonth) || item.FineYear <= 0)
                {
                    item.Status = "Fail";
                    item.Message = "Fine Month and Fine Year are required";
                    preview.FailCount++;
                    preview.Rows.Add(item);
                    continue;
                }

                if (fineAmount <= 0)
                {
                    item.Status = "Fail";
                    item.Message = "Fine Amount must be greater than 0";
                    preview.FailCount++;
                    preview.Rows.Add(item);
                    continue;
                }

                var key = BuildCustomerMatchKey(item.ProjectName, item.Block, item.HouseNo);
                if (!customerLookup.TryGetValue(key, out var customer))
                {
                    item.Status = "NoMatch";
                    item.Message =
                        $"No customer match — add manually. Project '{item.ProjectName}', Block '{item.Block}', House '{item.HouseNo}'";
                    preview.NoMatchCount++;
                    preview.Rows.Add(item);
                    continue;
                }

                item.BTNo = customer.BtNo;
                item.CustomerName = customer.CustomerName;
                item.Sector = customer.Sector ?? "";
                item.ProjectName = customer.ProjectName ?? item.ProjectName;
                item.Block = customer.Block ?? item.Block;

                var dupKey = BuildFineDuplicateKey(
                    item.BTNo, item.FineMonth, item.FineYear, item.FineType, item.FineAmount, item.DateFine);
                if (existingFineKeys.Contains(dupKey))
                {
                    item.Status = "Skip";
                    item.Message = "Already uploaded";
                    preview.SkipCount++;
                    preview.Rows.Add(item);
                    continue;
                }

                item.Status = "Ready";
                preview.ReadyCount++;
                // Prevent duplicates within the same Excel file
                existingFineKeys.Add(dupKey);
                preview.Rows.Add(item);
            }

            return preview;
        }

        private async Task<HashSet<string>> LoadExistingFineKeysAsync()
        {
            var rows = await _dbContext.Fine
                .AsNoTracking()
                .Select(f => new
                {
                    f.BTNo,
                    f.FineMonth,
                    f.FineYear,
                    f.FineType,
                    f.FineAmount,
                    f.DateFine
                })
                .ToListAsync();

            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in rows)
            {
                keys.Add(BuildFineDuplicateKey(
                    f.BTNo,
                    f.FineMonth,
                    f.FineYear,
                    f.FineType,
                    f.FineAmount ?? 0,
                    f.DateFine));
            }

            return keys;
        }

        private static string BuildFineDuplicateKey(
            string? btNo,
            string? fineMonth,
            int fineYear,
            string? fineType,
            int fineAmount,
            DateTime dateFine)
        {
            var month = NormalizeFineMonth(fineMonth) ?? (fineMonth ?? "").Trim();
            var type = (fineType ?? "").Trim();
            return $"{(btNo ?? "").Trim()}|{month}|{fineYear}|{type}|{fineAmount}|{dateFine:yyyy-MM-dd}";
        }

        private static string? NormalizeFineMonth(string? month)
        {
            if (string.IsNullOrWhiteSpace(month))
                return null;

            month = month.Trim();
            if (DateTime.TryParseExact(
                    month,
                    new[] { "MMMM", "MMM", "MM", "M" },
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var dt))
            {
                return dt.ToString("MMMM", CultureInfo.InvariantCulture);
            }

            if (int.TryParse(month, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
                && n is >= 1 and <= 12)
            {
                return CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(n);
            }

            // Title-case free text month names
            return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(month.ToLowerInvariant());
        }

        private async Task<Dictionary<string, FineImportCustomerInfo>> BuildMaintenanceCustomerLookupAsync()
        {
            var customers = await _dbContext.CustomersMaintenance
                .AsNoTracking()
                .Where(c => c.Project != null && c.Project != ""
                            && c.Block != null && c.Block != ""
                            && c.PloNo != null && c.PloNo != "")
                .Select(c => new
                {
                    c.BTNo,
                    c.BTNoMaintenance,
                    c.Project,
                    c.Block,
                    c.PloNo,
                    c.CustomerName,
                    c.Sector
                })
                .ToListAsync();

            var lookup = new Dictionary<string, FineImportCustomerInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in customers)
            {
                var bt = !string.IsNullOrWhiteSpace(c.BTNoMaintenance) ? c.BTNoMaintenance : c.BTNo;
                if (string.IsNullOrWhiteSpace(bt))
                    continue;

                var info = new FineImportCustomerInfo
                {
                    BtNo = bt.Trim(),
                    ProjectName = c.Project!.Trim(),
                    Block = c.Block!.Trim(),
                    CustomerName = (c.CustomerName ?? "").Trim(),
                    Sector = c.Sector?.Trim()
                };

                var key = BuildCustomerMatchKey(c.Project, c.Block, c.PloNo);
                if (!lookup.ContainsKey(key))
                    lookup[key] = info;
            }

            return lookup;
        }

        private sealed class FineImportCustomerInfo
        {
            public string BtNo { get; set; } = "";
            public string ProjectName { get; set; } = "";
            public string Block { get; set; } = "";
            public string CustomerName { get; set; } = "";
            public string? Sector { get; set; }
        }

        private static string BuildCustomerMatchKey(string? project, string? block, string? houseNo) =>
            $"{(project ?? "").Trim()}|{(block ?? "").Trim()}|{(houseNo ?? "").Trim()}";

        private static bool TryFindFineImportHeader(
            ExcelWorksheet worksheet,
            out int headerRow,
            out Dictionary<string, int> headerMap)
        {
            headerRow = 1;
            headerMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var maxScan = Math.Min(worksheet.Dimension!.End.Row, 15);

            for (var row = 1; row <= maxScan; row++)
            {
                var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var colCount = worksheet.Dimension.End.Column;
                for (var col = 1; col <= colCount; col++)
                {
                    var header = worksheet.Cells[row, col].Text?.Trim();
                    if (string.IsNullOrWhiteSpace(header))
                        continue;

                    var key = NormalizeFineImportHeader(header);
                    if (string.IsNullOrEmpty(key) || map.ContainsKey(key))
                        continue;
                    map[key] = col;
                }

                if (map.ContainsKey("projectname")
                    && map.ContainsKey("block")
                    && map.ContainsKey("houseno")
                    && map.ContainsKey("finetype"))
                {
                    headerRow = row;
                    headerMap = map;
                    return true;
                }
            }

            return false;
        }

        private static string NormalizeFineImportHeader(string header)
        {
            var compact = new string(header
                .Trim()
                .ToLowerInvariant()
                .Where(c => char.IsLetterOrDigit(c))
                .ToArray());

            return compact switch
            {
                "srno" or "sr" or "sno" or "serialno" => "srno",
                "project" or "projectname" => "projectname",
                "month" or "finemonth" or "billingmonth" => "finemonth",
                "year" or "fineyear" or "billingyear" => "fineyear",
                "department" or "dept" => "department",
                "comments" or "comment" or "remarks" => "comments",
                "dateofviolation" or "datefine" or "finedate" or "violationdate" or "date" => "datefine",
                "houseshopno" or "houseno" or "shopno" or "plotno" or "plono" or "house" => "houseno",
                "block" => "block",
                "typeofviolation" or "violation" or "finetype" or "type" => "finetype",
                "fineamount" or "amount" => "fineamount",
                "btno" or "bt" or "btnumber" or "barcode" => "btno",
                "customername" or "name" or "customer" => "customername",
                "sector" => "sector",
                "fineservice" or "service" => "fineservice",
                _ => compact
            };
        }

        private static string GetFineImportCell(
            ExcelWorksheet worksheet,
            int row,
            Dictionary<string, int> headerMap,
            string normalizedKey)
        {
            if (!headerMap.TryGetValue(normalizedKey, out var col))
                return string.Empty;

            var cell = worksheet.Cells[row, col];
            if (cell.Value is DateTime dt)
                return dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            // Whole numbers for house no / amounts / sr (avoid 446.0 or scientific text)
            if (cell.Value is double d
                && normalizedKey is "houseno" or "fineamount" or "srno" or "btno" or "fineyear"
                && !double.IsNaN(d) && !double.IsInfinity(d)
                && Math.Abs(d % 1) < 1e-9
                && d >= long.MinValue && d <= long.MaxValue)
            {
                return Convert.ToInt64(Math.Round(d, MidpointRounding.AwayFromZero))
                    .ToString(CultureInfo.InvariantCulture);
            }

            if (cell.Value is decimal m
                && normalizedKey is "houseno" or "fineamount" or "srno" or "fineyear"
                && m == decimal.Truncate(m))
            {
                return decimal.Truncate(m).ToString("0", CultureInfo.InvariantCulture);
            }

            var text = cell.Text?.Trim() ?? string.Empty;
            if (text.IndexOf('E', StringComparison.OrdinalIgnoreCase) >= 0
                && decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var sci))
            {
                return sci == decimal.Truncate(sci)
                    ? decimal.Truncate(sci).ToString("0", CultureInfo.InvariantCulture)
                    : sci.ToString(CultureInfo.InvariantCulture);
            }

            return text;
        }

        private static string? NullIfEmpty(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static string? Truncate(string? value, int maxLen)
        {
            if (value == null)
                return null;
            value = value.Trim();
            if (value.Length == 0)
                return value;
            return value.Length <= maxLen ? value : value[..maxLen];
        }

        private static int ParseIntOrDefault(string? text, int fallback)
        {
            if (string.IsNullOrWhiteSpace(text))
                return fallback;
            if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
                return n;
            if (decimal.TryParse(text.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var d))
                return (int)Math.Round(d, MidpointRounding.AwayFromZero);
            return fallback;
        }

        private static DateTime ParseDateOrDefault(string? text, DateTime fallback)
        {
            if (string.IsNullOrWhiteSpace(text))
                return fallback;
            if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var dt))
                return dt.Date;
            if (DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out dt))
                return dt.Date;
            return fallback;
        }
    }
}
