// Controllers/SSQCustomersController.cs
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using BMSBT.Models;
using BMSBT.Services;
using BMSBT.ViewModels;
using OfficeOpenXml;

using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using X.PagedList;
using X.PagedList.Extensions;

namespace BMSBT.Controllers
{
    public class SSQCustomersController : Controller
    {
        private const string ECustomerSearchSessionKey = "SSQ_ECustomerSearch";
        private const string MCustomerSearchSessionKey = "SSQ_MCustomerSearch";
        private const int CustomerPageSize = 20;

        private readonly BmsbtContext _context;
        private readonly IAuditLogService _auditLogService;
        private readonly IMaintenanceCancellationListService _cancellationListService;

        public SSQCustomersController(
            BmsbtContext context,
            IAuditLogService auditLogService,
            IMaintenanceCancellationListService cancellationListService)
        {
            _context = context;
            _auditLogService = auditLogService;
            _cancellationListService = cancellationListService;
        }

        // GET: SSQCustomers
        public async Task<IActionResult> Index(string customerType = "E")
        {
            if (HttpContext.Session.GetString("UserName") == null)
            {
                return RedirectToAction("Index", "Login");
            }

            ViewBag.Username = HttpContext.Session.GetString("UserName");
            ViewBag.LoginTime = HttpContext.Session.GetString("LoginTime");
            ViewData["DashboardFormAction"] = "Index";

            try
            {
                var model = await BuildCustomersDashboardAsync(customerType);
                return View(model);
            }
            catch (Exception ex)
            {
                ViewBag.ErrorMessage = "Error loading dashboard data: " + ex.Message;
                return View(new CustomersDashboardViewModel { CustomerType = "E" });
            }
        }

        public async Task<IActionResult> List(string searchString, string sortOrder, int page = 1, int pageSize = 10)
        {
            ViewData["CurrentSort"] = sortOrder;
            ViewData["NameSortParm"] = string.IsNullOrEmpty(sortOrder) ? "name_desc" : "";
            ViewData["BtnoSortParm"] = sortOrder == "btno" ? "btno_desc" : "btno"; // CHANGED: CustomerNoSortParm to BtnoSortParm
            ViewData["CurrentFilter"] = searchString;

            var customers = from c in _context.CustomersDetails
                            select c;

            if (!string.IsNullOrEmpty(searchString))
            {
                customers = customers.Where(c =>
                    (c.Btno != null && c.Btno.Contains(searchString)) ||      // CHANGED: c.CustomerNo to c.Btno
                    (c.CustomerName != null && c.CustomerName.Contains(searchString)) ||
                    (c.Cnicno != null && c.Cnicno.Contains(searchString)) ||
                    (c.MobileNo != null && c.MobileNo.Contains(searchString)) ||
                    (c.City != null && c.City.Contains(searchString)) ||
                    (c.Sector != null && c.Sector.Contains(searchString)) ||
                    (c.Block != null && c.Block.Contains(searchString)) ||
                    (c.PloNo != null && c.PloNo.Contains(searchString)));
            }

            switch (sortOrder)
            {
                case "name_desc":
                    customers = customers.OrderByDescending(c => c.CustomerName);
                    break;
                case "btno":                                      // CHANGED: "customerNo" to "btno"
                    customers = customers.OrderBy(c => c.Btno);   // CHANGED: c.CustomerNo to c.Btno
                    break;
                case "btno_desc":                                 // CHANGED: "customerNo_desc" to "btno_desc"
                    customers = customers.OrderByDescending(c => c.Btno); // CHANGED: c.CustomerNo to c.Btno
                    break;
                default:
                    customers = customers.OrderBy(c => c.Uid);
                    break;
            }

            var totalRecords = await customers.CountAsync();
            var totalPages = (int)Math.Ceiling(totalRecords / (double)pageSize);

            var paginatedCustomers = await customers
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            ViewData["TotalPages"] = totalPages;
            ViewData["CurrentPage"] = page;
            ViewData["PageSize"] = pageSize;

            return View(paginatedCustomers);
        }

        // GET: SSQCustomers/Details/5
        public async Task<IActionResult> Details(int? id)
        {
            var redirect = RequireLogin();
            if (redirect != null)
            {
                return redirect;
            }

            if (id == null)
            {
                return NotFound();
            }

            var customersDetail = await _context.CustomersDetails
                .FirstOrDefaultAsync(m => m.Uid == id);

            if (customersDetail == null)
            {
                return NotFound();
            }

            return View(customersDetail);
        }

        // GET: SSQCustomers/Create
        public IActionResult Create()
        {
            var redirect = RequireLogin();
            if (redirect != null)
            {
                return redirect;
            }

            return View();
        }

        // POST: SSQCustomers/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create([Bind("CustomerNo,Btno,CustomerName,GeneratedMonthYear,LocationSeqNo,Cnicno,FatherName,InstalledOn,MobileNo,TelephoneNo,MeterType,Ntnnumber,City,Project,SubProject,TariffName,BankNo,BtnoMaintenance,Category,Block,PlotType,Size,Sector,PloNo,BillStatusMaint,BillStatus,BillGenerationStatus,History,MeterNo,FurtherTax,SalesTax,ExtraTax,IncomeTax")] CustomersDetail customersDetail)
        {
            if (ModelState.IsValid)
            {
                _context.Add(customersDetail);
                HttpContext.Items["SkipEfAudit"] = true;
                try
                {
                    await _context.SaveChangesAsync();
                }
                finally
                {
                    HttpContext.Items.Remove("SkipEfAudit");
                }

                await _auditLogService.LogAsync(
                    CustomerAuditHelper.ECustomerTable,
                    "INSERT",
                    CustomerAuditHelper.GetElectricityRecordId(customersDetail),
                    null,
                    CustomerAuditHelper.CreateElectricitySnapshot(customersDetail),
                    CustomerAuditHelper.ECustomerModule);

                TempData["SuccessMessage"] = "Customer created successfully!";
                return RedirectToAction(nameof(ECustomers));
            }
            return View(customersDetail);
        }

        // GET: SSQCustomers/Edit/5
        public async Task<IActionResult> Edit(int? id)
        {
            var redirect = RequireLogin();
            if (redirect != null)
            {
                return redirect;
            }

            if (id == null)
            {
                return NotFound();
            }

            var customersDetail = await _context.CustomersDetails.FindAsync(id);
            if (customersDetail == null)
            {
                return NotFound();
            }
            return View(customersDetail);
        }

        // POST: SSQCustomers/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, [Bind("Uid,CustomerNo,Btno,CustomerName,GeneratedMonthYear,LocationSeqNo,Cnicno,FatherName,InstalledOn,MobileNo,TelephoneNo,MeterType,Ntnnumber,City,Project,SubProject,TariffName,TariffType,BankNo,BtnoMaintenance,Category,Block,PlotType,Size,Sector,PloNo,BillStatusMaint,BillStatus,BillGenerationStatus,History,MeterNo,FurtherTax,SalesTax,ExtraTax,IncomeTax,MF,DeferredAmount")] CustomersDetail customersDetail)
        {
            if (id != customersDetail.Uid)
            {
                return NotFound();
            }

            // Read-only on Edit form — not posted; ignore validation for these
            ModelState.Remove(nameof(CustomersDetail.CustomerNo));
            ModelState.Remove(nameof(CustomersDetail.Btno));
            ModelState.Remove(nameof(CustomersDetail.CustomerName));
            ModelState.Remove(nameof(CustomersDetail.Cnicno));
            ModelState.Remove(nameof(CustomersDetail.Ntnnumber));
            ModelState.Remove(nameof(CustomersDetail.BillStatus));
            ModelState.Remove(nameof(CustomersDetail.BillStatusMaint));
            ModelState.Remove(nameof(CustomersDetail.BillGenerationStatus));
            ModelState.Remove(nameof(CustomersDetail.History));

            if (ModelState.IsValid)
            {
                try
                {
                    var existing = await _context.CustomersDetails.FindAsync(id);
                    if (existing == null)
                    {
                        return NotFound();
                    }

                    var oldSnapshot = CustomerAuditHelper.CreateElectricitySnapshot(existing);

                    // Only apply fields present on the Edit form — never wipe unbound columns to null.
                    // These fields are read-only on Edit and must not be overwritten.
                    FormPostedUpdateHelper.ApplyPostedProperties(
                        existing,
                        customersDetail,
                        Request.Form,
                        "CustomerNo",
                        "Btno",
                        "CustomerName",
                        "Cnicno",
                        "Ntnnumber",
                        "BillStatus",
                        "BillStatusMaint",
                        "BillGenerationStatus",
                        "History");

                    var newSnapshot = CustomerAuditHelper.CreateElectricitySnapshot(existing);
                    var (oldData, newData) = AuditDiffHelper.BuildDiff(oldSnapshot, newSnapshot);

                    HttpContext.Items["SkipEfAudit"] = true;
                    try
                    {
                        await _context.SaveChangesAsync();
                    }
                    finally
                    {
                        HttpContext.Items.Remove("SkipEfAudit");
                    }

                    if (oldData.Count > 0)
                    {
                        await _auditLogService.LogAsync(
                            CustomerAuditHelper.ECustomerTable,
                            "UPDATE",
                            CustomerAuditHelper.GetElectricityRecordId(existing),
                            oldData,
                            newData,
                            CustomerAuditHelper.ECustomerModule);
                    }

                    TempData["SuccessMessage"] = "Customer updated successfully!";
                }
                catch (DbUpdateConcurrencyException)
                {
                    if (!CustomersDetailExists(customersDetail.Uid))
                    {
                        return NotFound();
                    }
                    else
                    {
                        throw;
                    }
                }
                return RedirectToAction(nameof(ECustomers));
            }
            return View(customersDetail);
        }

        // GET: SSQCustomers/Delete/5
        //public async Task<IActionResult> Delete(int? id)
        //{
        //    if (id == null)
        //    {
        //        return NotFound();
        //    }

        //    var customersDetail = await _context.CustomersDetails
        //        .FirstOrDefaultAsync(m => m.Uid == id);

        //    if (customersDetail == null)
        //    {
        //        return NotFound();
        //    }

        //    return View(customersDetail);
        //}

        //// POST: SSQCustomers/Delete/5
        //[HttpPost, ActionName("Delete")]
        //[ValidateAntiForgeryToken]
        //public async Task<IActionResult> DeleteConfirmed(int id)
        //{
        //    var customersDetail = await _context.CustomersDetails.FindAsync(id);
        //    if (customersDetail != null)
        //    {
        //        _context.CustomersDetails.Remove(customersDetail);
        //        await _context.SaveChangesAsync();
        //        TempData["SuccessMessage"] = "Customer deleted successfully!";
        //    }
        //    return RedirectToAction(nameof(Index));
        //}

        private IActionResult? RequireLogin()
        {
            if (HttpContext.Session.GetString("UserName") == null)
            {
                return RedirectToAction("Index", "Login");
            }

            ViewBag.Username = HttpContext.Session.GetString("UserName");
            ViewBag.LoginTime = HttpContext.Session.GetString("LoginTime");
            return null;
        }

        private List<string> GetProjectOptions()
        {
            return SplitConfigValues("Project", "Projects");
        }

        /// <summary>
        /// Mohlanwal → SectorMohlanwal, Orchards → SectorOrchards.
        /// </summary>
        private static string? ResolveSectorConfigKey(string? project)
        {
            if (string.IsNullOrWhiteSpace(project))
                return null;

            var p = project.Trim();
            if (p.Equals("Mohlanwal", StringComparison.OrdinalIgnoreCase))
                return "SectorMohlanwal";
            if (p.Equals("Orchards", StringComparison.OrdinalIgnoreCase))
                return "SectorOrchards";

            return null;
        }

        private List<string> SplitConfigValues(params string[] configKeys)
        {
            var rawValues = _context.Configurations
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

        private void LoadSectorOptions(string? project, string? selectedValue = null)
        {
            var sectors = new List<string>();
            var configKey = ResolveSectorConfigKey(project);
            if (configKey != null)
                sectors = SplitConfigValues(configKey);

            if (!string.IsNullOrWhiteSpace(selectedValue)
                && !sectors.Any(s => string.Equals(s, selectedValue, StringComparison.OrdinalIgnoreCase)))
            {
                sectors.Insert(0, selectedValue.Trim());
            }

            ViewBag.SectorOptions = sectors
                .Select(v => new SelectListItem
                {
                    Text = v,
                    Value = v,
                    Selected = !string.IsNullOrEmpty(selectedValue)
                        && string.Equals(v, selectedValue, StringComparison.OrdinalIgnoreCase)
                })
                .ToList();
        }

        private void LoadSizeOptions(string? selectedValue = null)
        {
            var sizes = SplitConfigValues("Sizes");

            if (!string.IsNullOrWhiteSpace(selectedValue)
                && !sizes.Any(s => string.Equals(s, selectedValue, StringComparison.OrdinalIgnoreCase)))
            {
                sizes.Insert(0, selectedValue.Trim());
            }

            ViewBag.SizeOptions = sizes
                .Select(v => new SelectListItem
                {
                    Text = v,
                    Value = v,
                    Selected = !string.IsNullOrEmpty(selectedValue)
                        && string.Equals(v, selectedValue, StringComparison.OrdinalIgnoreCase)
                })
                .ToList();
        }

        private void LoadProjectOptions(string? selectedValue = null)
        {
            var projects = GetProjectOptions();

            if (!string.IsNullOrWhiteSpace(selectedValue)
                && !projects.Any(p => string.Equals(p, selectedValue, StringComparison.OrdinalIgnoreCase)))
            {
                projects.Insert(0, selectedValue.Trim());
            }

            ViewBag.ProjectOptions = projects
                .Select(v => new SelectListItem
                {
                    Text = v,
                    Value = v,
                    Selected = !string.IsNullOrEmpty(selectedValue)
                        && string.Equals(v, selectedValue, StringComparison.OrdinalIgnoreCase)
                })
                .ToList();
        }

        private void LoadCategoryOptions(string? selectedValue = null)
        {
            ViewBag.CategoryOptions = BuildConfigSelectList("PlotCategory", selectedValue);
        }

        private void LoadPlotStatusOptions(string? selectedValue = null)
        {
            ViewBag.PlotStatusOptions = BuildConfigSelectList("PlotStatus", selectedValue);
        }

        private List<SelectListItem> BuildConfigSelectList(string configKey, string? selectedValue = null)
        {
            var values = SplitConfigValues(configKey);

            if (!string.IsNullOrWhiteSpace(selectedValue)
                && !values.Any(v => string.Equals(v, selectedValue, StringComparison.OrdinalIgnoreCase)))
            {
                values.Insert(0, selectedValue.Trim());
            }

            return values
                .Select(v => new SelectListItem
                {
                    Text = v,
                    Value = v,
                    Selected = !string.IsNullOrEmpty(selectedValue)
                        && string.Equals(v, selectedValue, StringComparison.OrdinalIgnoreCase)
                })
                .ToList();
        }

        private void LoadMEditDropdowns(CustomersMaintenance customer)
        {
            LoadProjectOptions(customer.Project);
            LoadSectorOptions(customer.Project, customer.Sector);
            LoadSizeOptions(customer.Size);
            LoadCategoryOptions(customer.Category);
            LoadPlotStatusOptions(customer.PlotStatus);
        }

        [HttpGet]
        public IActionResult GetSectorsByProject(string? project)
        {
            var redirect = RequireLogin();
            if (redirect != null)
                return Unauthorized();

            var configKey = ResolveSectorConfigKey(project);
            var sectors = configKey == null
                ? new List<string>()
                : SplitConfigValues(configKey);

            return Json(new { success = true, configKey, sectors });
        }

        private CustomerSearchState GetSavedSearchState(string sessionKey)
        {
            var json = HttpContext.Session.GetString(sessionKey);
            if (string.IsNullOrWhiteSpace(json))
            {
                return new CustomerSearchState();
            }

            return JsonSerializer.Deserialize<CustomerSearchState>(json) ?? new CustomerSearchState();
        }

        private void SaveSearchState(string sessionKey, string? project, string? sector, string? btNo, int? page, string? block = null)
        {
            var state = new CustomerSearchState
            {
                Project = project,
                Sector = sector,
                Block = block,
                BtNo = btNo,
                Page = page ?? 1
            };

            HttpContext.Session.SetString(sessionKey, JsonSerializer.Serialize(state));
        }

        private List<string> GetEBlocks(string? project)
        {
            var query = _context.CustomersDetails.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(project))
            {
                query = query.Where(c => c.Project == project);
            }

            return query
                .Select(c => c.Block)
                .Where(b => b != null && b != "")
                .Distinct()
                .OrderBy(b => b)
                .ToList()!;
        }

        private List<string> GetMBlocks(string? project)
        {
            var query = _context.CustomersMaintenance.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(project))
            {
                query = query.Where(c => c.Project == project);
            }

            return query
                .Select(c => c.Block)
                .Where(b => b != null && b != "")
                .Distinct()
                .OrderBy(b => b)
                .ToList()!;
        }

        private IQueryable<CustomersDetail> BuildECustomersQuery(string? project, string? block, string? btNo)
        {
            var query = _context.CustomersDetails.AsQueryable();

            if (!string.IsNullOrWhiteSpace(project))
            {
                query = query.Where(c => c.Project == project);
            }

            if (!string.IsNullOrWhiteSpace(block))
            {
                query = query.Where(c => c.Block == block);
            }

            if (!string.IsNullOrWhiteSpace(btNo))
            {
                var term = btNo.Trim();
                query = query.Where(c =>
                    (c.Btno != null && c.Btno.Contains(term)) ||
                    (c.PloNo != null && c.PloNo.Contains(term)));
            }

            return query
                .OrderBy(c => c.Project)
                .ThenBy(c => c.Block)
                .ThenBy(c => c.Btno);
        }

        private IQueryable<CustomersMaintenance> BuildMCustomersQuery(string? project, string? block, string? btNo)
        {
            // Hide customers that are on the active Cancellation List (manage them from Cancellation List page).
            var query = _context.CustomersMaintenance
                .AsQueryable()
                .WhereNotOnCancellationList(_context);

            if (!string.IsNullOrWhiteSpace(project))
            {
                query = query.Where(c => c.Project == project);
            }

            if (!string.IsNullOrWhiteSpace(block))
            {
                query = query.Where(c => c.Block == block);
            }

            if (!string.IsNullOrWhiteSpace(btNo))
            {
                var term = btNo.Trim();
                query = query.Where(c =>
                    (c.BTNo != null && c.BTNo.Contains(term)) ||
                    (c.BTNoMaintenance != null && c.BTNoMaintenance.Contains(term)) ||
                    (c.PloNo != null && c.PloNo.Contains(term)));
            }

            return query
                .OrderBy(c => c.Project)
                .ThenBy(c => c.Block)
                .ThenBy(c => c.BTNo);
        }

        public IActionResult ECustomers()
        {
            var redirect = RequireLogin();
            if (redirect != null)
            {
                return redirect;
            }

            var saved = GetSavedSearchState(ECustomerSearchSessionKey);
            var model = new SSQECustomerFilterViewModel
            {
                Projects = GetProjectOptions(),
                Blocks = GetEBlocks(saved.Project),
                SelectedProject = saved.Project,
                SelectedBlock = saved.Block,
                SearchBtNo = saved.BtNo,
                CurrentPage = saved.Page,
                Customers = saved.HasFilters
                    ? BuildECustomersQuery(saved.Project, saved.Block, saved.BtNo).ToPagedList(saved.Page, CustomerPageSize)
                    : new List<CustomersDetail>().ToPagedList(1, CustomerPageSize)
            };

            return View(model);
        }

        [HttpGet]
        public JsonResult GetEBlocksByProject(string project)
        {
            return Json(GetEBlocks(project));
        }

        [HttpGet]
        public PartialViewResult FilterECustomers(string project, string block, string btNo, int? page)
        {
            SaveSearchState(ECustomerSearchSessionKey, project, null, btNo, page, block);

            var pageNumber = page ?? 1;
            var customers = BuildECustomersQuery(project, block, btNo)
                .ToPagedList(pageNumber, CustomerPageSize);

            return PartialView("_ECustomersGrid", customers);
        }

        public IActionResult MCustomers()
        {
            var redirect = RequireLogin();
            if (redirect != null)
            {
                return redirect;
            }

            var saved = GetSavedSearchState(MCustomerSearchSessionKey);
            var model = new SSQMCustomerFilterViewModel
            {
                Projects = GetProjectOptions(),
                Blocks = GetMBlocks(saved.Project),
                SelectedProject = saved.Project,
                SelectedBlock = saved.Block,
                SearchBtNo = saved.BtNo,
                CurrentPage = saved.Page,
                Customers = saved.HasFilters
                    ? BuildMCustomersQuery(saved.Project, saved.Block, saved.BtNo).ToPagedList(saved.Page, CustomerPageSize)
                    : new List<CustomersMaintenance>().ToPagedList(1, CustomerPageSize)
            };

            return View(model);
        }

        [HttpGet]
        public JsonResult GetMBlocksByProject(string project)
        {
            return Json(GetMBlocks(project));
        }

        [HttpGet]
        public PartialViewResult FilterMCustomers(string project, string block, string btNo, int? page)
        {
            SaveSearchState(MCustomerSearchSessionKey, project, null, btNo, page, block);

            var pageNumber = page ?? 1;
            var customers = BuildMCustomersQuery(project, block, btNo)
                .ToPagedList(pageNumber, CustomerPageSize);

            return PartialView("_MCustomersGrid", customers);
        }

        // GET: SSQCustomers/ECustomerHistory
        public async Task<IActionResult> ECustomerHistory(string? btNo)
        {
            var redirect = RequireLogin();
            if (redirect != null)
            {
                return redirect;
            }

            return View("CustomerBillHistory", await BuildElectricityBillHistoryAsync(btNo));
        }

        // GET: SSQCustomers/MCustomerHistory
        public async Task<IActionResult> MCustomerHistory(string? btNo)
        {
            var redirect = RequireLogin();
            if (redirect != null)
            {
                return redirect;
            }

            return View("CustomerBillHistory", await BuildMaintenanceBillHistoryAsync(btNo));
        }

        private const string ECustomerImportPreviewSessionKey = "SSQ_ECustomerImportPreview";
        private const string MCustomerImportPreviewSessionKey = "SSQ_MCustomerImportPreview";

        // GET: SSQCustomers/ImportECustomers
        public IActionResult ImportECustomers()
        {
            var redirect = RequireLogin();
            if (redirect != null)
                return redirect;

            return View();
        }

        // GET: template = Customers Electricity.xlsx format
        public IActionResult DownloadECustomerImportTemplate()
        {
            var redirect = RequireLogin();
            if (redirect != null)
                return redirect;

            var path = Path.Combine(
                Directory.GetCurrentDirectory(),
                "wwwroot",
                "templates",
                "Customers_Electricity.xlsx");

            if (!System.IO.File.Exists(path))
            {
                TempData["ErrorMessage"] = "Template file was not found on the server.";
                return RedirectToAction(nameof(ImportECustomers));
            }

            return PhysicalFile(
                path,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "Customers_Electricity.xlsx");
        }

        /// <summary>Parse Electricity Excel and show preview — does not insert yet.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PreviewECustomers(IFormFile file)
        {
            var redirect = RequireLogin();
            if (redirect != null)
                return redirect;

            if (file == null || file.Length == 0)
            {
                TempData["ErrorMessage"] = "Please select a valid Excel file (.xlsx).";
                return View("ImportECustomers");
            }

            var ext = Path.GetExtension(file.FileName)?.ToLowerInvariant();
            if (ext is not (".xlsx" or ".xls"))
            {
                TempData["ErrorMessage"] = "Only Excel files (.xlsx / .xls) are allowed.";
                return View("ImportECustomers");
            }

            try
            {
                ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
                using var stream = new MemoryStream();
                await file.CopyToAsync(stream);
                using var package = new ExcelPackage(stream);
                var worksheet = package.Workbook.Worksheets.FirstOrDefault();
                if (worksheet?.Dimension == null)
                {
                    TempData["ErrorMessage"] = "Excel sheet is empty.";
                    return View("ImportECustomers");
                }

                var headerRow = FindECustomerHeaderRow(worksheet);
                if (headerRow <= 0)
                {
                    TempData["ErrorMessage"] =
                        "Could not find header row. Expected columns like Block, Name, House No., Project Name, Meter No (Customers Electricity.xlsx format).";
                    return View("ImportECustomers");
                }

                var headerMap = BuildExcelHeaderMap(worksheet, headerRow);
                if (!headerMap.ContainsKey("block") || !headerMap.ContainsKey("customername") || !headerMap.ContainsKey("plono"))
                {
                    TempData["ErrorMessage"] =
                        "Header row must include Block, Name and House No. Download the Customers Electricity template.";
                    return View("ImportECustomers");
                }

                var preview = await BuildECustomerImportPreviewAsync(worksheet, headerMap, headerRow, file.FileName);
                HttpContext.Session.SetString(
                    ECustomerImportPreviewSessionKey,
                    JsonSerializer.Serialize(preview.Rows.Where(r => r.Status == "Ready").ToList()));

                return View("ImportECustomers", preview);
            }
            catch (Exception ex)
            {
                TempData["ErrorMessage"] = $"Preview failed: {ex.Message}";
                return View("ImportECustomers");
            }
        }

        /// <summary>Confirm insert of previously previewed Ready E-Customer rows into CustomersDetail.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ConfirmImportECustomers()
        {
            var redirect = RequireLogin();
            if (redirect != null)
                return redirect;

            var json = HttpContext.Session.GetString(ECustomerImportPreviewSessionKey);
            if (string.IsNullOrWhiteSpace(json))
            {
                TempData["ErrorMessage"] = "No preview data found. Upload the Excel file again to preview.";
                return RedirectToAction(nameof(ImportECustomers));
            }

            List<ECustomerImportPreviewRow>? rows;
            try
            {
                rows = JsonSerializer.Deserialize<List<ECustomerImportPreviewRow>>(json);
            }
            catch
            {
                rows = null;
            }

            if (rows == null || rows.Count == 0)
            {
                TempData["ErrorMessage"] = "Preview contained no rows ready to import.";
                return RedirectToAction(nameof(ImportECustomers));
            }

            var result = new CustomerImportResultViewModel { Title = "Import E-Customers", Mode = "E" };
            var user = HttpContext.Session.GetString("UserName") ?? "System";
            var historyBase = $"[{DateTime.Now:dd-MMM-yyyy HH:mm}] Imported from Excel by {user}";

            var existingBtNos = new HashSet<string>(
                await _context.CustomersDetails.AsNoTracking()
                    .Where(c => c.Btno != null && c.Btno != "")
                    .Select(c => c.Btno!)
                    .ToListAsync(),
                StringComparer.OrdinalIgnoreCase);

            var existingCustomerNos = new HashSet<string>(
                await _context.CustomersDetails.AsNoTracking()
                    .Select(c => c.CustomerNo)
                    .ToListAsync(),
                StringComparer.OrdinalIgnoreCase);

            var existingMeterNos = new HashSet<string>(
                await _context.CustomersDetails.AsNoTracking()
                    .Where(c => c.MeterNo != null && c.MeterNo != "")
                    .Select(c => c.MeterNo!)
                    .ToListAsync(),
                StringComparer.OrdinalIgnoreCase);

            var existingKeys = new HashSet<string>(
                await _context.CustomersDetails.AsNoTracking()
                    .Select(c => ((c.Project ?? "") + "|" + (c.Block ?? "") + "|" + (c.PloNo ?? "")).ToLower())
                    .ToListAsync(),
                StringComparer.OrdinalIgnoreCase);

            var toInsert = new List<CustomersDetail>();

            foreach (var row in rows)
            {
                if (string.IsNullOrWhiteSpace(row.CustomerNo)
                    || string.IsNullOrWhiteSpace(row.Project)
                    || string.IsNullOrWhiteSpace(row.SubProject)
                    || string.IsNullOrWhiteSpace(row.Sector)
                    || string.IsNullOrWhiteSpace(row.Block)
                    || string.IsNullOrWhiteSpace(row.PloNo)
                    || string.IsNullOrWhiteSpace(row.Category)
                    || string.IsNullOrWhiteSpace(row.TariffName))
                {
                    result.Failed++;
                    result.Messages.Add($"Excel row {row.ExcelRow}: missing required mapped fields — skipped.");
                    continue;
                }

                if (existingCustomerNos.Contains(row.CustomerNo))
                {
                    result.Skipped++;
                    result.Messages.Add($"Excel row {row.ExcelRow}: CustomerNo '{row.CustomerNo}' already exists — skipped.");
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(row.BTNo) && existingBtNos.Contains(row.BTNo))
                {
                    result.Skipped++;
                    result.Messages.Add($"Excel row {row.ExcelRow}: BTNo '{row.BTNo}' already exists — skipped.");
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(row.MeterNo) && existingMeterNos.Contains(row.MeterNo))
                {
                    result.Skipped++;
                    result.Messages.Add($"Excel row {row.ExcelRow}: Meter No '{row.MeterNo}' already exists — skipped.");
                    continue;
                }

                var plotKey = $"{row.Project}|{row.Block}|{row.PloNo}".ToLowerInvariant();
                if (existingKeys.Contains(plotKey))
                {
                    result.Skipped++;
                    result.Messages.Add(
                        $"Excel row {row.ExcelRow}: Project/Block/House No already exists ({row.Project} / {row.Block} / {row.PloNo}) — skipped.");
                    continue;
                }

                var history = historyBase;
                if (!string.IsNullOrWhiteSpace(row.OccupancyStatus))
                    history += $" | Status: {row.OccupancyStatus}";
                if (!string.IsNullOrWhiteSpace(row.Multi))
                    history += $" | MULTI: {row.Multi}";
                if (!string.IsNullOrWhiteSpace(row.Ami))
                    history += $" | AMI: {row.Ami}";

                var customer = new CustomersDetail
                {
                    CustomerNo = Truncate(row.CustomerNo, 20)!,
                    Btno = Truncate(NullIfEmpty(row.BTNo), 20),
                    CustomerName = Truncate(NullIfEmpty(row.CustomerName), 70),
                    Project = Truncate(row.Project, 50)!,
                    SubProject = Truncate(row.SubProject, 50)!,
                    Sector = Truncate(row.Sector, 100)!,
                    Block = Truncate(row.Block, 100)!,
                    PloNo = Truncate(row.PloNo, 100)!,
                    Category = Truncate(row.Category, 100)!,
                    TariffName = Truncate(row.TariffName, 50)!,
                    TariffType = Truncate(NullIfEmpty(row.TariffType), 100),
                    PlotType = Truncate(NullIfEmpty(row.PlotType) ?? NullIfEmpty(row.Category), 50),
                    Size = Truncate(NullIfEmpty(row.Size), 50),
                    MeterNo = Truncate(NullIfEmpty(row.MeterNo), 50),
                    MeterType = Truncate(NullIfEmpty(row.MeterType), 50),
                    MobileNo = Truncate(NullIfEmpty(row.MobileNo), 50),
                    Cnicno = Truncate(NullIfEmpty(row.CnicNo), 50),
                    InstalledOn = Truncate(NullIfEmpty(row.InstalledOn), 20),
                    LocationSeqNo = Truncate(NullIfEmpty(row.SrNo), 50),
                    FurtherTax = Truncate(NullIfEmpty(row.FurtherTax), 10),
                    SalesTax = Truncate(NullIfEmpty(row.SalesTax), 10),
                    IncomeTax = Truncate(NullIfEmpty(row.IncomeTax), 10),
                    ExtraTax = Truncate(NullIfEmpty(row.ExtraTax), 10),
                    City = "Lahore",
                    BillStatusMaint = "Unpaid",
                    BillStatus = "Unpaid",
                    History = history
                };

                toInsert.Add(customer);
                existingCustomerNos.Add(customer.CustomerNo);
                existingKeys.Add(plotKey);
                if (!string.IsNullOrWhiteSpace(customer.Btno))
                    existingBtNos.Add(customer.Btno);
                if (!string.IsNullOrWhiteSpace(customer.MeterNo))
                    existingMeterNos.Add(customer.MeterNo);
            }

            if (toInsert.Count > 0)
            {
                _context.CustomersDetails.AddRange(toInsert);
                HttpContext.Items["SkipEfAudit"] = true;
                try
                {
                    await _context.SaveChangesAsync();
                }
                finally
                {
                    HttpContext.Items.Remove("SkipEfAudit");
                }

                foreach (var customer in toInsert)
                {
                    await _auditLogService.LogAsync(
                        CustomerAuditHelper.ECustomerTable,
                        "INSERT",
                        CustomerAuditHelper.GetElectricityRecordId(customer),
                        null,
                        CustomerAuditHelper.CreateElectricitySnapshot(customer),
                        CustomerAuditHelper.ECustomerModule);
                }

                result.Inserted = toInsert.Count;
            }

            HttpContext.Session.Remove(ECustomerImportPreviewSessionKey);
            TempData["SuccessMessage"] =
                $"Import finished. Inserted {result.Inserted}, skipped {result.Skipped}, failed {result.Failed}.";
            ViewBag.ImportResult = result;
            return View("ImportECustomers");
        }

        private async Task<ECustomerImportPreviewViewModel> BuildECustomerImportPreviewAsync(
            ExcelWorksheet worksheet,
            Dictionary<string, int> headerMap,
            int headerRow,
            string? fileName)
        {
            var preview = new ECustomerImportPreviewViewModel { FileName = fileName };
            var existingBtNos = new HashSet<string>(
                await _context.CustomersDetails.AsNoTracking()
                    .Where(c => c.Btno != null && c.Btno != "")
                    .Select(c => c.Btno!)
                    .ToListAsync(),
                StringComparer.OrdinalIgnoreCase);

            var existingCustomerNos = new HashSet<string>(
                await _context.CustomersDetails.AsNoTracking()
                    .Select(c => c.CustomerNo)
                    .ToListAsync(),
                StringComparer.OrdinalIgnoreCase);

            var existingMeterNos = new HashSet<string>(
                await _context.CustomersDetails.AsNoTracking()
                    .Where(c => c.MeterNo != null && c.MeterNo != "")
                    .Select(c => c.MeterNo!)
                    .ToListAsync(),
                StringComparer.OrdinalIgnoreCase);

            var existingKeys = new HashSet<string>(
                await _context.CustomersDetails.AsNoTracking()
                    .Select(c => ((c.Project ?? "") + "|" + (c.Block ?? "") + "|" + (c.PloNo ?? "")).ToLower())
                    .ToListAsync(),
                StringComparer.OrdinalIgnoreCase);

            var nextCustomerNo = await GetNextElectricityCustomerNoAsync();
            var rowCount = worksheet.Dimension!.End.Row;

            for (var row = headerRow + 1; row <= rowCount; row++)
            {
                string Cell(string key) => GetMappedCell(worksheet, row, headerMap, key);

                var block = Cell("block");
                var name = Cell("customername");
                var houseNo = Cell("plono");
                var project = Cell("project");
                var sector = Cell("sector");
                var category = Cell("category");
                var meterNo = Cell("meterno");

                if (string.IsNullOrWhiteSpace(block)
                    && string.IsNullOrWhiteSpace(name)
                    && string.IsNullOrWhiteSpace(houseNo)
                    && string.IsNullOrWhiteSpace(project)
                    && string.IsNullOrWhiteSpace(meterNo))
                {
                    continue;
                }

                preview.TotalRows++;
                var barCode = Cell("btno");
                var btNo = NullIfEmpty(barCode);
                if (!string.IsNullOrWhiteSpace(btNo) && btNo.All(char.IsDigit))
                    btNo = "BTL-" + btNo;

                // Electricity sheet often has Meter No but empty Bar Code — use meter as BTNo.
                if (string.IsNullOrWhiteSpace(btNo) && !string.IsNullOrWhiteSpace(meterNo))
                    btNo = meterNo.Trim();

                var customerNo = !string.IsNullOrWhiteSpace(btNo)
                    ? BuildCustomerNoFromBtNo(btNo)
                    : null;

                if (string.IsNullOrWhiteSpace(customerNo))
                {
                    customerNo = nextCustomerNo.ToString(CultureInfo.InvariantCulture);
                    nextCustomerNo++;
                }

                var tariffName = NullIfEmpty(Cell("tariffname")) ?? NullIfEmpty(category);

                var item = new ECustomerImportPreviewRow
                {
                    ExcelRow = row,
                    SrNo = NullIfEmpty(Cell("locationseqno")),
                    Block = NullIfEmpty(block),
                    CustomerName = NullIfEmpty(name),
                    PloNo = NullIfEmpty(houseNo),
                    OccupancyStatus = NullIfEmpty(Cell("occupancystatus")),
                    Sector = NullIfEmpty(sector),
                    Category = NullIfEmpty(category),
                    BarCode = NullIfEmpty(barCode),
                    MeterNo = NullIfEmpty(meterNo),
                    MobileNo = NullIfEmpty(Cell("mobileno")),
                    CnicNo = NullIfEmpty(Cell("cnicno")),
                    InstalledOn = NullIfEmpty(Cell("installedon")),
                    MeterType = NullIfEmpty(Cell("metertype")),
                    FurtherTax = NullIfEmpty(Cell("furthertax")),
                    SalesTax = NullIfEmpty(Cell("salestax")),
                    IncomeTax = NullIfEmpty(Cell("incometax")),
                    ExtraTax = NullIfEmpty(Cell("extratax")),
                    TariffType = NullIfEmpty(Cell("tarifftype")),
                    Multi = NullIfEmpty(Cell("multi")),
                    Project = NullIfEmpty(project),
                    TariffName = tariffName,
                    Size = NullIfEmpty(Cell("size")),
                    Ami = NullIfEmpty(Cell("ami")),
                    CustomerNo = customerNo,
                    BTNo = btNo,
                    SubProject = NullIfEmpty(sector),
                    PlotType = NullIfEmpty(category)
                };

                if (string.IsNullOrWhiteSpace(item.Project)
                    || string.IsNullOrWhiteSpace(item.Sector)
                    || string.IsNullOrWhiteSpace(item.Block)
                    || string.IsNullOrWhiteSpace(item.PloNo)
                    || string.IsNullOrWhiteSpace(item.Category)
                    || string.IsNullOrWhiteSpace(item.TariffName))
                {
                    item.Status = "Fail";
                    item.Message = "Missing Project Name / Sector / Block / House No. / Category / Tariff Name";
                    preview.FailCount++;
                }
                else if (existingCustomerNos.Contains(item.CustomerNo!))
                {
                    item.Status = "Skip";
                    item.Message = $"CustomerNo {item.CustomerNo} already exists";
                    preview.SkipCount++;
                }
                else if (!string.IsNullOrWhiteSpace(item.BTNo) && existingBtNos.Contains(item.BTNo))
                {
                    item.Status = "Skip";
                    item.Message = $"BTNo {item.BTNo} already exists";
                    preview.SkipCount++;
                }
                else if (!string.IsNullOrWhiteSpace(item.MeterNo) && existingMeterNos.Contains(item.MeterNo))
                {
                    item.Status = "Skip";
                    item.Message = $"Meter No {item.MeterNo} already exists";
                    preview.SkipCount++;
                }
                else if (existingKeys.Contains($"{item.Project}|{item.Block}|{item.PloNo}".ToLowerInvariant()))
                {
                    item.Status = "Skip";
                    item.Message = "Same Project + Block + House No already exists";
                    preview.SkipCount++;
                }
                else
                {
                    item.Status = "Ready";
                    preview.ReadyCount++;
                    existingCustomerNos.Add(item.CustomerNo!);
                    existingKeys.Add($"{item.Project}|{item.Block}|{item.PloNo}".ToLowerInvariant());
                    if (!string.IsNullOrWhiteSpace(item.BTNo))
                        existingBtNos.Add(item.BTNo);
                    if (!string.IsNullOrWhiteSpace(item.MeterNo))
                        existingMeterNos.Add(item.MeterNo);
                }

                preview.Rows.Add(item);
            }

            return preview;
        }

        private async Task<long> GetNextElectricityCustomerNoAsync()
        {
            var nos = await _context.CustomersDetails.AsNoTracking()
                .Select(c => c.CustomerNo)
                .ToListAsync();

            long max = 100000000000L;
            foreach (var no in nos)
            {
                if (long.TryParse(no, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > max)
                    max = n;
            }

            return max + 1;
        }

        private static int FindECustomerHeaderRow(ExcelWorksheet worksheet)
        {
            var rows = Math.Min(worksheet.Dimension!.End.Row, 15);
            var cols = worksheet.Dimension.End.Column;
            for (var r = 1; r <= rows; r++)
            {
                var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (var c = 1; c <= cols; c++)
                {
                    var text = worksheet.Cells[r, c].Text?.Trim();
                    if (string.IsNullOrWhiteSpace(text))
                        continue;
                    keys.Add(NormalizeExcelHeader(text));
                }

                if (keys.Contains("block") && keys.Contains("customername") && keys.Contains("plono")
                    && (keys.Contains("meterno") || keys.Contains("project")))
                    return r;
            }

            return -1;
        }

        // GET: SSQCustomers/ImportMCustomers
        public IActionResult ImportMCustomers()
        {
            var redirect = RequireLogin();
            if (redirect != null)
                return redirect;

            return View();
        }

        // GET: template = Customers Maintenance.xlsx format
        public IActionResult DownloadMCustomerImportTemplate()
        {
            var redirect = RequireLogin();
            if (redirect != null)
                return redirect;

            var path = Path.Combine(
                Directory.GetCurrentDirectory(),
                "wwwroot",
                "templates",
                "Customers_Maintenance.xlsx");

            if (!System.IO.File.Exists(path))
            {
                TempData["ErrorMessage"] = "Template file was not found on the server.";
                return RedirectToAction(nameof(ImportMCustomers));
            }

            return PhysicalFile(
                path,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "Customers_Maintenance.xlsx");
        }

        /// <summary>Parse Excel and show preview — does not insert yet.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PreviewMCustomers(IFormFile file)
        {
            var redirect = RequireLogin();
            if (redirect != null)
                return redirect;

            if (file == null || file.Length == 0)
            {
                TempData["ErrorMessage"] = "Please select a valid Excel file (.xlsx).";
                return View("ImportMCustomers");
            }

            var ext = Path.GetExtension(file.FileName)?.ToLowerInvariant();
            if (ext is not (".xlsx" or ".xls"))
            {
                TempData["ErrorMessage"] = "Only Excel files (.xlsx / .xls) are allowed.";
                return View("ImportMCustomers");
            }

            try
            {
                ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
                using var stream = new MemoryStream();
                await file.CopyToAsync(stream);
                using var package = new ExcelPackage(stream);
                var worksheet = package.Workbook.Worksheets.FirstOrDefault();
                if (worksheet?.Dimension == null)
                {
                    TempData["ErrorMessage"] = "Excel sheet is empty.";
                    return View("ImportMCustomers");
                }

                var headerRow = FindMCustomerHeaderRow(worksheet);
                if (headerRow <= 0)
                {
                    TempData["ErrorMessage"] =
                        "Could not find header row. Expected columns like Block, Name, House No., Project Name (Customers Maintenance.xlsx format).";
                    return View("ImportMCustomers");
                }

                var headerMap = BuildExcelHeaderMap(worksheet, headerRow);
                if (!headerMap.ContainsKey("block") || !headerMap.ContainsKey("customername") || !headerMap.ContainsKey("plono"))
                {
                    TempData["ErrorMessage"] =
                        "Header row must include Block, Name and House No. Download the Customers Maintenance template.";
                    return View("ImportMCustomers");
                }

                var preview = await BuildMCustomerImportPreviewAsync(worksheet, headerMap, headerRow, file.FileName);
                HttpContext.Session.SetString(
                    MCustomerImportPreviewSessionKey,
                    JsonSerializer.Serialize(preview.Rows.Where(r => r.Status == "Ready").ToList()));

                return View("ImportMCustomers", preview);
            }
            catch (Exception ex)
            {
                TempData["ErrorMessage"] = $"Preview failed: {ex.Message}";
                return View("ImportMCustomers");
            }
        }

        /// <summary>Confirm insert of previously previewed Ready rows.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ConfirmImportMCustomers()
        {
            var redirect = RequireLogin();
            if (redirect != null)
                return redirect;

            var json = HttpContext.Session.GetString(MCustomerImportPreviewSessionKey);
            if (string.IsNullOrWhiteSpace(json))
            {
                TempData["ErrorMessage"] = "No preview data found. Upload the Excel file again to preview.";
                return RedirectToAction(nameof(ImportMCustomers));
            }

            List<MCustomerImportPreviewRow>? rows;
            try
            {
                rows = JsonSerializer.Deserialize<List<MCustomerImportPreviewRow>>(json);
            }
            catch
            {
                rows = null;
            }

            if (rows == null || rows.Count == 0)
            {
                TempData["ErrorMessage"] = "Preview contained no rows ready to import.";
                return RedirectToAction(nameof(ImportMCustomers));
            }

            var result = new CustomerImportResultViewModel { Title = "Import M-Customers", Mode = "M" };
            var user = HttpContext.Session.GetString("UserName") ?? "System";
            var historyBase = $"[{DateTime.Now:dd-MMM-yyyy HH:mm}] Imported from Excel by {user}";

            var existingBtNos = new HashSet<string>(
                await _context.CustomersMaintenance.AsNoTracking()
                    .Where(c => c.BTNo != null && c.BTNo != "")
                    .Select(c => c.BTNo!)
                    .ToListAsync(),
                StringComparer.OrdinalIgnoreCase);

            var existingCustomerNos = new HashSet<string>(
                await _context.CustomersMaintenance.AsNoTracking()
                    .Select(c => c.CustomerNo)
                    .ToListAsync(),
                StringComparer.OrdinalIgnoreCase);

            var existingKeys = new HashSet<string>(
                await _context.CustomersMaintenance.AsNoTracking()
                    .Select(c => ((c.Project ?? "") + "|" + (c.Block ?? "") + "|" + (c.PloNo ?? "")).ToLower())
                    .ToListAsync(),
                StringComparer.OrdinalIgnoreCase);

            var toInsert = new List<CustomersMaintenance>();
            var nextBtByPrefix = await GetNextMaintenanceBtNumbersAsync();
            var nextCustomerNo = await GetNextMaintenanceCustomerNoAsync();

            foreach (var row in rows)
            {
                if (string.IsNullOrWhiteSpace(row.Project)
                    || string.IsNullOrWhiteSpace(row.SubProject)
                    || string.IsNullOrWhiteSpace(row.Sector)
                    || string.IsNullOrWhiteSpace(row.Block)
                    || string.IsNullOrWhiteSpace(row.PloNo)
                    || string.IsNullOrWhiteSpace(row.Category)
                    || string.IsNullOrWhiteSpace(row.TariffName))
                {
                    result.Failed++;
                    result.Messages.Add($"Excel row {row.ExcelRow}: missing required mapped fields — skipped.");
                    continue;
                }

                var plotKey = $"{row.Project}|{row.Block}|{row.PloNo}".ToLowerInvariant();
                if (existingKeys.Contains(plotKey))
                {
                    result.Skipped++;
                    result.Messages.Add(
                        $"Excel row {row.ExcelRow}: Project/Block/House No already exists ({row.Project} / {row.Block} / {row.PloNo}) — skipped.");
                    continue;
                }

                // Ensure BTNo exists using Project/Category prefix rules if preview left it blank.
                if (string.IsNullOrWhiteSpace(row.BTNo))
                {
                    row.BTNo = AllocateMaintenanceImportBtNo(
                        null, row.Project, row.Category, nextBtByPrefix, existingBtNos);
                    row.BTNoMaintenance = row.BTNo;
                }

                if (!string.IsNullOrWhiteSpace(row.BTNo) && existingBtNos.Contains(row.BTNo))
                {
                    result.Skipped++;
                    result.Messages.Add($"Excel row {row.ExcelRow}: BTNo '{row.BTNo}' already exists — skipped.");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(row.CustomerNo) || existingCustomerNos.Contains(row.CustomerNo))
                {
                    while (existingCustomerNos.Contains(nextCustomerNo.ToString(CultureInfo.InvariantCulture)))
                        nextCustomerNo++;

                    row.CustomerNo = nextCustomerNo.ToString(CultureInfo.InvariantCulture);
                    nextCustomerNo++;
                }

                var history = historyBase;
                if (!string.IsNullOrWhiteSpace(row.OccupancyStatus))
                    history += $" | Status: {row.OccupancyStatus}";
                if (!string.IsNullOrWhiteSpace(row.BillsStartDate))
                    history += $" | {row.BillsStartDate}";

                var customer = new CustomersMaintenance
                {
                    CustomerNo = Truncate(row.CustomerNo, 20)!,
                    BTNo = Truncate(NullIfEmpty(row.BTNo), 20),
                    BTNoMaintenance = Truncate(NullIfEmpty(row.BTNoMaintenance) ?? NullIfEmpty(row.BTNo), 30),
                    CustomerName = Truncate(NullIfEmpty(row.CustomerName), 70),
                    Project = Truncate(row.Project, 50)!,
                    SubProject = Truncate(row.SubProject, 50)!,
                    Sector = Truncate(row.Sector, 100)!,
                    Block = Truncate(row.Block, 100)!,
                    PloNo = Truncate(row.PloNo, 100)!,
                    Category = Truncate(row.Category, 100)!,
                    TariffName = Truncate(row.TariffName, 50)!,
                    PlotStatus = Truncate(NullIfEmpty(row.PlotType) ?? NullIfEmpty(row.Category), 50),
                    Size = Truncate(NullIfEmpty(row.Size), 50),
                    MeterNo = Truncate(NullIfEmpty(row.MeterNo), 50),
                    PlazaFloor = Truncate(NullIfEmpty(row.PlazaFloor), 50),
                    LocationSeqNo = Truncate(NullIfEmpty(row.SrNo), 50),
                    GeneratedMonthYear = Truncate(NullIfEmpty(row.BillsStartDate), 50),
                    City = "Lahore",
                    BillStatusMaint = "Unpaid",
                    BillStatus = "Unpaid",
                    History = history
                };

                toInsert.Add(customer);
                existingCustomerNos.Add(customer.CustomerNo);
                existingKeys.Add(plotKey);
                if (!string.IsNullOrWhiteSpace(customer.BTNo))
                    existingBtNos.Add(customer.BTNo);
            }

            if (toInsert.Count > 0)
            {
                _context.CustomersMaintenance.AddRange(toInsert);
                HttpContext.Items["SkipEfAudit"] = true;
                try
                {
                    await _context.SaveChangesAsync();
                }
                finally
                {
                    HttpContext.Items.Remove("SkipEfAudit");
                }

                foreach (var customer in toInsert)
                {
                    await _auditLogService.LogAsync(
                        CustomerAuditHelper.MCustomerTable,
                        "INSERT",
                        CustomerAuditHelper.GetMaintenanceRecordId(customer),
                        null,
                        CustomerAuditHelper.CreateMaintenanceSnapshot(customer),
                        CustomerAuditHelper.MCustomerModule);
                }

                result.Inserted = toInsert.Count;
            }

            HttpContext.Session.Remove(MCustomerImportPreviewSessionKey);
            TempData["SuccessMessage"] =
                $"Import finished. Inserted {result.Inserted}, skipped {result.Skipped}, failed {result.Failed}.";
            ViewBag.ImportResult = result;
            return View("ImportMCustomers");
        }

        private async Task<MCustomerImportPreviewViewModel> BuildMCustomerImportPreviewAsync(
            ExcelWorksheet worksheet,
            Dictionary<string, int> headerMap,
            int headerRow,
            string? fileName)
        {
            var preview = new MCustomerImportPreviewViewModel { FileName = fileName };
            var existingBtNos = new HashSet<string>(
                await _context.CustomersMaintenance.AsNoTracking()
                    .Where(c => c.BTNo != null && c.BTNo != "")
                    .Select(c => c.BTNo!)
                    .ToListAsync(),
                StringComparer.OrdinalIgnoreCase);

            var existingCustomerNos = new HashSet<string>(
                await _context.CustomersMaintenance.AsNoTracking()
                    .Select(c => c.CustomerNo)
                    .ToListAsync(),
                StringComparer.OrdinalIgnoreCase);

            var existingKeys = new HashSet<string>(
                await _context.CustomersMaintenance.AsNoTracking()
                    .Select(c => ((c.Project ?? "") + "|" + (c.Block ?? "") + "|" + (c.PloNo ?? "")).ToLower())
                    .ToListAsync(),
                StringComparer.OrdinalIgnoreCase);

            var nextCustomerNo = await GetNextMaintenanceCustomerNoAsync();
            var nextBtByPrefix = await GetNextMaintenanceBtNumbersAsync();
            var rowCount = worksheet.Dimension!.End.Row;

            for (var row = headerRow + 1; row <= rowCount; row++)
            {
                string Cell(string key) => GetMappedCell(worksheet, row, headerMap, key);

                var block = Cell("block");
                var name = Cell("customername");
                var houseNo = Cell("plono");
                var project = Cell("project");
                var sector = Cell("sector");
                var category = Cell("category");

                if (string.IsNullOrWhiteSpace(block)
                    && string.IsNullOrWhiteSpace(name)
                    && string.IsNullOrWhiteSpace(houseNo)
                    && string.IsNullOrWhiteSpace(project))
                {
                    continue;
                }

                preview.TotalRows++;
                var barCode = Cell("btno");

                var item = new MCustomerImportPreviewRow
                {
                    ExcelRow = row,
                    SrNo = NullIfEmpty(Cell("locationseqno")),
                    Block = NullIfEmpty(block),
                    CustomerName = NullIfEmpty(name),
                    PloNo = NullIfEmpty(houseNo),
                    OccupancyStatus = NullIfEmpty(Cell("occupancystatus")),
                    Size = NullIfEmpty(Cell("size")),
                    Sector = NullIfEmpty(sector),
                    Category = NullIfEmpty(category),
                    BarCode = NullIfEmpty(barCode),
                    Project = NullIfEmpty(project),
                    MeterNo = NullIfEmpty(Cell("meterno")),
                    BillsStartDate = NullIfEmpty(Cell("billsstartdate")),
                    PlazaFloor = NullIfEmpty(Cell("plazafloor")),
                    SubProject = NullIfEmpty(sector),
                    TariffName = NullIfEmpty(category),
                    PlotType = NullIfEmpty(category)
                };

                if (string.IsNullOrWhiteSpace(item.Project)
                    || string.IsNullOrWhiteSpace(item.Sector)
                    || string.IsNullOrWhiteSpace(item.Block)
                    || string.IsNullOrWhiteSpace(item.PloNo)
                    || string.IsNullOrWhiteSpace(item.Category))
                {
                    item.Status = "Fail";
                    item.Message = "Missing Project Name / Sector / Block / House No. / Category";
                    preview.FailCount++;
                    preview.Rows.Add(item);
                    continue;
                }

                // Already in DB for same Project + Block + House No → skip before allocating BT/CustomerNo.
                var plotKey = $"{item.Project}|{item.Block}|{item.PloNo}".ToLowerInvariant();
                if (existingKeys.Contains(plotKey))
                {
                    item.Status = "Skip";
                    item.Message = "Same Project + Block + House No already exists";
                    preview.SkipCount++;
                    preview.Rows.Add(item);
                    continue;
                }

                // BTNo by Project/Category after required fields are present.
                var btNo = AllocateMaintenanceImportBtNo(
                    NullIfEmpty(barCode),
                    item.Project,
                    item.Category,
                    nextBtByPrefix,
                    existingBtNos);
                item.BTNo = btNo;
                item.BTNoMaintenance = btNo;

                if (!string.IsNullOrWhiteSpace(item.BTNo) && existingBtNos.Contains(item.BTNo))
                {
                    item.Status = "Skip";
                    item.Message = $"BTNo {item.BTNo} already exists";
                    preview.SkipCount++;
                    preview.Rows.Add(item);
                    continue;
                }

                // Prefer CustomerNo from BT digits; if blank or already used, take next unique sequence.
                var customerNo = !string.IsNullOrWhiteSpace(btNo)
                    ? BuildCustomerNoFromBtNo(btNo)
                    : null;
                if (string.IsNullOrWhiteSpace(customerNo) || existingCustomerNos.Contains(customerNo))
                {
                    while (existingCustomerNos.Contains(nextCustomerNo.ToString(CultureInfo.InvariantCulture)))
                        nextCustomerNo++;

                    customerNo = nextCustomerNo.ToString(CultureInfo.InvariantCulture);
                    nextCustomerNo++;
                }

                item.CustomerNo = customerNo;
                    item.Status = "Ready";
                item.Message = string.IsNullOrWhiteSpace(NullIfEmpty(barCode))
                    ? $"BTNo auto: {item.BTNo}"
                    : null;
                    preview.ReadyCount++;
                    existingCustomerNos.Add(item.CustomerNo!);
                existingKeys.Add(plotKey);
                    if (!string.IsNullOrWhiteSpace(item.BTNo))
                        existingBtNos.Add(item.BTNo);

                preview.Rows.Add(item);
            }

            return preview;
        }

        private async Task<long> GetNextMaintenanceCustomerNoAsync()
        {
            var nos = await _context.CustomersMaintenance.AsNoTracking()
                .Select(c => c.CustomerNo)
                .ToListAsync();

            long max = 500000000000L;
            foreach (var no in nos)
            {
                if (long.TryParse(no, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > max)
                    max = n;
            }

            return max + 1;
        }

        /// <summary>
        /// Next BT sequence per prefix from existing CustomersMaintenance BTNo / BTNoMaintenance.
        /// Prefixes: BTL- (Mohlanwal Residential), BTLC- (Mohlanwal Commercial), BTOM- (Orchards).
        /// </summary>
        private async Task<Dictionary<string, long>> GetNextMaintenanceBtNumbersAsync()
        {
            var prefixes = new[] { "BTLC-", "BTOM-", "BTL-" };
            var next = prefixes.ToDictionary(p => p, _ => 1L, StringComparer.OrdinalIgnoreCase);

            var existing = await _context.CustomersMaintenance.AsNoTracking()
                .Select(c => new { c.BTNo, c.BTNoMaintenance })
                .ToListAsync();

            foreach (var row in existing)
            {
                ConsiderBtForPrefixMax(row.BTNo, next);
                ConsiderBtForPrefixMax(row.BTNoMaintenance, next);
            }

            return next;
        }

        private static void ConsiderBtForPrefixMax(string? btNo, Dictionary<string, long> nextByPrefix)
        {
            if (string.IsNullOrWhiteSpace(btNo))
                return;

            // Longer prefixes first so BTLC- is not counted under BTL-.
            foreach (var prefix in new[] { "BTLC-", "BTOM-", "BTL-" })
            {
                if (!TryGetNumberForBtPrefix(btNo, prefix, out var number))
                    continue;

                var next = number + 1;
                if (next > nextByPrefix[prefix])
                    nextByPrefix[prefix] = next;
                return;
            }
        }

        private static bool TryGetNumberForBtPrefix(string btNo, string prefix, out long number)
        {
            number = 0;
            var trimmed = btNo.Trim();
            if (!trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return false;

            var rest = trimmed[prefix.Length..].Trim();
            return long.TryParse(rest, NumberStyles.Integer, CultureInfo.InvariantCulture, out number);
        }

        /// <summary>
        /// Mohlanwal + Residential → BTL-; Mohlanwal + Commercial → BTLC-; Orchards (any) → BTOM-.
        /// </summary>
        private static string? ResolveMaintenanceBtPrefix(string? project, string? category)
        {
            if (string.IsNullOrWhiteSpace(project))
                return null;

            if (string.Equals(project.Trim(), "Orchards", StringComparison.OrdinalIgnoreCase))
                return "BTOM-";

            if (string.Equals(project.Trim(), "Mohlanwal", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(category)
                    && string.Equals(category.Trim(), "Commercial", StringComparison.OrdinalIgnoreCase))
                    return "BTLC-";

                return "BTL-";
            }

            return null;
        }

        /// <summary>
        /// Assign BTNo for M-import: keep full provided value; digit-only gets correct prefix;
        /// blank gets next number for Project/Category prefix.
        /// </summary>
        private static string? AllocateMaintenanceImportBtNo(
            string? providedBtNo,
            string? project,
            string? category,
            Dictionary<string, long> nextByPrefix,
            HashSet<string> existingBtNos)
        {
            var prefix = ResolveMaintenanceBtPrefix(project, category);
            var btNo = NullIfEmpty(providedBtNo);

            if (!string.IsNullOrWhiteSpace(btNo) && btNo.All(char.IsDigit))
            {
                btNo = (prefix ?? "BTL-") + btNo;
            }
            else if (string.IsNullOrWhiteSpace(btNo))
            {
                if (string.IsNullOrWhiteSpace(prefix) || !nextByPrefix.ContainsKey(prefix))
                    return null;

                // Skip any collision with existing / already allocated numbers in this batch.
                long n = nextByPrefix[prefix];
                do
                {
                    btNo = prefix + n.ToString(CultureInfo.InvariantCulture);
                    n++;
                } while (existingBtNos.Contains(btNo));

                nextByPrefix[prefix] = n;
                return btNo;
            }

            // Provided full BTNo: advance sequence for that prefix when applicable.
            if (!string.IsNullOrWhiteSpace(btNo) && !string.IsNullOrWhiteSpace(prefix)
                && TryGetNumberForBtPrefix(btNo, prefix, out var used)
                && nextByPrefix.ContainsKey(prefix)
                && used + 1 > nextByPrefix[prefix])
            {
                nextByPrefix[prefix] = used + 1;
            }

            return btNo;
        }

        private static string? BuildCustomerNoFromBtNo(string btNo)
        {
            var digits = new string(btNo.Where(char.IsDigit).ToArray());
            if (string.IsNullOrWhiteSpace(digits))
                return null;

            // Match existing pattern like 500000033384 from BTLC-33384
            if (digits.Length <= 6)
                return ("500000" + digits.PadLeft(6, '0'));
            return digits.Length <= 20 ? digits : digits[^20..];
        }

        private static int FindMCustomerHeaderRow(ExcelWorksheet worksheet)
        {
            var rows = Math.Min(worksheet.Dimension!.End.Row, 15);
            var cols = worksheet.Dimension.End.Column;
            for (var r = 1; r <= rows; r++)
            {
                var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (var c = 1; c <= cols; c++)
                {
                    var text = worksheet.Cells[r, c].Text?.Trim();
                    if (string.IsNullOrWhiteSpace(text))
                        continue;
                    keys.Add(NormalizeExcelHeader(text));
                }

                if (keys.Contains("block") && keys.Contains("customername") && keys.Contains("plono"))
                    return r;
            }

            return -1;
        }

        private static Dictionary<string, int> BuildExcelHeaderMap(ExcelWorksheet worksheet, int headerRow = 1)
        {
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var colCount = worksheet.Dimension!.End.Column;
            for (var col = 1; col <= colCount; col++)
            {
                var raw = worksheet.Cells[headerRow, col].Text?.Trim();
                if (string.IsNullOrWhiteSpace(raw))
                    continue;

                var key = NormalizeExcelHeader(raw);
                if (string.IsNullOrEmpty(key) || map.ContainsKey(key))
                    continue;

                map[key] = col;
            }

            return map;
        }

        private static string NormalizeExcelHeader(string header)
        {
            var compact = new string(header
                .Trim()
                .ToLowerInvariant()
                .Where(c => char.IsLetterOrDigit(c))
                .ToArray());

            return compact switch
            {
                "srno" or "sr" or "sno" or "serialno" => "locationseqno",
                "customerno" or "customernumber" => "customerno",
                "btno" or "btnumber" or "bt" or "barcode" => "btno",
                "customername" or "name" or "customer" => "customername",
                "subproject" or "subproj" => "subproject",
                "plono" or "plotno" or "plotnumber" or "houseno" or "housenumber" or "house" => "plono",
                "tariffname" => "tariffname",
                "tariff" or "tarifftype" => "tarifftype",
                "btnomaintenance" or "btnomaint" or "maintenancebtno" => "btnomaintenance",
                "cnicno" or "cnic" or "cnicnumber" or "nicnumber" or "nic" => "cnicno",
                "fathername" or "father" or "fname" => "fathername",
                "mobileno" or "mobile" or "phone" or "contact" or "contactno" or "contactnumber" => "mobileno",
                "telephoneno" or "telephone" or "tel" or "landline" => "telephoneno",
                "plottype" => "plottype",
                "meterno" or "meternumber" => "meterno",
                "metertype" or "metertyre" => "metertype",
                "bankno" or "bank" or "bankaccount" or "ref" => "bankno",
                "ntnnumber" or "ntn" or "ntnno" => "ntnnumber",
                "locationseqno" or "locationseq" or "locno" or "location" => "locationseqno",
                "installedon" or "installdate" or "installation" => "installedon",
                "plazafloor" or "floor" => "plazafloor",
                "generatedmonthyear" or "monthyear" or "billsstartdate" or "billstartdate" => "billsstartdate",
                "project" or "projectname" => "project",
                "sector" => "sector",
                "block" => "block",
                "category" => "category",
                "city" => "city",
                "size" or "area" or "marla" => "size",
                "status" or "occupancystatus" => "occupancystatus",
                "maintcharges" or "maintenancecharges" => "maintcharges",
                "servicetaxgovt" or "servicetax" => "servicetax",
                "arears" or "arrears" => "arrears",
                "ami" => "ami",
                "furthertax" or "addfurthertex" or "addfurthertax" or "furthertex" => "furthertax",
                "salestax" or "saletex" or "salestex" => "salestax",
                "incometax" or "incomtex" or "incometex" => "incometax",
                "extratax" or "extratex" => "extratax",
                "multi" => "multi",
                "reading" => "reading",
                _ => compact
            };
        }

        private static string GetMappedCell(
            ExcelWorksheet worksheet,
            int row,
            Dictionary<string, int> headerMap,
            string normalizedKey)
        {
            if (!headerMap.TryGetValue(normalizedKey, out var col))
                return string.Empty;

            var cell = worksheet.Cells[row, col];
            if (cell.Value is DateTime dt)
                return dt.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture);

            if (cell.Value is double oa && normalizedKey is "installedon" or "billsstartdate")
            {
                try
                {
                    return DateTime.FromOADate(oa).ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture);
                }
                catch
                {
                    // fall through to text
                }
            }

            // Large IDs (MeterNo etc.) must not use Excel's scientific display like "5.55E+10".
            if (IsNumericIdentifierKey(normalizedKey)
                && TryFormatExcelIdentifier(cell.Value, out var identifier))
            {
                return identifier;
            }

            var text = cell.Text?.Trim() ?? string.Empty;
            if (IsNumericIdentifierKey(normalizedKey)
                && TryExpandScientificNotation(text, out var expanded))
            {
                return expanded;
            }

            return text;
        }

        private static bool IsNumericIdentifierKey(string normalizedKey) =>
            normalizedKey is "meterno" or "btno" or "customerno"
                or "mobileno" or "cnicno" or "locationseqno" or "ntnnumber" or "bankno";

        /// <summary>
        /// Formats Excel numeric cell values as full digit strings (no scientific notation).
        /// </summary>
        private static bool TryFormatExcelIdentifier(object? value, out string formatted)
        {
            formatted = string.Empty;
            if (value == null)
                return false;

            switch (value)
            {
                case long l:
                    formatted = l.ToString(CultureInfo.InvariantCulture);
                    return true;
                case int i:
                    formatted = i.ToString(CultureInfo.InvariantCulture);
                    return true;
                case decimal m:
                    formatted = FormatWholeOrDecimal(m);
                    return true;
                case double d when !double.IsNaN(d) && !double.IsInfinity(d):
                    // Whole numbers within long range → exact digit string
                    if (Math.Abs(d % 1) < 1e-9 && d >= long.MinValue && d <= long.MaxValue)
                    {
                        formatted = Convert.ToInt64(Math.Round(d, MidpointRounding.AwayFromZero))
                            .ToString(CultureInfo.InvariantCulture);
                        return true;
                    }
                    formatted = d.ToString("0.############################", CultureInfo.InvariantCulture);
                    return true;
                case float f when !float.IsNaN(f) && !float.IsInfinity(f):
                    return TryFormatExcelIdentifier((double)f, out formatted);
                case string s when TryExpandScientificNotation(s.Trim(), out var expanded):
                    formatted = expanded;
                    return true;
                default:
                    return false;
            }
        }

        private static string FormatWholeOrDecimal(decimal m)
        {
            if (m == decimal.Truncate(m))
                return decimal.Truncate(m).ToString("0", CultureInfo.InvariantCulture);
            return m.ToString(CultureInfo.InvariantCulture);
        }

        private static bool TryExpandScientificNotation(string? text, out string expanded)
        {
            expanded = string.Empty;
            if (string.IsNullOrWhiteSpace(text))
                return false;

            text = text.Trim();
            if (text.IndexOf('E', StringComparison.OrdinalIgnoreCase) < 0)
                return false;

            if (!decimal.TryParse(
                    text,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var dec))
            {
                return false;
            }

            expanded = FormatWholeOrDecimal(dec);
            return true;
        }

        private static string? NullIfEmpty(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static string? Truncate(string? value, int maxLen)
        {
            if (value == null)
                return null;
            value = value.Trim();
            return value.Length <= maxLen ? value : value[..maxLen];
        }

        private async Task<CustomerBillHistoryViewModel> BuildElectricityBillHistoryAsync(string? btNo)
        {
            var model = new CustomerBillHistoryViewModel
            {
                Mode = "E",
                Title = "E-Customer History",
                BtNo = btNo?.Trim()
            };

            if (string.IsNullOrWhiteSpace(model.BtNo))
            {
                return model;
            }

            model.Searched = true;
            var key = model.BtNo;

            var customer = await _context.CustomersDetails.AsNoTracking()
                .FirstOrDefaultAsync(c =>
                    (c.Btno != null && c.Btno == key) ||
                    (c.BtnoMaintenance != null && c.BtnoMaintenance == key));

            if (customer == null)
            {
                model.IsError = true;
                model.Message = $"No electricity customer found for BT No \"{key}\".";
                return model;
            }

            model.CustomerName = customer.CustomerName;
            model.CustomerNo = customer.CustomerNo;
            model.Project = customer.Project;
            model.Sector = customer.Sector;
            model.Block = customer.Block;

            var btKeys = new[] { customer.Btno, customer.BtnoMaintenance }
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var bills = await _context.ElectricityBills.AsNoTracking()
                .Where(b => b.Btno != null && btKeys.Contains(b.Btno))
                .OrderByDescending(b => b.BillingYear)
                .ThenByDescending(b => b.BillingMonth)
                .ThenByDescending(b => b.Uid)
                .ToListAsync();

            model.Bills = bills.Select(b => new CustomerBillHistoryRow
            {
                Uid = b.Uid,
                InvoiceNo = b.InvoiceNo,
                BillingMonth = b.BillingMonth,
                BillingYear = b.BillingYear,
                PaymentStatus = b.PaymentStatus,
                AmountInDue = b.BillAmountInDueDate ?? b.BillAmount ?? 0,
                AmountPaid = b.AmountPaid ?? 0,
                Surcharge = b.BillSurcharge ?? 0,
                DueDate = b.DueDate,
                PaymentDate = b.PaymentDate,
                IssueDate = b.IssueDate
            }).OrderByDescending(r => ParseBillingYear(r.BillingYear))
              .ThenByDescending(r => MonthSortIndex(r.BillingMonth))
              .ToList();

            if (model.Bills.Count == 0)
            {
                model.Message = $"Customer found, but no electricity bills exist for BT No \"{key}\".";
            }

            return model;
        }

        private async Task<CustomerBillHistoryViewModel> BuildMaintenanceBillHistoryAsync(string? btNo)
        {
            var model = new CustomerBillHistoryViewModel
            {
                Mode = "M",
                Title = "M-Customer History",
                BtNo = btNo?.Trim()
            };

            if (string.IsNullOrWhiteSpace(model.BtNo))
            {
                return model;
            }

            model.Searched = true;
            var key = model.BtNo;

            var customer = await _context.CustomersMaintenance.AsNoTracking()
                .FirstOrDefaultAsync(c =>
                    (c.BTNo != null && c.BTNo == key) ||
                    (c.BTNoMaintenance != null && c.BTNoMaintenance == key));

            if (customer == null)
            {
                model.IsError = true;
                model.Message = $"No maintenance customer found for BT No \"{key}\".";
                return model;
            }

            model.CustomerName = customer.CustomerName;
            model.CustomerNo = customer.CustomerNo;
            model.Project = customer.Project;
            model.Sector = customer.Sector;
            model.Block = customer.Block;

            var btKeys = new[] { customer.BTNo, customer.BTNoMaintenance }
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var bills = await _context.MaintenanceBills.AsNoTracking()
                .Where(b => b.Btno != null && btKeys.Contains(b.Btno))
                .OrderByDescending(b => b.BillingYear)
                .ThenByDescending(b => b.Uid)
                .ToListAsync();

            model.Bills = bills.Select(b => new CustomerBillHistoryRow
            {
                Uid = b.Uid,
                InvoiceNo = b.InvoiceNo,
                BillingMonth = b.BillingMonth,
                BillingYear = b.BillingYear,
                PaymentStatus = b.PaymentStatus,
                AmountInDue = b.BillAmountInDueDate ?? 0,
                AmountPaid = b.PaidAmount ?? 0,
                Surcharge = b.BillSurcharge ?? 0,
                DueDate = b.DueDate,
                PaymentDate = b.PaymentDate,
                IssueDate = b.IssueDate
            }).OrderByDescending(r => ParseBillingYear(r.BillingYear))
              .ThenByDescending(r => MonthSortIndex(r.BillingMonth))
              .ToList();

            if (model.Bills.Count == 0)
            {
                model.Message = $"Customer found, but no maintenance bills exist for BT No \"{key}\".";
            }

            return model;
        }

        private static int ParseBillingYear(string? year) =>
            int.TryParse(year?.Trim(), out var y) ? y : 0;

        private static int MonthSortIndex(string? month)
        {
            if (string.IsNullOrWhiteSpace(month)) return 0;
            var names = System.Globalization.CultureInfo.InvariantCulture.DateTimeFormat.MonthNames;
            for (var i = 0; i < 12; i++)
            {
                if (string.Equals(names[i], month.Trim(), StringComparison.OrdinalIgnoreCase))
                    return i + 1;
            }
            return 0;
        }

        public async Task<IActionResult> MDetails(int? id)
        {
            var redirect = RequireLogin();
            if (redirect != null)
            {
                return redirect;
            }

            if (id == null)
            {
                return NotFound();
            }

            var customer = await _context.CustomersMaintenance.FirstOrDefaultAsync(m => m.Uid == id);
            if (customer == null)
            {
                return NotFound();
            }

            ViewBag.IsOnCancellationList = await _cancellationListService.IsCancelledAsync(customer);
            return View(customer);
        }

        /// <summary>Active Cancellation List — excluded from bill generation and billable reports.</summary>
        [HttpGet]
        public async Task<IActionResult> CancellationList(string? btNo)
        {
            var redirect = RequireLogin();
            if (redirect != null)
                return redirect;

            await _cancellationListService.EnsureSchemaAsync();

            var query = _cancellationListService.ActiveEntries();
            if (!string.IsNullOrWhiteSpace(btNo))
            {
                var term = btNo.Trim();
                query = query.Where(x =>
                    (x.BTNo != null && x.BTNo.Contains(term)) ||
                    (x.BTNoMaintenance != null && x.BTNoMaintenance.Contains(term)) ||
                    (x.CustomerName != null && x.CustomerName.Contains(term)));
            }

            var rows = await query
                .OrderByDescending(x => x.CancelledAt)
                .ToListAsync();

            ViewBag.BtNo = btNo;
            return View(rows);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddToCancellationList(int id, string? reason)
        {
            var redirect = RequireLogin();
            if (redirect != null)
                return redirect;

            var customer = await _context.CustomersMaintenance.FirstOrDefaultAsync(c => c.Uid == id);
            if (customer == null)
                return NotFound();

            var user = HttpContext.Session.GetString("UserName") ?? "System";
            var result = await _cancellationListService.AddAsync(customer, user, reason);
            TempData[result.Ok ? "SuccessMessage" : "ErrorMessage"] = result.Message;
            return RedirectToAction(nameof(MDetails), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddToCancellationListByBtNo(string btNo, string? reason)
        {
            var redirect = RequireLogin();
            if (redirect != null)
                return redirect;

            var user = HttpContext.Session.GetString("UserName") ?? "System";
            var result = await _cancellationListService.AddByBtNoAsync(btNo, user, reason);
            TempData[result.Ok ? "SuccessMessage" : "ErrorMessage"] = result.Message;
            return RedirectToAction(nameof(CancellationList));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveFromCancellationList(int uid)
        {
            var redirect = RequireLogin();
            if (redirect != null)
                return redirect;

            var user = HttpContext.Session.GetString("UserName") ?? "System";
            var result = await _cancellationListService.ReactivateAsync(uid, user);
            TempData[result.Ok ? "SuccessMessage" : "ErrorMessage"] = result.Message;
            return RedirectToAction(nameof(CancellationList));
        }

        public IActionResult MCreate()
        {
            var redirect = RequireLogin();
            if (redirect != null)
            {
                return redirect;
            }

            return View(new CustomersMaintenance
            {
                CustomerNo = string.Empty,
                Project = string.Empty,
                SubProject = string.Empty,
                TariffName = string.Empty,
                Category = string.Empty,
                Block = string.Empty,
                Sector = string.Empty,
                PloNo = string.Empty
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MCreate(CustomersMaintenance customer)
        {
            var redirect = RequireLogin();
            if (redirect != null)
            {
                return redirect;
            }

            if (ModelState.IsValid)
            {
                _context.Add(customer);
                HttpContext.Items["SkipEfAudit"] = true;
                try
                {
                    await _context.SaveChangesAsync();
                }
                finally
                {
                    HttpContext.Items.Remove("SkipEfAudit");
                }

                await _auditLogService.LogAsync(
                    CustomerAuditHelper.MCustomerTable,
                    "INSERT",
                    CustomerAuditHelper.GetMaintenanceRecordId(customer),
                    null,
                    CustomerAuditHelper.CreateMaintenanceSnapshot(customer),
                    CustomerAuditHelper.MCustomerModule);

                TempData["SuccessMessage"] = "Maintenance customer created successfully!";
                return RedirectToAction(nameof(MCustomers));
            }

            return View(customer);
        }

        public async Task<IActionResult> MEdit(int? id)
        {
            var redirect = RequireLogin();
            if (redirect != null)
            {
                return redirect;
            }

            if (id == null)
            {
                return NotFound();
            }

            var customer = await _context.CustomersMaintenance.FindAsync(id);
            if (customer == null)
            {
                return NotFound();
            }

            LoadMEditDropdowns(customer);
            return View(customer);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MEdit(int id, CustomersMaintenance customer)
        {
            var redirect = RequireLogin();
            if (redirect != null)
            {
                return redirect;
            }

            if (id != customer.Uid)
            {
                ViewBag.ErrorMessage = "Save failed: the record id in the form does not match the page id.";
                LoadMEditDropdowns(customer);
                return View(customer);
            }

            var entity = await _context.CustomersMaintenance.FindAsync(id);
            if (entity == null)
            {
                ViewBag.ErrorMessage = "Save failed: this maintenance customer was not found (it may have been deleted).";
                LoadMEditDropdowns(customer);
                return View(customer);
            }

            var oldSnapshot = CustomerAuditHelper.CreateMaintenanceSnapshot(entity);

            // Only apply fields present on the MEdit form — never wipe unbound columns to null
            FormPostedUpdateHelper.ApplyPostedProperties(entity, customer, Request.Form);

            ModelState.Clear();
            TryValidateModel(entity);
            RemoveUnpostedModelStateErrors();

            if (!ModelState.IsValid)
            {
                ViewBag.ErrorMessage = "Record was not saved. " + BuildModelStateErrorMessage();
                LoadMEditDropdowns(entity);
                return View(entity);
            }

            var newSnapshot = CustomerAuditHelper.CreateMaintenanceSnapshot(entity);
            var (oldData, newData) = AuditDiffHelper.BuildDiff(oldSnapshot, newSnapshot);

            if (oldData.Count == 0)
            {
                TempData["InfoMessage"] = "No changes detected. The record was not updated.";
                return RedirectToAction(nameof(MEdit), new { id });
            }

            HttpContext.Items["SkipEfAudit"] = true;
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                ViewBag.ErrorMessage = "Save failed: this record was changed by another user. Reload the page and try again.";
                LoadMEditDropdowns(entity);
                return View(entity);
            }
            catch (DbUpdateException ex)
            {
                ViewBag.ErrorMessage = "Save failed due to a database error: "
                    + (ex.InnerException?.Message ?? ex.Message);
                LoadMEditDropdowns(entity);
                return View(entity);
            }
            catch (Exception ex)
            {
                ViewBag.ErrorMessage = "Save failed: " + ex.Message;
                LoadMEditDropdowns(entity);
                return View(entity);
            }
            finally
            {
                HttpContext.Items.Remove("SkipEfAudit");
            }

            try
            {
                await _auditLogService.LogAsync(
                    CustomerAuditHelper.MCustomerTable,
                    "UPDATE",
                    CustomerAuditHelper.GetMaintenanceRecordId(entity),
                    oldData,
                    newData,
                    CustomerAuditHelper.MCustomerModule);
            }
            catch
            {
                // Record saved; audit failure should not block the user message.
            }

            var changedFields = string.Join(", ", oldData.Keys);
            TempData["SuccessMessage"] = string.IsNullOrWhiteSpace(changedFields)
                ? "Record saved successfully."
                : $"Record saved successfully. Updated: {changedFields}.";
            return RedirectToAction(nameof(MEdit), new { id });
        }

        private void RemoveUnpostedModelStateErrors()
        {
            var posted = new HashSet<string>(Request.Form.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (var key in ModelState.Keys.ToList())
            {
                if (string.IsNullOrEmpty(key))
                    continue;

                var root = key.Split('.', StringSplitOptions.RemoveEmptyEntries)[0];
                if (!posted.Contains(root) && !posted.Contains(key))
                    ModelState.Remove(key);
            }
        }

        private string BuildModelStateErrorMessage()
        {
            var errors = ModelState
                .Where(x => x.Value?.Errors.Count > 0)
                .SelectMany(x => x.Value!.Errors.Select(e =>
                {
                    var field = string.IsNullOrWhiteSpace(x.Key) ? "Form" : x.Key;
                    var msg = string.IsNullOrWhiteSpace(e.ErrorMessage) ? "is invalid" : e.ErrorMessage;
                    return $"{field}: {msg}";
                }))
                .Distinct()
                .ToList();

            return errors.Count == 0
                ? "Please correct the highlighted fields and try again."
                : string.Join(" ", errors);
        }

        private bool CustomersDetailExists(int id)
        {
            return _context.CustomersDetails.Any(e => e.Uid == id);
        }












        public async Task<IActionResult> Dashboard(string customerType = "E")
        {
            if (HttpContext.Session.GetString("UserName") == null)
            {
                return RedirectToAction("Index", "Login");
            }

            ViewBag.Username = HttpContext.Session.GetString("UserName");
            ViewBag.LoginTime = HttpContext.Session.GetString("LoginTime");
            ViewData["DashboardFormAction"] = "Dashboard";

            try
            {
                var model = await BuildCustomersDashboardAsync(customerType);
                return View(model);
            }
            catch (Exception ex)
            {
                ViewBag.ErrorMessage = "Error loading dashboard data: " + ex.Message;
                return View(new CustomersDashboardViewModel { CustomerType = "E" });
            }
        }

        private async Task<CustomersDashboardViewModel> BuildCustomersDashboardAsync(string customerType)
        {
            var type = string.Equals(customerType, "M", StringComparison.OrdinalIgnoreCase) ? "M" : "E";
            var model = new CustomersDashboardViewModel { CustomerType = type };

            if (type == "E")
            {
                // E-Customers → Customer Details table
                model.TotalCustomers = await _context.CustomersDetails.CountAsync();
                model.TotalProjects = await _context.CustomersDetails
                    .Where(c => c.Project != null && c.Project != "")
                    .Select(c => c.Project)
                    .Distinct()
                    .CountAsync();
                model.TotalBlocks = await _context.CustomersDetails
                    .Where(c => c.Block != null && c.Block != "")
                    .Select(c => c.Block)
                    .Distinct()
                    .CountAsync();
                model.TotalCategories = await _context.CustomersDetails
                    .Where(c => c.Category != null && c.Category != "")
                    .Select(c => c.Category)
                    .Distinct()
                    .CountAsync();

                model.ByProject = await _context.CustomersDetails
                    .Where(c => c.Project != null && c.Project != "")
                    .GroupBy(c => c.Project)
                    .Select(g => new NamedCountViewModel { Name = g.Key, Count = g.Count() })
                    .OrderByDescending(x => x.Count)
                    .ToListAsync();

                model.ByBlock = await _context.CustomersDetails
                    .Where(c => c.Block != null && c.Block != "")
                    .GroupBy(c => c.Block)
                    .Select(g => new NamedCountViewModel { Name = g.Key, Count = g.Count() })
                    .OrderByDescending(x => x.Count)
                    .Take(12)
                    .ToListAsync();

                model.ByCategory = await _context.CustomersDetails
                    .Where(c => c.Category != null && c.Category != "")
                    .GroupBy(c => c.Category)
                    .Select(g => new NamedCountViewModel { Name = g.Key, Count = g.Count() })
                    .OrderByDescending(x => x.Count)
                    .ToListAsync();
            }
            else
            {
                // M-Customers → Customers Maintenance table
                model.TotalCustomers = await _context.CustomersMaintenance.CountAsync();
                model.TotalProjects = await _context.CustomersMaintenance
                    .Where(c => c.Project != null && c.Project != "")
                    .Select(c => c.Project)
                    .Distinct()
                    .CountAsync();
                model.TotalBlocks = await _context.CustomersMaintenance
                    .Where(c => c.Block != null && c.Block != "")
                    .Select(c => c.Block)
                    .Distinct()
                    .CountAsync();
                model.TotalCategories = await _context.CustomersMaintenance
                    .Where(c => c.Category != null && c.Category != "")
                    .Select(c => c.Category)
                    .Distinct()
                    .CountAsync();

                model.ByProject = await _context.CustomersMaintenance
                    .Where(c => c.Project != null && c.Project != "")
                    .GroupBy(c => c.Project)
                    .Select(g => new NamedCountViewModel { Name = g.Key, Count = g.Count() })
                    .OrderByDescending(x => x.Count)
                    .ToListAsync();

                model.ByBlock = await _context.CustomersMaintenance
                    .Where(c => c.Block != null && c.Block != "")
                    .GroupBy(c => c.Block)
                    .Select(g => new NamedCountViewModel { Name = g.Key, Count = g.Count() })
                    .OrderByDescending(x => x.Count)
                    .Take(12)
                    .ToListAsync();

                model.ByCategory = await _context.CustomersMaintenance
                    .Where(c => c.Category != null && c.Category != "")
                    .GroupBy(c => c.Category)
                    .Select(g => new NamedCountViewModel { Name = g.Key, Count = g.Count() })
                    .OrderByDescending(x => x.Count)
                    .ToListAsync();
            }

            return model;
        }

        // Update the GetAllBlocksStatistics method
        // AJAX action to get all blocks statistics
        [HttpGet]
        public async Task<IActionResult> GetAllBlocksStatistics()
        {
            try
            {
                // Get blocks from both configuration keys
                var mohlanwalBlocks = await _context.Configurations
                    .Where(c => c.ConfigKey == "BlockMohlanwal")
                    .Select(c => c.ConfigValue)
                    .Distinct()
                    .ToListAsync();

                var orchardsBlocks = await _context.Configurations
                    .Where(c => c.ConfigKey == "BlockOrchards")
                    .Select(c => c.ConfigValue)
                    .Distinct()
                    .ToListAsync();

                // Combine all blocks
                var allBlocks = new List<string>();
                allBlocks.AddRange(mohlanwalBlocks ?? new List<string>());
                allBlocks.AddRange(orchardsBlocks ?? new List<string>());
                var blocks = allBlocks.Distinct().OrderBy(b => b).ToList();

                var statistics = new List<object>();

                foreach (var block in blocks)
                {
                    var totalCustomers = await _context.CustomersDetails
                        .Where(c => c.Block == block)
                        .CountAsync();

                    // Get projects distribution for this block
                    var projectsInBlock = await _context.CustomersDetails
                        .Where(c => c.Block == block)
                        .GroupBy(c => c.Project)
                        .Select(g => new
                        {
                            ProjectName = g.Key,
                            Count = g.Count()
                        })
                        .OrderByDescending(p => p.Count)
                        .Take(3) // Top 3 projects
                        .ToListAsync();

                    // Determine which configuration the block belongs to
                    var blockType = "Unknown";
                    if (mohlanwalBlocks != null && mohlanwalBlocks.Contains(block))
                        blockType = "Mohlanwal";
                    else if (orchardsBlocks != null && orchardsBlocks.Contains(block))
                        blockType = "Orchards";

                    statistics.Add(new
                    {
                        BlockName = block,
                        BlockType = blockType,
                        TotalCustomers = totalCustomers,
                        TopProjects = projectsInBlock
                    });
                }

                return Json(new
                {
                    success = true,
                    statistics = statistics
                });
            }
            catch (Exception ex)
            {
                return Json(new
                {
                    success = false,
                    message = $"Error: {ex.Message}"
                });
            }
        }






        // Controllers/SSQCustomersController.cs (add these methods)

        // GET: SSQCustomers/CustomersSelection
        public async Task<IActionResult> CustomersSelection()
        {
            try
            {
                // Get all projects from Configurations table where ConfigKey = "Project" or "Projects"
                var projects = await _context.Configurations
                    .Where(c => c.ConfigKey == "Project" || c.ConfigKey == "Projects")
                    .Select(c => c.ConfigValue)
                    .Distinct()
                    .OrderBy(p => p)
                    .ToListAsync();

                // Get blocks from both configuration keys
                var mohlanwalBlocks = await _context.Configurations
                    .Where(c => c.ConfigKey == "BlockMohlanwal")
                    .Select(c => c.ConfigValue)
                    .Distinct()
                    .ToListAsync();

                var orchardsBlocks = await _context.Configurations
                    .Where(c => c.ConfigKey == "BlockOrchards")
                    .Select(c => c.ConfigValue)
                    .Distinct()
                    .ToListAsync();

                // Combine all blocks
                var allBlocks = new List<string>();
                allBlocks.AddRange(mohlanwalBlocks ?? new List<string>());
                allBlocks.AddRange(orchardsBlocks ?? new List<string>());
                var blocks = allBlocks.Distinct().OrderBy(b => b).ToList();

                // Get categories from Configurations table where ConfigKey = "Category" or "Categories"
                var plotTypes = await _context.Configurations
      .Where(c => c.ConfigKey == "PlotType") // Key change here
      .Select(c => c.ConfigValue)
      .Distinct()
      .OrderBy(p => p)
      .ToListAsync();

                ViewBag.Projects = projects ?? new List<string>();
                ViewBag.Blocks = blocks ?? new List<string>();
                ViewBag.Categories = plotTypes ?? new List<string>(); // Renamed for clarity, but keep 'Categories' 
                ViewBag.MohlanwalBlocks = mohlanwalBlocks ?? new List<string>();
                ViewBag.OrchardsBlocks = orchardsBlocks ?? new List<string>();

                return View();
            }
            catch (Exception ex)
            {
                ViewBag.ErrorMessage = "Error loading selection data: " + ex.Message;
                return View();
            }
        }

        // POST: SSQCustomers/
        // 

        
        [HttpPost]
        public async Task<IActionResult> GetCustomersBySelection(string project, string block, string category)
        {
            try
            {
                var query = _context.CustomersDetails.AsQueryable();

                // Apply filters...
                if (!string.IsNullOrEmpty(project) && project != "All")
                    query = query.Where(c => c.Project == project);

                if (!string.IsNullOrEmpty(block) && block != "All")
                    query = query.Where(c => c.Block == block);

                if (!string.IsNullOrEmpty(category) && category != "All")
                    query = query.Where(c => c.PlotType == category); // Updated to PlotType

                var totalRecords = await query.CountAsync();

                // NO LONGER FETCHING CUSTOMER DETAILS
                return Json(new
                {
                    success = true,
                    totalRecords = totalRecords,  // Only returning count
                    message = $"Found {totalRecords} customer(s) matching the criteria"
                });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = $"Error: {ex.Message}" });
            }
        }

        // POST: SSQCustomers/GetAllCustomersBySelection
        [HttpPost]
        public async Task<IActionResult> GetAllCustomersBySelection(string project, string block, string category)
        {
            try
            {
                // Start with base query
                var query = _context.CustomersDetails.AsQueryable();

                // Apply filters if provided
                if (!string.IsNullOrEmpty(project) && project != "All")
                {
                    query = query.Where(c => c.Project == project);
                }

                if (!string.IsNullOrEmpty(block) && block != "All")
                {
                    query = query.Where(c => c.Block == block);
                }

                if (!string.IsNullOrEmpty(category) && category != "All")
                {
                    query = query.Where(c => c.Category == category);
                }

                // Get all customer details
                var customerDetails = await query
                    .Select(c => new CustomerDetailResult
                    {
                        CustomerNo = c.CustomerNo,
                        CustomerName = c.CustomerName,
                        CNICNo = c.Cnicno,
                        MobileNo = c.MobileNo,
                        City = c.City,
                        Sector = c.Sector,
                        Block = c.Block,
                        PlotNo = c.PloNo,
                        Project = c.Project,
                        Category = c.Category
                    })
                    .ToListAsync();

                return Json(new
                {
                    success = true,
                    customerDetails = customerDetails,
                    message = $"Retrieved {customerDetails.Count} customer(s)"
                });
            }
            catch (Exception ex)
            {
                return Json(new
                {
                    success = false,
                    message = $"Error: {ex.Message}"
                });
            }
        }





    }
}