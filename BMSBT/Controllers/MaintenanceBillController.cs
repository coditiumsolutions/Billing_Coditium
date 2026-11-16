using BMSBT.BillServices;
using BMSBT.DTO;
using BMSBT.Models;
using BMSBT.Requests;
using BMSBT.Roles;
using BMSBT.Services;
using BMSBT.ViewModels;
using DevExpress.XtraRichEdit.Import.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.Web.CodeGenerators.Mvc.Templates.BlazorIdentity.Pages;
using OfficeOpenXml;
using System.Net.Http.Headers;
using System.Security.Policy;
using System.Text.Json;
using System.Text.RegularExpressions;
using X.PagedList.Extensions;

namespace BMSBT.Controllers
{
    [CustomAuthorize("Admin,Manager, M-Bill")]
    public class MaintenanceBillController : Controller
    {

        private readonly BmsbtContext _dbContext;
        //private readonly IOperatorService _operatorService;
        private readonly MaintenanceFunctions MaintenanceFunctions;
        //private readonly OperatorDetailsService _operatorDetailsService;
        private readonly ICurrentOperatorService _operatorService;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IAuditLogService _auditLogService;



        public MaintenanceBillController(IHttpClientFactory httpClientFactory, BmsbtContext dbContext, ICurrentOperatorService operatorService, IAuditLogService auditLogService)
        {
            _dbContext = dbContext;
            MaintenanceFunctions = new MaintenanceFunctions(_dbContext);
            _operatorService = operatorService;
            _httpClientFactory = httpClientFactory;
            _auditLogService = auditLogService;
        }

        public override void OnActionExecuting(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context)
        {
            ViewBag.UserName = HttpContext.Session.GetString("UserName");
            ViewBag.LoginTime = HttpContext.Session.GetString("LoginTime");
            base.OnActionExecuting(context);
        }

        private const string MissingOperatorSetupMessage =
            "You do not have an Operator Setup record for your login. Create one under Operator Setup before generating or paying bills.";

        private bool HasOperatorSetupForCurrentUser()
        {
            var userName = HttpContext.Session.GetString("UserName");
            return OperatorSetupResolver.HasRecordForUser(_dbContext, userName);
        }

        private IActionResult? RequireOperatorSetupOrRedirect()
        {
            if (HasOperatorSetupForCurrentUser())
                return null;

            TempData["ErrorMessage"] = MissingOperatorSetupMessage;
            return RedirectToAction("Index", "OperatorSetup");
        }

        /// <summary>
        /// Session "OperatorId" may be empty when User.EmployeeId is unset; fall back to Operator Setup keyed by username.
        /// </summary>
        private async Task<string?> ResolveOperatorIdFromSessionAsync()
        {
            var userName = HttpContext.Session.GetString("UserName");
            var setup = OperatorSetupResolver.ResolveByOperatorName(_dbContext, userName);
            if (setup != null && !string.IsNullOrWhiteSpace(setup.OperatorID))
            {
                HttpContext.Session.SetString("OperatorId", setup.OperatorID);
                return setup.OperatorID;
            }

            var id = HttpContext.Session.GetString("OperatorId");
            if (!string.IsNullOrWhiteSpace(id))
                return id;

            var detailJson = HttpContext.Session.GetString("OperatorSetupDetail");
            if (!string.IsNullOrEmpty(detailJson))
            {
                try
                {
                    var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(detailJson);
                    if (dict != null && dict.TryGetValue("OperatorId", out var oid) && !string.IsNullOrWhiteSpace(oid))
                        return oid;
                }
                catch (JsonException)
                {
                    // ignore malformed session payload
                }
            }

            await Task.CompletedTask;
            return null;
        }

        public IActionResult CustomerForm()
        {
            return View();
        }


        public IActionResult Index(string project, string sector, string block, int? page)
        {
            if (HttpContext.Session.GetString("UserName") == null)
            {
                return RedirectToAction("Index", "Login");
            }


            // Populate dropdown data
            ViewBag.Projects = _dbContext.Configurations
                                 .Where(c => c.ConfigKey == "Project")
                                 .Select(c => c.ConfigValue)
                                 .ToList();


            var Sectors = _dbContext.Configurations
                                   .Where(c => c.ConfigKey == project)
                                   .Select(c => c.ConfigValue)
                                   .ToList();
            ViewBag.Sectors = Sectors;

            // Get all sectors (assuming the field is "Sector" in your database)
            ViewBag.Blocks = _dbContext.Configurations
                                  .Where(c => c.ConfigKey == "Block" + project)
                                  .Select(c => c.ConfigValue)
                                  .ToList();

            ViewBag.Tarrif = _dbContext.Tarrifs.Select(t => new { t.Uid, t.TarrifName }).ToList();

            // Apply filters
            var query = _dbContext.CustomersDetails.AsQueryable();

            if (!string.IsNullOrEmpty(project))
                query = query.Where(x => x.Project == project);

            if (!string.IsNullOrEmpty(sector))
                query = query.Where(x => x.Sector == sector);

            if (!string.IsNullOrEmpty(block))
                query = query.Where(x => x.Block == block);

            // Total Records Count
            ViewBag.TotalRecords = query.Count();
            // Calculate total records by category
            ViewBag.TotalRecordsByProject = _dbContext.CustomersDetails.Count(x => x.Project == project);
            ViewBag.TotalRecordsBySector = _dbContext.CustomersDetails.Count(x => x.Sector == sector);
            ViewBag.TotalRecordsByBlock = _dbContext.CustomersDetails.Count(x => x.Block == block);




            int pageNumber = page ?? 1;
            int pageSize = 500;

            return View(query.ToPagedList(pageNumber, pageSize));
        }


        // AJAX endpoint for cascading dropdowns
        public JsonResult GetSubprojects(string project)
        {
            if (string.IsNullOrEmpty(project))
                return Json(new List<string>());


            var SubProjects = _dbContext.Configurations
                                 .Where(c => c.ConfigKey == project)
                                 .Select(c => c.ConfigValue)
                                 .ToList();
            return Json(SubProjects);
        }


        public IActionResult MaintenanceCustomerForGeneration(int page = 1, int pageSize = 100, string tariff = null, string project = null, string plotType = null, string plotSize = null)
        {

            var query = _dbContext.CustomersDetails.AsQueryable();


            if (!string.IsNullOrEmpty(tariff))
            {
                query = query.Where(c => c.TariffName == tariff);
            }

            if (!string.IsNullOrEmpty(project))
            {
                query = query.Where(c => c.Project == project);
            }

            if (!string.IsNullOrEmpty(plotType))
            {
                query = query.Where(c => c.PlotType == plotType);
            }

            if (!string.IsNullOrEmpty(plotSize))
            {
                query = query.Where(c => c.Size == plotSize);
            }


            int totalRecords = query.Count();


            var data = query
                .OrderBy(c => c.Uid)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            ViewBag.CurrentPage = page;
            ViewBag.PageSize = pageSize;
            ViewBag.TotalRecords = totalRecords;

            return View(data);
        }


        public IActionResult GetCustomersPSPT(string project, string subproject, string tariffname)
        {
            // Check if billstatus is null or empty
            var customers = string.IsNullOrEmpty(tariffname)
                ? _dbContext.CustomersDetails
                          .Where(c => c.Project == project && c.SubProject == subproject)
            .ToList()
                : _dbContext.CustomersDetails
                          .Where(c => c.Project == project && c.SubProject == subproject && c.TariffName == tariffname)
                          .ToList();

            return PartialView("_CustomersGrid", customers);
        }














        [HttpPost]
        public IActionResult EditCustomer(CustomersDetail model)
        {
            if (model == null)
            {
                return BadRequest("Invalid customer data.");
            }

            var existingCustomer = _dbContext.CustomersDetails.FirstOrDefault(c => c.Btno == model.Btno);
            if (existingCustomer == null)
            {
                return NotFound();
            }

            existingCustomer.CustomerName = model.CustomerName;
            existingCustomer.MobileNo = model.MobileNo;
            existingCustomer.TelephoneNo = model.TelephoneNo;
            existingCustomer.BankNo = model.BankNo;
            existingCustomer.City = model.City;
            existingCustomer.SubProject = model.SubProject;
            existingCustomer.Project = model.Project;
            existingCustomer.Size = model.Size;
            existingCustomer.Block = model.Block;
            existingCustomer.Cnicno = model.Cnicno;
            existingCustomer.City = model.City;
            existingCustomer.Project = model.Project;
            existingCustomer.SubProject = model.SubProject;
            existingCustomer.TariffName = model.TariffName;
            existingCustomer.Sector = model.Sector;
            existingCustomer.Block = model.Block;
            existingCustomer.PloNo = model.PloNo;
            existingCustomer.PlotType = model.PlotType;
            existingCustomer.BtnoMaintenance = model.BtnoMaintenance;
            existingCustomer.Category = model.Category;
            existingCustomer.Ntnnumber = model.Ntnnumber;
            existingCustomer.BankNo = model.BankNo;
            existingCustomer.InstalledOn = model.InstalledOn;
            existingCustomer.FatherName = model.FatherName;
            try
            {
                _dbContext.SaveChanges();
                return RedirectToAction("Index"); // Redirect to customer list
            }
            catch (Exception ex)
            {
                ModelState.AddModelError("", "An error occurred while updating the customer.");
            }

            return View(model);
        }




       
        [HttpGet]
        public IActionResult EditCustomer(string id)
        {
            // Retrieve the customer using Btno
            var customer = _dbContext.CustomersDetails.FirstOrDefault(c => c.Btno == id);
            if (customer == null)
            {
                return NotFound();
            }

            // Retrieve all billing records for the customer (using Btno)
            var bills = _dbContext.MaintenanceBills
                          .Where(b => b.Btno == id)
                          .ToList();

            // Map customer and billing details to the composite view model
            var viewModel = new CustomerBillingViewModel
            {
                Uid = customer.Uid,
                CustomerNo = customer.CustomerNo,
                Btno = customer.Btno,
                CustomerName = customer.CustomerName,
                GeneratedMonthYear = customer.GeneratedMonthYear,
                LocationSeqNo = customer.LocationSeqNo,
                Cnicno = customer.Cnicno,
                FatherName = customer.FatherName,
                InstalledOn = customer.InstalledOn,
                MobileNo = customer.MobileNo,
                TelephoneNo = customer.TelephoneNo,
                MeterType = customer.MeterType,
                Ntnnumber = customer.Ntnnumber,
                City = customer.City,
                Project = customer.Project,
                SubProject = customer.SubProject,
                TariffName = customer.TariffName,
                BankNo = customer.BankNo,
                BtnoMaintenance = customer.BtnoMaintenance,
                Category = customer.Category,
                Block = customer.Block,
                PlotType = customer.PlotType,
                Size = customer.Size,
                Sector = customer.Sector,
                PloNo = customer.PloNo,



                MBills = bills
            };

            return View(viewModel);
        }












        [HttpPost]
        [Route("GenerateMaintenanceBills")]
        public async Task<IActionResult> GenerateMaintenanceBills([FromBody] MaintenanceBillRequest request)
        {
            if (!HasOperatorSetupForCurrentUser())
            {
                return Json(new { success = false, message = MissingOperatorSetupMessage });
            }

            // Set Operator Name
            string operatorId = HttpContext.Session.GetString("OperatorId");
            await _operatorService.InitializeAsync(operatorId);
            var currentOperator = _operatorService.GetCurrentOperator();

            // Check if CurrentMonth and CurrentYear are set
            if (string.IsNullOrEmpty(currentOperator.BillingMonth) || string.IsNullOrEmpty(currentOperator.BillingYear))
            {
                return Json(new { success = false, message = "Please Update Operator Setup" });
            }

            if (string.IsNullOrEmpty(operatorId))
            {
                return Json(new { success = false, message = "Operator ID not found in session" });
            }

            if (currentOperator == null)
            {
                return Json(new { success = false, message = "Operator details not found" });
            }



            string billingMonth = currentOperator.BillingMonth;
            string billingYear = currentOperator.BillingYear.ToString();

            if (string.IsNullOrEmpty(billingMonth) || string.IsNullOrEmpty(billingYear))
            {
                return Json(new { success = false, message = "Month and Year must be provided." });
            }


            MaintenanceFunctions.GetPreviousBillingPeriod(billingMonth, billingYear);
            string previousMonth = BillCreationState.PreviousMonth;
            string previousYear = BillCreationState.PreviousYear;
            DateOnly? IssueDate = currentOperator.IssueDate.HasValue
       ? DateOnly.FromDateTime(currentOperator.IssueDate.Value)
       : (DateOnly?)null;

            DateOnly? DueDate = currentOperator.DueDate.HasValue
                ? DateOnly.FromDateTime(currentOperator.DueDate.Value)
                : (DateOnly?)null;


            var results = new List<string>();
            var generatedBtNos = new List<string>();

            HttpContext.Items["SkipEfAudit"] = true;
            try
            {
                // Generate bills for each selected customer ID
                foreach (var customerId in request.SelectedIds)
                {
                    var customer = _dbContext.CustomersDetails.FirstOrDefault(c => c.Uid == customerId);
                    if (customer != null && !string.IsNullOrWhiteSpace(customer.Btno))
                    {
                        generatedBtNos.Add(customer.Btno.Trim());
                    }

                    // Call the function to generate the bill for each customer
                    var result = MaintenanceFunctions.GenerateBillForCustomer(customerId, billingMonth, billingYear, previousMonth, previousYear, IssueDate, DueDate);
                    results.Add(result);
                }
            }
            finally
            {
                HttpContext.Items.Remove("SkipEfAudit");
            }

            await _auditLogService.LogAsync(
                "Bills",
                "INSERT",
                generatedBtNos.Count > 0 ? string.Join(",", generatedBtNos.Take(25)) : (request.Project ?? "Bulk"),
                null,
                new
                {
                    Action = "BulkBillGeneration",
                    GeneratedCount = generatedBtNos.Count,
                    RequestedCount = request.SelectedIds?.Count ?? 0,
                    SelectedProject = request.Project,
                    SelectedMonth = request.Month,
                    SelectedYear = request.Year,
                    BillingMonth = billingMonth,
                    BillingYear = billingYear,
                    ChangedBy = HttpContext.Session.GetString("UserName") ?? "System"
                },
                "Billing");

            // Return a success message with the generated results
            return Json(new { success = true, message = "Results generated successfully!", results });
        }







        public IActionResult Generate(string project = null, string plotType = null, string plotSize = null)
        {
            var customers = _dbContext.CustomersDetails.AsQueryable();

            if (!string.IsNullOrEmpty(project))
            {
                customers = customers.Where(c => c.Project == project);
            }

            if (!string.IsNullOrEmpty(plotType))
            {
                customers = customers.Where(c => c.PlotType == plotType);
            }

            if (!string.IsNullOrEmpty(plotSize))
            {
                customers = customers.Where(c => c.Size == plotSize);
            }

            return View(customers.ToList());
        }











        [HttpGet]
        [Route("Maintenance/MaintenanceBills")]
        public IActionResult MaintenanceBills()
        {
            // Return an empty view (or you could pass an empty IPagedList<BillDTO> if needed)
            return View();
        }

        [HttpPost]
        [Route("Maintenance/MaintenanceBillsPost")]
        public IActionResult MaintenanceBillsPost(string? month, string? year)
        {
            if (string.IsNullOrEmpty(month) || string.IsNullOrEmpty(year))
            {
                ViewBag.ErrorMessage = "Both month and year must be selected.";
                return View("MaintenanceBills"); // Return the view with an error message
            }

            // Query bills joining MaintenanceBills and CustomersDetails
            var bills = (
                from bill in _dbContext.MaintenanceBills
                join customer in _dbContext.CustomersMaintenance
                     on bill.Btno equals customer.BTNo
                where bill.BillingMonth == month && bill.BillingYear == year
                select new BillDTO
                {
                    Uid = bill.Uid,
                    CustomerNo = customer.CustomerNo,
                    Btno = bill.Btno,
                    CustomerName = customer.CustomerName,
                    Cnicno = customer.CNICNo,
                    FatherName = customer.FatherName,
                    InstalledOn = customer.InstalledOn,
                    MobileNo = customer.MobileNo,
                    TelephoneNo = customer.TelephoneNo,
                    Ntnnumber = customer.NTNNumber,
                    City = customer.City,
                    Project = customer.Project,
                    SubProject = customer.SubProject,
                    TariffName = customer.TariffName,
                    BankNo = customer.BankNo,
                    BtnoMaintenance = customer.BTNo,
                    Category = customer.Category,
                    Block = customer.Block,
                    PlotType = customer.PlotStatus,
                    Size = customer.Size,
                    Sector = customer.Sector,
                    PloNo = customer.PloNo,
                    BillStatusMaint = customer.BillStatusMaint,
                    BillStatus = customer.BillStatus,
                    InvoiceNo = bill.InvoiceNo,
                    BillingMonth = bill.BillingMonth,
                    BillingYear = bill.BillingYear,
                    BillingDate = bill.BillingDate,
                    DueDate = bill.DueDate,
                    IssueDate = bill.IssueDate,
                    ValidDate = bill.ValidDate,
                    PaymentStatus = bill.PaymentStatus,
                    PaymentDate = bill.PaymentDate,
                    PaymentMethod = bill.PaymentMethod,
                    BankDetail = bill.BankDetail,
               
                    TaxAmount = bill.TaxAmount,
                    BillAmountInDueDate = bill.BillAmountInDueDate,
                    BillSurcharge = bill.BillSurcharge,
                    BillAmountAfterDueDate = bill.BillAmountAfterDueDate
                }
            ).ToList();

            if (!bills.Any())
            {
                ViewBag.ErrorMessage = "No bills found for the selected month and year.";
            }

            // Optionally, convert to a paged list (adjust page number and page size as needed)
            var pagedBills = bills.ToPagedList(1, 5000);
            return View("MaintenanceBills", pagedBills); // Pass the view model to the view
        }



        // GET: MaintenanceBills
        public async Task<IActionResult> MaintenanceBillMS()
        {
            return View(await _dbContext.MaintenanceBills.ToListAsync());
        }







        [HttpGet]
        [Route("Maintenance/Details/{id}")]
        public IActionResult Details(string id)
        {
            // Fetch the bill by ID
            var bill = _dbContext.MaintenanceBills.FirstOrDefault(b => b.InvoiceNo == id);

            // Handle case where the bill does not exist
            if (bill == null)
            {
                ViewBag.ErrorMessage = "Bill not found.";
                return RedirectToAction("MaintenanceBills");
            }

            // Return the bill to the Details view
            return View(bill);
        }






        [Route("Maintenance/PrintMaintMultiBill")]
        [HttpPost]
     
        public async Task<IActionResult> PrintMaintMultiBill([FromBody] PrintBillRequest request)
        {

            try
            {


                if (string.IsNullOrEmpty(request.uids))
                {
                    return BadRequest("No UIDs provided");
                }

                var client = _httpClientFactory.CreateClient();
                client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/pdf"));

                //var url = $"https://localhost:7050/api/MaintenanceBill/GetMaintenanceBillByUid?uids={request.uids}";

                var url = $"http://172.20.229.3:84/api/MaintenanceBill/GetMaintenanceBillByUid?uids={request.uids}";

                var response = await client.GetAsync(url);


                if (response.IsSuccessStatusCode)
                {
                    var pdfData = await response.Content.ReadAsByteArrayAsync();

                    if (pdfData == null || pdfData.Length == 0)
                    {

                        return BadRequest("Received empty PDF data");
                    }

                    Response.Headers.Add("Content-Disposition", "attachment; filename=MaintenanceBill.pdf");
                    return File(pdfData, "application/pdf");
                }

                var errorContent = await response.Content.ReadAsStringAsync();

                return StatusCode((int)response.StatusCode, $"API Error: {errorContent}");
            }
            catch (Exception ex)
            {

                return StatusCode(500, $"Internal server error: {ex.Message}");
            }
        }


        [Route("Maintenance/MaintTariff")]
        public IActionResult MaintTariff(string project, string category, string plotType, string size, int? page)
        {
            int pageSize = 20; // Number of records per page
            int pageNumber = (page ?? 1); // If no page is specified, default to the first page

            var categoryFilter = !string.IsNullOrEmpty(category) ? category : plotType;

            var query = _dbContext.MaintenanceTarrifs.AsQueryable();

            if (!string.IsNullOrEmpty(project))
            {
                query = query.Where(t => t.Project == project);
            }

            if (!string.IsNullOrEmpty(categoryFilter))
            {
                query = query.Where(t => t.Category == categoryFilter);
            }

            if (!string.IsNullOrWhiteSpace(size))
            {
                var sizeFilter = size.Trim();
                query = query.Where(t => t.Size == sizeFilter);
            }

            // Prepare dropdown data
            ViewBag.Projects = _dbContext.MaintenanceTarrifs
                .Select(t => t.Project)
                .Where(p => p != null)
                .Distinct()
                .OrderBy(p => p)
                .ToList();

            var dbCategories = _dbContext.MaintenanceTarrifs
                .Select(t => t.Category)
                .Where(c => c != null)
                .Select(c => c!)
                .Distinct()
                .ToList();
            ViewBag.Categories = dbCategories
                .Union(new[] { "Apartment" })
                .OrderBy(c => c)
                .ToList();

            ViewBag.Sizes = SplitConfigValues("Sizes");

            ViewBag.SelectedProject = project;
            ViewBag.SelectedCategory = categoryFilter;
            ViewBag.SelectedSize = size;

            // Convert to paginated list
            var paginatedList = query.ToPagedList(pageNumber, pageSize);

            // Pass the paginated list to the view
            return View(paginatedList);
        }





        [Route("Maintenance/CreateTariff")]
        public IActionResult CreateTariff()
        {
            ViewBag.Projects = new List<string> { "Mohlanwal", "Orchards", "All" };

            return View();
        }

        [Route("Maintenance/CreateTariff")]
        [HttpPost]
        public IActionResult CreateTariff(MaintenanceTarrif model)
        {
            
                _dbContext.MaintenanceTarrifs.Add(model);
                _dbContext.SaveChanges();
                return RedirectToAction("MaintTariff"); // Redirect to the list view after saving
           
           
        }

        public IActionResult EditTariff(int id)
        {
            var tariff = _dbContext.MaintenanceTarrifs.Find(id);
            if (tariff == null)
            {
                TempData["ErrorMessage"] = "Tariff not found.";
                return RedirectToAction("MaintTariff");
            }

            ViewBag.Projects = new List<string> { "All", "Mohlanwal", "Orchards" };
            return View(tariff);
        }

        // POST: Update Tariff
        [HttpPost]
        public IActionResult EditTariff(MaintenanceTarrif model)
        {
            if (ModelState.IsValid)
            {
                var existingTariff = _dbContext.MaintenanceTarrifs.Find(model.Uid);
                if (existingTariff != null)
                {
                    existingTariff.Project = model.Project;
                    existingTariff.Category = model.Category;
                    existingTariff.Size = model.Size;
                    existingTariff.Charges = model.Charges;
                    existingTariff.Tax = model.Tax;
                    existingTariff.History = model.History;

                    _dbContext.SaveChanges();
                    TempData["SuccessMessage"] = "Tariff updated successfully!";
                    return RedirectToAction(nameof(MaintTariff), new
                    {
                        project = "",
                        category = "",
                        size = model.Size
                    });
                }
            }
            TempData["ErrorMessage"] = "Error updating tariff.";
            ViewBag.Projects = new List<string> { "All", "Mohlanwal", "Orchards" };
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Route("Maintenance/DeleteTariff")]
        public IActionResult DeleteTariff(int id, string? project, string? category, string? size)
        {
            var tariff = _dbContext.MaintenanceTarrifs.Find(id);
            if (tariff == null)
            {
                TempData["ErrorMessage"] = "Tariff not found.";
                return RedirectToAction(nameof(MaintTariff), new { project, category, size });
            }

            _dbContext.MaintenanceTarrifs.Remove(tariff);
            _dbContext.SaveChanges();
            TempData["SuccessMessage"] = "Tariff deleted successfully.";
            return RedirectToAction(nameof(MaintTariff), new { project, category, size });
        }








        public async Task<IActionResult> PaymentForm()
        {
            var blocked = RequireOperatorSetupOrRedirect();
            if (blocked != null)
                return blocked;

            var operatorId = await ResolveOperatorIdFromSessionAsync();

            if (string.IsNullOrWhiteSpace(operatorId))
            {
                TempData["ErrorMessage"] = "Operator ID not found. Add your user to Operator Setup or set Employee ID on the user profile, then log in again.";
                return RedirectToAction("Index", "OperatorSetup");
            }

            try
            {
                await _operatorService.InitializeAsync(operatorId);
                var currentOperator = _operatorService.GetCurrentOperator();

                var model = new BillViewModel
                {
                    BillingMonth = currentOperator.BillingMonth,
                    BillingYear = currentOperator.BillingYear,
                    PaymentType = "Paid"
                };

                return PaymentFormView(model);
            }
            catch (KeyNotFoundException)
            {
                TempData["ErrorMessage"] = "No operator setup row matches your Operator ID. Please update Operator Setup.";
                return PaymentFormView(new BillViewModel { PaymentType = "Paid" });
            }
        }

        /// <summary>Same Pay Bill UI, but finds bills from a scanned barcode string.</summary>
        [HttpGet]
        public async Task<IActionResult> BarcodePayments()
        {
            var blocked = RequireOperatorSetupOrRedirect();
            if (blocked != null)
                return blocked;

            var operatorId = await ResolveOperatorIdFromSessionAsync();

            if (string.IsNullOrWhiteSpace(operatorId))
            {
                TempData["ErrorMessage"] = "Operator ID not found. Add your user to Operator Setup or set Employee ID on the user profile, then log in again.";
                return RedirectToAction("Index", "OperatorSetup");
            }

            try
            {
                await _operatorService.InitializeAsync(operatorId);
                var currentOperator = _operatorService.GetCurrentOperator();

                var model = new BillViewModel
                {
                    BillingMonth = currentOperator.BillingMonth,
                    BillingYear = currentOperator.BillingYear,
                    PaymentType = "Paid",
                    PaymentUi = PaymentUiBarcode
                };

                return BarcodePaymentFormView(model);
            }
            catch (KeyNotFoundException)
            {
                TempData["ErrorMessage"] = "No operator setup row matches your Operator ID. Please update Operator Setup.";
                return BarcodePaymentFormView(new BillViewModel { PaymentUi = PaymentUiBarcode, PaymentType = "Paid" });
            }
        }

        /// <summary>GET alias for the pay / open-bill page (same as PaymentForm).</summary>
        [HttpGet]
        public Task<IActionResult> OpenBill() => PaymentForm();

        private const string PaymentUiBarcode = "Barcode";

        private IActionResult PaymentFormView(BillViewModel model)
        {
            if (IsBarcodePaymentUi(model.PaymentUi))
                return BarcodePaymentFormView(model);

            PopulatePaymentFormDropdowns();
            if (string.IsNullOrWhiteSpace(model.PaymentType))
                model.PaymentType = "Paid";
            return View("PaymentForm", model);
        }

        private IActionResult BarcodePaymentFormView(BillViewModel model)
        {
            PopulatePaymentFormDropdowns();
            model.PaymentUi = PaymentUiBarcode;
            if (string.IsNullOrWhiteSpace(model.PaymentType))
                model.PaymentType = "Paid";
            return View("BarcodePaymentForm", model);
        }

        private static bool IsBarcodePaymentUi(string? paymentUi) =>
            string.Equals(paymentUi?.Trim(), PaymentUiBarcode, StringComparison.OrdinalIgnoreCase);

        private void PopulatePaymentFormDropdowns()
        {
            var paymentTypes = SplitConfigValues("PaymentType", "PaymentTypes");
            if (!paymentTypes.Any(v => string.Equals(v, "Other Amount", StringComparison.OrdinalIgnoreCase)))
                paymentTypes.Add("Other Amount");
            if (!paymentTypes.Any(v => string.Equals(v, "Advance Paid", StringComparison.OrdinalIgnoreCase)))
                paymentTypes.Add("Advance Paid");

            ViewBag.PaymentTypeList = paymentTypes
                .Select(v => new SelectListItem { Text = v, Value = v })
                .ToList();

            ViewBag.BankBranchList = SplitConfigValues("Banks")
                .Select(v => new SelectListItem { Text = v, Value = v })
                .ToList();

            ViewBag.PaymentMethodList = SplitConfigValues("PaymentMethod", "PaymmentMethod")
                .Select(v => new SelectListItem { Text = v, Value = v })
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

        private const string BillSourceComparison = "Comparison";
        private const string BillSourceMaintenance = "Maintenance";

        /// <summary>
        /// AJAX: find a bill by tracking number, billing month, and year.
        /// Prefers MBill_Comparison; falls back to MaintenanceBills when the comparison row is missing.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult LookupBill(string btno, string billingMonth, string billingYear)
        {
            if (!HasOperatorSetupForCurrentUser())
            {
                return Json(new BillLookupResponse
                {
                    Found = false,
                    Message = MissingOperatorSetupMessage
                });
            }

            if (string.IsNullOrWhiteSpace(btno))
            {
                return Json(new BillLookupResponse
                {
                    Found = false,
                    Message = "Tracking number is required."
                });
            }

            if (string.IsNullOrWhiteSpace(billingMonth))
            {
                return Json(new BillLookupResponse
                {
                    Found = false,
                    Message = "Billing month is required."
                });
            }

            if (string.IsNullOrWhiteSpace(billingYear))
            {
                return Json(new BillLookupResponse
                {
                    Found = false,
                    Message = "Billing year is required."
                });
            }

            return LookupBillCore(btno, billingMonth, billingYear);
        }

        /// <summary>
        /// AJAX: parse barcode like *BTL-30168 October 2026* then look up the bill.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult LookupBillByBarcode(string barCode)
        {
            if (!HasOperatorSetupForCurrentUser())
            {
                return Json(new BillLookupResponse
                {
                    Found = false,
                    Message = MissingOperatorSetupMessage
                });
            }

            if (!TryParseMaintenanceBarcode(barCode, out var btno, out var billingMonth, out var billingYear, out var parseError))
            {
                return Json(new BillLookupResponse
                {
                    Found = false,
                    Message = parseError
                });
            }

            return LookupBillCore(btno, billingMonth, billingYear);
        }

        private IActionResult LookupBillCore(string btno, string billingMonth, string billingYear)
        {
            try
            {
                var comparison = FindComparisonBill(btno, billingMonth, billingYear, asNoTracking: true);
                if (comparison != null)
                {
                    var amount = comparison.BillAmountInDueDate
                        ?? (comparison.MaintCharges.HasValue
                            ? (int)Math.Round(comparison.MaintCharges.Value, MidpointRounding.AwayFromZero)
                            : (int?)null)
                        ?? comparison.BillAmountAfterDueDate
                        ?? 0;

                    return Json(new BillLookupResponse
                    {
                        Found = true,
                        Uid = comparison.Uid,
                        Source = BillSourceComparison,
                        Btno = comparison.Btno,
                        CustomerName = comparison.CustomerName,
                        BillingMonth = comparison.BillingMonth,
                        BillingYear = comparison.BillingYear,
                        Amount = amount,
                        BillAmountInDueDate = comparison.BillAmountInDueDate ?? amount,
                        BillAmountAfterDueDate = comparison.BillAmountAfterDueDate,
                        PaymentStatus = comparison.PaymentStatus,
                        ReferenceNumber = comparison.CustomerNo
                    });
                }

                var liveBill = FindMaintenanceBill(btno, billingMonth, billingYear, asNoTracking: true);
                if (liveBill != null)
                {
                    var amount = liveBill.BillAmountInDueDate
                        ?? liveBill.MaintCharges
                        ?? liveBill.BillAmountAfterDueDate
                        ?? 0;

                    return Json(new BillLookupResponse
                    {
                        Found = true,
                        Uid = liveBill.Uid,
                        Source = BillSourceMaintenance,
                        Btno = liveBill.Btno,
                        CustomerName = liveBill.CustomerName,
                        BillingMonth = liveBill.BillingMonth,
                        BillingYear = liveBill.BillingYear,
                        Amount = amount,
                        BillAmountInDueDate = liveBill.BillAmountInDueDate ?? amount,
                        BillAmountAfterDueDate = liveBill.BillAmountAfterDueDate,
                        PaymentStatus = liveBill.PaymentStatus,
                        ReferenceNumber = liveBill.CustomerNo
                    });
                }

                return Json(new BillLookupResponse
                {
                    Found = false,
                    Message = BuildBillNotFoundMessage(btno, billingMonth, billingYear)
                });
            }
            catch (Exception)
            {
                return Json(new BillLookupResponse
                {
                    Found = false,
                    Message = "Unable to look up the bill. Please try again."
                });
            }
        }

        /// <summary>
        /// Accepts *BTL-30168 October 2026* or BTL-30168 October 2026.
        /// </summary>
        private static bool TryParseMaintenanceBarcode(
            string? barCode,
            out string btno,
            out string billingMonth,
            out string billingYear,
            out string errorMessage)
        {
            btno = string.Empty;
            billingMonth = string.Empty;
            billingYear = string.Empty;
            errorMessage = "Invalid barcode format. Expected: *BTL-XXXXX Month Year*";

            if (string.IsNullOrWhiteSpace(barCode))
            {
                errorMessage = "Please enter or scan a barcode.";
                return false;
            }

            var value = barCode.Trim();
            if (value.StartsWith('*') && value.EndsWith('*') && value.Length >= 2)
                value = value[1..^1].Trim();

            var match = Regex.Match(
                value,
                @"^([A-Za-z0-9\-]+)\s+([A-Za-z]+)\s+(\d{4})$",
                RegexOptions.CultureInvariant);

            if (!match.Success)
                return false;

            btno = match.Groups[1].Value.Trim();
            billingMonth = MaintenanceBillDuplicateChecker.ToDisplayMonth(match.Groups[2].Value.Trim());
            billingYear = match.Groups[3].Value.Trim();

            if (string.IsNullOrWhiteSpace(btno) ||
                string.IsNullOrWhiteSpace(billingMonth) ||
                string.IsNullOrWhiteSpace(billingYear))
            {
                return false;
            }

            errorMessage = string.Empty;
            return true;
        }

        private string BuildBillNotFoundMessage(string btno, string billingMonth, string billingYear)
        {
            var trimmedBt = btno.Trim();
            var displayMonth = MaintenanceBillDuplicateChecker.ToDisplayMonth(billingMonth);
            var year = billingYear.Trim();

            var other = _dbContext.MaintenanceBills.AsNoTracking()
                .Where(e => e.Btno != null && e.Btno.Trim() == trimmedBt)
                .OrderByDescending(e => e.Uid)
                .Select(e => new { e.BillingMonth, e.BillingYear })
                .FirstOrDefault();

            if (other == null)
            {
                other = _dbContext.MBillComparisons.AsNoTracking()
                    .Where(e => e.Btno != null && e.Btno.Trim() == trimmedBt)
                    .OrderByDescending(e => e.Uid)
                    .Select(e => new { e.BillingMonth, e.BillingYear })
                    .FirstOrDefault();
            }

            if (other != null)
            {
                var otherMonth = MaintenanceBillDuplicateChecker.ToDisplayMonth(other.BillingMonth);
                return $"No bill for {trimmedBt} in {displayMonth} {year}. Latest found: {otherMonth} {other.BillingYear}.";
            }

            return "No bill found for this Tracking No and Month";
        }

        /// <summary>
        /// Latest MBill_Comparison row for the selected BT number, billing month, and billing year.
        /// Month and year accept the usual format variants (September / 09 / 9).
        /// </summary>
        private MBillComparison? FindComparisonBill(string? btno, string? billingMonth, string? billingYear, string? paymentStatus = null, bool asNoTracking = false)
        {
            if (string.IsNullOrWhiteSpace(btno) || string.IsNullOrWhiteSpace(billingMonth) || string.IsNullOrWhiteSpace(billingYear))
                return null;

            var trimmedBt = btno.Trim();
            var months = MaintenanceBillDuplicateChecker.MonthVariants(billingMonth);
            var years = MaintenanceBillDuplicateChecker.YearVariants(billingYear);
            if (months.Count == 0 || years.Count == 0)
                return null;

            var query = asNoTracking
                ? _dbContext.MBillComparisons.AsNoTracking()
                : _dbContext.MBillComparisons.AsQueryable();

            query = query.Where(e =>
                e.Btno != null &&
                e.BillingMonth != null &&
                e.BillingYear != null &&
                e.Btno.Trim() == trimmedBt &&
                months.Contains(e.BillingMonth) &&
                years.Contains(e.BillingYear));

            if (!string.IsNullOrWhiteSpace(paymentStatus))
            {
                var status = paymentStatus.Trim();
                query = query.Where(e => e.PaymentStatus == status);
            }

            return query
                .OrderByDescending(e => e.Uid)
                .FirstOrDefault();
        }

        /// <summary>AJAX: update payment status on the bill found by Find Bill (comparison and/or live MaintenanceBills).</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult UpdateBillPaymentStatus(int uid, string paymentStatus, string? bankBranch, string? billSource = null)
        {
            try
            {
                if (!HasOperatorSetupForCurrentUser())
                {
                    return Json(new BillStatusUpdateResponse
                    {
                        Success = false,
                        Message = MissingOperatorSetupMessage
                    });
                }

                if (string.IsNullOrWhiteSpace(paymentStatus))
                    paymentStatus = "Paid";

                var status = paymentStatus.Trim();
                var paidOn = DateOnly.FromDateTime(DateTime.Now);
                var bank = string.IsNullOrWhiteSpace(bankBranch) ? null : bankBranch.Trim();
                var isPaid = status.Equals("Paid", StringComparison.OrdinalIgnoreCase);
                var source = NormalizeBillSource(billSource);

                MBillComparison? comparison = null;
                MaintenanceBill? liveBill = null;

                if (source == BillSourceMaintenance)
                {
                    liveBill = _dbContext.MaintenanceBills.FirstOrDefault(b => b.Uid == uid);
                    if (liveBill != null)
                        comparison = FindComparisonBill(liveBill.Btno, liveBill.BillingMonth, liveBill.BillingYear);
                }
                else
                {
                    comparison = _dbContext.MBillComparisons.FirstOrDefault(b => b.Uid == uid);
                    if (comparison != null)
                        liveBill = FindMaintenanceBill(comparison.Btno, comparison.BillingMonth, comparison.BillingYear);
                    else
                    {
                        // Legacy callers without BillSource: try live table if comparison Uid miss.
                        liveBill = _dbContext.MaintenanceBills.FirstOrDefault(b => b.Uid == uid);
                        if (liveBill != null)
                            comparison = FindComparisonBill(liveBill.Btno, liveBill.BillingMonth, liveBill.BillingYear);
                    }
                }

                if (comparison == null && liveBill == null)
                {
                    return Json(new BillStatusUpdateResponse
                    {
                        Success = false,
                        Message = "Bill not found."
                    });
                }

                if (comparison != null)
                {
                    comparison.PaymentStatus = status;
                    comparison.PaymentDate = isPaid ? paidOn : null;
                    if (isPaid && bank != null)
                        comparison.BankDetail = bank;
                    comparison.LastUpdated = DateTime.UtcNow;
                }

                if (liveBill != null)
                {
                    liveBill.PaymentStatus = status;
                    liveBill.PaymentDate = isPaid ? paidOn : null;
                    if (isPaid && bank != null)
                        liveBill.BankDetail = bank;
                    liveBill.LastUpdated = DateTime.UtcNow;
                }

                _dbContext.SaveChanges();

                return Json(new BillStatusUpdateResponse
                {
                    Success = true,
                    Message = "Bill status updated successfully",
                    PaymentStatus = comparison?.PaymentStatus ?? liveBill?.PaymentStatus
                });
            }
            catch (Exception)
            {
                return Json(new BillStatusUpdateResponse
                {
                    Success = false,
                    Message = "Unable to update status. Please try again."
                });
            }
        }

        private static string NormalizeBillSource(string? billSource)
        {
            if (string.Equals(billSource?.Trim(), BillSourceMaintenance, StringComparison.OrdinalIgnoreCase))
                return BillSourceMaintenance;
            return BillSourceComparison;
        }

        private MaintenanceBill? FindMaintenanceBill(string? btno, string? billingMonth, string? billingYear, bool asNoTracking = false)
        {
            if (string.IsNullOrWhiteSpace(btno) || string.IsNullOrWhiteSpace(billingMonth) || string.IsNullOrWhiteSpace(billingYear))
                return null;

            var trimmedBt = btno.Trim();
            var months = MaintenanceBillDuplicateChecker.MonthVariants(billingMonth);
            var years = MaintenanceBillDuplicateChecker.YearVariants(billingYear);
            if (months.Count == 0 || years.Count == 0)
                return null;

            var query = asNoTracking
                ? _dbContext.MaintenanceBills.AsNoTracking()
                : _dbContext.MaintenanceBills.AsQueryable();

            return query
                .Where(e =>
                    e.Btno != null &&
                    e.BillingMonth != null &&
                    e.BillingYear != null &&
                    e.Btno.Trim() == trimmedBt &&
                    months.Contains(e.BillingMonth) &&
                    years.Contains(e.BillingYear))
                .OrderByDescending(e => e.Uid)
                .FirstOrDefault();
        }





        [HttpPost]
        public IActionResult OpenBill(BillViewModel model)
        {
            var blocked = RequireOperatorSetupOrRedirect();
            if (blocked != null)
                return blocked;

            if (string.IsNullOrEmpty(model.BillingMonth) ||
                string.IsNullOrEmpty(model.BillingYear) ||
                string.IsNullOrEmpty(model.Btno))
            {
                ModelState.AddModelError("", "Please provide Billing Month, Billing Year, and Btno.");
                return PaymentFormView(model);
            }

            var bill = FindMaintenanceBill(model.Btno, model.BillingMonth, model.BillingYear);
            if (bill == null || !string.Equals(bill.PaymentStatus, "Unpaid", StringComparison.OrdinalIgnoreCase))
            {
                TempData["ErrorMessage"] = "No unpaid bill found for selected month.";
                return PaymentFormView(model);
            }
            // Update the model with values from the database
            model.ReferenceNumber = bill.CustomerNo;
            model.CustomerName = bill.CustomerName;
            model.BillUid = bill.Uid;
            model.BillSource = BillSourceMaintenance;

            ModelState.Clear();
            return PaymentFormView(model);
        }









        [HttpPost]
        public IActionResult MarkPaid(BillViewModel model)
        {
            var blocked = RequireOperatorSetupOrRedirect();
            if (blocked != null)
                return blocked;

            var bill = FindMaintenanceBill(model.Btno, model.BillingMonth, model.BillingYear);
            if (bill == null || !string.Equals(bill.PaymentStatus, "Unpaid", StringComparison.OrdinalIgnoreCase))
            {
                TempData["ErrorMessage"] = "No unpaid bill found for selected month.";
                return PaymentFormView(model);
            }

            var status = string.IsNullOrEmpty(model.PaymentType) ? "Paid" : model.PaymentType;
            var paidOn = model.PaidOn.HasValue
                ? DateOnly.FromDateTime(model.PaidOn.Value)
                : DateOnly.FromDateTime(DateTime.Now);

            bill.PaymentStatus = status;
            bill.PaymentDate = paidOn;
            bill.BankDetail = model.BankBranch;
            if (model.PaidAmount.HasValue)
                bill.PaidAmount = model.PaidAmount;
            bill.LastUpdated = DateTime.UtcNow;

            var comparisonBill = FindComparisonBill(model.Btno, model.BillingMonth, model.BillingYear);
            if (comparisonBill != null)
            {
                comparisonBill.PaymentStatus = status;
                comparisonBill.PaymentDate = paidOn;
                comparisonBill.BankDetail = model.BankBranch;
                if (model.PaidAmount.HasValue)
                    comparisonBill.PaidAmount = model.PaidAmount;
                comparisonBill.LastUpdated = DateTime.UtcNow;
            }

            _dbContext.SaveChanges();

            TempData["SuccessMessage"] = "Bill marked as paid successfully!";
            ModelState.Clear();
            return PaymentFormView(model);
        }

        /// <summary>
        /// Saves payment fields to the currently loaded MBill_Comparison bill (and matching MaintenanceBills row).
        /// Advance Paid: PaidAmount must exceed Amount After Due Date; AdvanceAmount = PaidAmount - AmountInDueDate; status saved as Paid.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult PayNow(BillViewModel model)
        {
            var blocked = RequireOperatorSetupOrRedirect();
            if (blocked != null)
                return blocked;

            if (model.BillUid == null || model.BillUid <= 0)
            {
                TempData["ErrorMessage"] = "Please find a bill first.";
                return PaymentFormView(model);
            }

            var paymentType = (model.PaymentType ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(paymentType))
                paymentType = "Paid";

            if ((IsOtherAmountPayment(paymentType) || IsAdvancePaidPayment(paymentType))
                && (!model.PaidAmount.HasValue || model.PaidAmount.Value <= 0))
            {
                TempData["ErrorMessage"] = IsAdvancePaidPayment(paymentType)
                    ? "Paid Amount is required when Payment Type is Advance Paid."
                    : "Paid Amount is required when Payment Type is Other Amount.";
                return PaymentFormView(model);
            }

            var source = NormalizeBillSource(model.BillSource);
            MBillComparison? comparisonBill = null;
            MaintenanceBill? liveBill = null;

            if (source == BillSourceMaintenance)
            {
                liveBill = _dbContext.MaintenanceBills.FirstOrDefault(b => b.Uid == model.BillUid.Value);
                if (liveBill != null)
                    comparisonBill = FindComparisonBill(liveBill.Btno, liveBill.BillingMonth, liveBill.BillingYear);
            }
            else
            {
                comparisonBill = _dbContext.MBillComparisons.FirstOrDefault(b => b.Uid == model.BillUid.Value);
                if (comparisonBill != null)
                    liveBill = FindMaintenanceBill(comparisonBill.Btno, comparisonBill.BillingMonth, comparisonBill.BillingYear);
            }

            if (comparisonBill == null && liveBill == null)
            {
                TempData["ErrorMessage"] = "Bill not found.";
                return PaymentFormView(model);
            }

            var amountInDue = comparisonBill?.BillAmountInDueDate ?? liveBill?.BillAmountInDueDate;
            var amountAfterDue = comparisonBill?.BillAmountAfterDueDate ?? liveBill?.BillAmountAfterDueDate;

            var paidOn = model.PaidOn.HasValue
                ? DateOnly.FromDateTime(model.PaidOn.Value)
                : DateOnly.FromDateTime(DateTime.Now);

            var paidAmount = ResolvePaidAmount(model, amountInDue, amountAfterDue);

            if ((IsOtherAmountPayment(paymentType) || IsAdvancePaidPayment(paymentType))
                && (!paidAmount.HasValue || paidAmount.Value <= 0))
            {
                TempData["ErrorMessage"] = IsAdvancePaidPayment(paymentType)
                    ? "Paid Amount is required when Payment Type is Advance Paid."
                    : "Paid Amount is required when Payment Type is Other Amount.";
                return PaymentFormView(model);
            }

            if (IsAdvancePaidPayment(paymentType) && paidAmount.HasValue)
            {
                var inDue = amountInDue ?? 0;
                var afterDue = amountAfterDue ?? 0;
                if (paidAmount.Value <= inDue || paidAmount.Value <= afterDue)
                {
                    TempData["ErrorMessage"] =
                        "For Advance Paid, Paid Amount must be greater than Bill Amount In Due Date and Bill Amount After Due Date.";
                    return PaymentFormView(model);
                }
            }

            var advanceAmount = ResolveAdvanceAmount(
                paymentType,
                paidAmount,
                amountInDue,
                amountAfterDue);

            // Advance Paid is recorded as Paid status; AdvanceAmount holds the surplus.
            var statusToSave = IsAdvancePaidPayment(paymentType) ? "Paid" : paymentType;

            if (comparisonBill != null)
                ApplyPaymentToBill(comparisonBill, statusToSave, paidOn, model.BankBranch, model.PaymentMethod, paidAmount, advanceAmount);

            if (liveBill != null)
                ApplyPaymentToBill(liveBill, statusToSave, paidOn, model.BankBranch, model.PaymentMethod, paidAmount, advanceAmount);
            else if (comparisonBill != null)
            {
                liveBill = FindMaintenanceBill(comparisonBill.Btno, comparisonBill.BillingMonth, comparisonBill.BillingYear);
                if (liveBill != null)
                    ApplyPaymentToBill(liveBill, statusToSave, paidOn, model.BankBranch, model.PaymentMethod, paidAmount, advanceAmount);
            }

            _dbContext.SaveChanges();

            model.BillPaymentStatus = statusToSave;
            model.PaidAmount = paidAmount;
            model.PaidOn = paidOn.ToDateTime(TimeOnly.MinValue);
            model.PaymentType = paymentType;
            model.BillSource = comparisonBill != null ? BillSourceComparison : BillSourceMaintenance;
            if (comparisonBill != null)
                model.BillUid = comparisonBill.Uid;
            else if (liveBill != null)
                model.BillUid = liveBill.Uid;

            TempData["SuccessMessage"] = advanceAmount.HasValue && advanceAmount.Value > 0
                ? $"Payment saved successfully. Advance Amount: {advanceAmount.Value}"
                : "Payment saved successfully.";
            ModelState.Clear();
            if (IsBarcodePaymentUi(model.PaymentUi))
                model.BarCode = null;
            return PaymentFormView(model);
        }

        private static bool IsOtherAmountPayment(string? paymentType) =>
            string.Equals(paymentType?.Trim(), "Other Amount", StringComparison.OrdinalIgnoreCase);

        private static bool IsAdvancePaidPayment(string? paymentType) =>
            string.Equals(paymentType?.Trim(), "Advance Paid", StringComparison.OrdinalIgnoreCase);

        private static bool IsPaidWithSurcharge(string? paymentType) =>
            string.Equals(paymentType?.Trim(), "Paid with Surcharge", StringComparison.OrdinalIgnoreCase);

        private static bool IsPaidPayment(string? paymentType) =>
            string.Equals(paymentType?.Trim(), "Paid", StringComparison.OrdinalIgnoreCase);

        private static int? ResolvePaidAmount(BillViewModel model, MBillComparison bill) =>
            ResolvePaidAmount(model, bill.BillAmountInDueDate, bill.BillAmountAfterDueDate);

        private static int? ResolvePaidAmount(BillViewModel model, int? billAmountInDueDate, int? billAmountAfterDueDate)
        {
            var paymentType = model.PaymentType;
            if (IsPaidPayment(paymentType))
                return model.PaidAmount ?? billAmountInDueDate;
            if (IsPaidWithSurcharge(paymentType))
                return model.PaidAmount ?? billAmountAfterDueDate;
            return model.PaidAmount;
        }

        /// <summary>
        /// Advance Paid: if PaidAmount &gt; AmountAfterDueDate,
        /// AdvanceAmount = PaidAmount - AmountInDueDate.
        /// Other Amount: same surplus formula when paid exceeds in-due or after-due.
        /// </summary>
        private static int? ResolveAdvanceAmount(string paymentType, int? paidAmount, int? amountInDueDate, int? amountAfterDueDate)
        {
            if (!paidAmount.HasValue)
                return null;

            var paid = paidAmount.Value;
            var inDue = amountInDueDate ?? 0;
            var afterDue = amountAfterDueDate ?? 0;

            if (IsAdvancePaidPayment(paymentType))
            {
                if (paid > afterDue)
                {
                    var remaining = paid - inDue;
                    return remaining > 0 ? remaining : null;
                }

                return null;
            }

            if (IsOtherAmountPayment(paymentType))
            {
                if (paid > inDue || paid > afterDue)
                {
                    var remaining = paid - inDue;
                    return remaining > 0 ? remaining : null;
                }
            }

            return null;
        }

        private static void ApplyPaymentToBill(MBillComparison bill, string paymentType, DateOnly paidOn, string? bankBranch, string? paymentMethod, int? paidAmount, int? advanceAmount)
        {
            bill.PaymentStatus = paymentType;
            bill.PaymentDate = paidOn;
            if (!string.IsNullOrWhiteSpace(bankBranch))
                bill.BankDetail = bankBranch.Trim();
            if (!string.IsNullOrWhiteSpace(paymentMethod))
                bill.PaymentMethod = paymentMethod.Trim();
            if (paidAmount.HasValue)
                bill.PaidAmount = paidAmount;
            bill.AdvanceAmount = advanceAmount;
            bill.LastUpdated = DateTime.UtcNow;
        }

        private static void ApplyPaymentToBill(MaintenanceBill bill, string paymentType, DateOnly paidOn, string? bankBranch, string? paymentMethod, int? paidAmount, int? advanceAmount)
        {
            bill.PaymentStatus = paymentType;
            bill.PaymentDate = paidOn;
            if (!string.IsNullOrWhiteSpace(bankBranch))
                bill.BankDetail = bankBranch.Trim();
            if (!string.IsNullOrWhiteSpace(paymentMethod))
                bill.PaymentMethod = paymentMethod.Trim();
            if (paidAmount.HasValue)
                bill.PaidAmount = paidAmount;
            bill.AdvanceAmount = advanceAmount;
            bill.LastUpdated = DateTime.UtcNow;
        }

        private const string ExcelPaymentPreviewSessionKey = "ExcelPaymentPreviewRows";

        /// <summary>GET: upload Excel payment file (MAINT BILLS PAYMENT FILE format).</summary>
        [HttpGet]
        public async Task<IActionResult> ExcelPayment()
        {
            var blocked = RequireOperatorSetupOrRedirect();
            if (blocked != null)
                return blocked;

            var operatorId = await ResolveOperatorIdFromSessionAsync();
            if (string.IsNullOrWhiteSpace(operatorId))
            {
                TempData["ErrorMessage"] = "Operator ID not found. Add your user to Operator Setup or set Employee ID on the user profile, then log in again.";
                return RedirectToAction("Index", "OperatorSetup");
            }

            try
            {
                await _operatorService.InitializeAsync(operatorId);
                var currentOperator = _operatorService.GetCurrentOperator();
                ViewBag.BillingMonth = currentOperator.BillingMonth;
                ViewBag.BillingYear = currentOperator.BillingYear;
            }
            catch (KeyNotFoundException)
            {
                TempData["ErrorMessage"] = "No operator setup row matches your Operator ID. Please update Operator Setup.";
            }

            return View();
        }

        /// <summary>Download blank template matching MAINT BILLS PAYMENT FILE columns.</summary>
        [HttpGet]
        public IActionResult DownloadExcelPaymentTemplate()
        {
            var blocked = RequireOperatorSetupOrRedirect();
            if (blocked != null)
                return blocked;

            ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
            using var package = new ExcelPackage();
            var ws = package.Workbook.Worksheets.Add("MAINT FILE MAIN");
            ws.Cells[2, 1].Value = "MAINTENANCE BILL PAID ON " + DateTime.Now.ToString("dd-MMM-yy").ToUpperInvariant();
            ws.Cells[5, 1].Value = "Sr No";
            ws.Cells[5, 2].Value = "BTL";
            ws.Cells[5, 3].Value = "Billing Month";
            ws.Cells[5, 4].Value = "Paid On";
            ws.Cells[5, 5].Value = "Payment Method";
            ws.Cells[5, 6].Value = "Previous Status";
            ws.Cells[5, 7].Value = "Current Status";
            ws.Cells[5, 8].Value = "Account Dept";
            ws.Cells[6, 1].Value = 1;
            ws.Cells[6, 2].Value = "BTL-10001";
            ws.Cells[6, 3].Value = "October 2026";
            ws.Cells[6, 4].Value = DateTime.Today;
            ws.Cells[6, 4].Style.Numberformat.Format = "dd-mmm-yy";
            ws.Cells[6, 5].Value = "Import Excel";
            ws.Cells[6, 6].Value = "Unpaid";
            ws.Cells[6, 7].Value = "Paid";
            ws.Cells[6, 8].Value = "Account Dept";
            ws.Cells[5, 1, 5, 8].Style.Font.Bold = true;
            ws.Cells.AutoFitColumns();

            var bytes = package.GetAsByteArray();
            return File(bytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "MAINT_BILLS_PAYMENT_FILE.xlsx");
        }

        /// <summary>Parse Excel and preview rows matched by BTL + Billing Month from the file.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PreviewExcelPayment(IFormFile file)
        {
            var blocked = RequireOperatorSetupOrRedirect();
            if (blocked != null)
                return blocked;

            var operatorId = await ResolveOperatorIdFromSessionAsync();
            if (string.IsNullOrWhiteSpace(operatorId))
            {
                TempData["ErrorMessage"] = "Operator ID not found. Add your user to Operator Setup or set Employee ID on the user profile, then log in again.";
                return RedirectToAction("Index", "OperatorSetup");
            }

            try
            {
                await _operatorService.InitializeAsync(operatorId);
            }
            catch (KeyNotFoundException)
            {
                TempData["ErrorMessage"] = "No operator setup row matches your Operator ID. Please update Operator Setup.";
                return View("ExcelPayment");
            }

            if (file == null || file.Length == 0)
            {
                TempData["ErrorMessage"] = "Please select a valid Excel file (.xlsx).";
                return View("ExcelPayment");
            }

            var ext = Path.GetExtension(file.FileName)?.ToLowerInvariant();
            if (ext != ".xlsx" && ext != ".xls")
            {
                TempData["ErrorMessage"] = "Only Excel files (.xlsx / .xls) are allowed.";
                return View("ExcelPayment");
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
                    return View("ExcelPayment");
                }

                var headerRow = FindExcelPaymentHeaderRow(worksheet);
                if (headerRow <= 0)
                {
                    TempData["ErrorMessage"] =
                        "Could not find header row. Expected columns: Sr No, BTL, Billing Month, Paid On, Payment Method, Previous Status, Current Status, Account Dept.";
                    return View("ExcelPayment");
                }

                var headerMap = BuildExcelPaymentHeaderMap(worksheet, headerRow);
                if (!headerMap.ContainsKey("btl") || !headerMap.ContainsKey("billingmonth"))
                {
                    TempData["ErrorMessage"] =
                        "Header row must include BTL and Billing Month (e.g. October 2026). Download the Excel Payment template.";
                    return View("ExcelPayment");
                }

                if (!headerMap.ContainsKey("currentstatus") && !headerMap.ContainsKey("paymenttype"))
                {
                    TempData["ErrorMessage"] =
                        "Header row must include Current Status (column G). Download the Excel Payment template.";
                    return View("ExcelPayment");
                }

                var preview = BuildExcelPaymentPreview(worksheet, headerMap, headerRow, file.FileName);
                HttpContext.Session.SetString(
                    ExcelPaymentPreviewSessionKey,
                    JsonSerializer.Serialize(preview.Rows.Where(r => r.Status == "Ready").ToList()));

                return View("ExcelPayment", preview);
            }
            catch (Exception ex)
            {
                TempData["ErrorMessage"] = $"Preview failed: {ex.Message}";
                return View("ExcelPayment");
            }
        }

        /// <summary>Apply previously previewed Ready Excel payment rows.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult ConfirmExcelPayment()
        {
            var blocked = RequireOperatorSetupOrRedirect();
            if (blocked != null)
                return blocked;

            var json = HttpContext.Session.GetString(ExcelPaymentPreviewSessionKey);
            if (string.IsNullOrWhiteSpace(json))
            {
                TempData["ErrorMessage"] = "No preview data found. Upload the Excel file again to preview.";
                return View("ExcelPayment");
            }

            List<ExcelPaymentPreviewRow>? rows;
            try
            {
                rows = JsonSerializer.Deserialize<List<ExcelPaymentPreviewRow>>(json);
            }
            catch
            {
                rows = null;
            }

            if (rows == null || rows.Count == 0)
            {
                TempData["ErrorMessage"] = "Preview contained no rows ready to apply.";
                HttpContext.Session.Remove(ExcelPaymentPreviewSessionKey);
                return View("ExcelPayment");
            }

            var result = new ExcelPaymentResultViewModel();
            const int saveEvery = 100;
            var pending = 0;

            foreach (var row in rows)
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(row.Btno) || !row.BillUid.HasValue)
                    {
                        result.Skipped++;
                        result.Messages.Add($"Excel row {row.ExcelRow}: missing bill — skipped.");
                        continue;
                    }

                    var paymentType = string.IsNullOrWhiteSpace(row.CurrentStatus) ? "Paid" : row.CurrentStatus.Trim();
                    if (IsOtherAmountPayment(paymentType) || IsAdvancePaidPayment(paymentType))
                    {
                        result.Skipped++;
                        result.Messages.Add($"Excel row {row.ExcelRow} ({row.Btno}): {paymentType} requires Paid Amount — skipped.");
                        continue;
                    }

                    MBillComparison? comparisonBill = null;
                    MaintenanceBill? liveBill = null;
                    var source = NormalizeBillSource(row.BillSource);

                    if (source == BillSourceMaintenance)
                    {
                        liveBill = _dbContext.MaintenanceBills.FirstOrDefault(b => b.Uid == row.BillUid.Value);
                        if (liveBill != null)
                            comparisonBill = FindComparisonBill(liveBill.Btno, liveBill.BillingMonth, liveBill.BillingYear);
                    }
                    else
                    {
                        comparisonBill = _dbContext.MBillComparisons.FirstOrDefault(b => b.Uid == row.BillUid.Value);
                        if (comparisonBill != null)
                            liveBill = FindMaintenanceBill(comparisonBill.Btno, comparisonBill.BillingMonth, comparisonBill.BillingYear);
                    }

                    if (comparisonBill == null && liveBill == null)
                    {
                        result.Failed++;
                        result.Messages.Add($"Excel row {row.ExcelRow} ({row.Btno}): bill not found — failed.");
                        continue;
                    }

                    var amountInDue = comparisonBill?.BillAmountInDueDate ?? liveBill?.BillAmountInDueDate;
                    var amountAfterDue = comparisonBill?.BillAmountAfterDueDate ?? liveBill?.BillAmountAfterDueDate;
                    var paidOn = row.PaidOn.HasValue
                        ? DateOnly.FromDateTime(row.PaidOn.Value)
                        : DateOnly.FromDateTime(DateTime.Now);

                    var paidAmount = ResolvePaidAmount(
                        new BillViewModel { PaymentType = paymentType, PaidAmount = null },
                        amountInDue,
                        amountAfterDue);

                    var statusToSave = IsAdvancePaidPayment(paymentType) ? "Paid" : paymentType;
                    var advanceAmount = ResolveAdvanceAmount(paymentType, paidAmount, amountInDue, amountAfterDue);

                    if (comparisonBill != null)
                        ApplyPaymentToBill(comparisonBill, statusToSave, paidOn, row.AccountDept, row.PaymentMethod, paidAmount, advanceAmount);

                    if (liveBill != null)
                        ApplyPaymentToBill(liveBill, statusToSave, paidOn, row.AccountDept, row.PaymentMethod, paidAmount, advanceAmount);
                    else if (comparisonBill != null)
                    {
                        liveBill = FindMaintenanceBill(comparisonBill.Btno, comparisonBill.BillingMonth, comparisonBill.BillingYear);
                        if (liveBill != null)
                            ApplyPaymentToBill(liveBill, statusToSave, paidOn, row.AccountDept, row.PaymentMethod, paidAmount, advanceAmount);
                    }

                    result.Applied++;
                    pending++;
                    if (pending >= saveEvery)
                    {
                        _dbContext.SaveChanges();
                        pending = 0;
                    }
                }
                catch (Exception ex)
                {
                    result.Failed++;
                    result.Messages.Add($"Excel row {row.ExcelRow} ({row.Btno}): {ex.Message}");
                }
            }

            if (pending > 0)
                _dbContext.SaveChanges();

            HttpContext.Session.Remove(ExcelPaymentPreviewSessionKey);
            ViewBag.ImportResult = result;
            TempData["SuccessMessage"] =
                $"Excel payments applied. Saved: {result.Applied}, Skipped: {result.Skipped}, Failed: {result.Failed}.";
            return View("ExcelPayment");
        }

        private ExcelPaymentPreviewViewModel BuildExcelPaymentPreview(
            ExcelWorksheet worksheet,
            Dictionary<string, int> headerMap,
            int headerRow,
            string? fileName)
        {
            var preview = new ExcelPaymentPreviewViewModel
            {
                FileName = fileName
            };

            var endRow = worksheet.Dimension!.End.Row;
            var periodCache = new Dictionary<string, (Dictionary<string, MBillComparison> Comparison, Dictionary<string, MaintenanceBill> Live)>(
                StringComparer.OrdinalIgnoreCase);

            for (var row = headerRow + 1; row <= endRow; row++)
            {
                var btno = GetExcelPaymentCell(worksheet, row, headerMap, "btl");
                var srNo = GetExcelPaymentCell(worksheet, row, headerMap, "srno");
                var excelBillingMonth = GetExcelPaymentCell(worksheet, row, headerMap, "billingmonth");
                var paidOnRaw = GetExcelPaymentCellRaw(worksheet, row, headerMap, "paidon");
                var paymentMethod = GetExcelPaymentCell(worksheet, row, headerMap, "paymentmethod");
                var previousStatus = GetExcelPaymentCell(worksheet, row, headerMap, "previousstatus");
                var currentStatus = GetExcelPaymentCell(worksheet, row, headerMap, "currentstatus")
                    ?? GetExcelPaymentCell(worksheet, row, headerMap, "paymenttype");
                var accountDept = GetExcelPaymentCell(worksheet, row, headerMap, "accountdept");

                if (string.IsNullOrWhiteSpace(btno)
                    && string.IsNullOrWhiteSpace(srNo)
                    && string.IsNullOrWhiteSpace(excelBillingMonth)
                    && paidOnRaw == null
                    && string.IsNullOrWhiteSpace(paymentMethod)
                    && string.IsNullOrWhiteSpace(previousStatus)
                    && string.IsNullOrWhiteSpace(currentStatus)
                    && string.IsNullOrWhiteSpace(accountDept))
                {
                    continue;
                }

                var previewRow = new ExcelPaymentPreviewRow
                {
                    ExcelRow = row,
                    SrNo = srNo,
                    Btno = string.IsNullOrWhiteSpace(btno) ? null : btno.Trim(),
                    ExcelBillingMonth = string.IsNullOrWhiteSpace(excelBillingMonth) ? null : excelBillingMonth.Trim(),
                    PaidOn = ParseExcelPaymentDate(paidOnRaw),
                    PaymentMethod = string.IsNullOrWhiteSpace(paymentMethod) ? null : paymentMethod.Trim(),
                    PreviousStatus = string.IsNullOrWhiteSpace(previousStatus) ? null : previousStatus.Trim(),
                    CurrentStatus = string.IsNullOrWhiteSpace(currentStatus) ? "Paid" : currentStatus.Trim(),
                    AccountDept = string.IsNullOrWhiteSpace(accountDept) ? null : accountDept.Trim()
                };

                preview.TotalRows++;

                if (string.IsNullOrWhiteSpace(previewRow.Btno))
                {
                    previewRow.Status = "Fail";
                    previewRow.Message = "BTL is required.";
                    preview.FailCount++;
                    preview.Rows.Add(previewRow);
                    continue;
                }

                if (!TryParseExcelBillingMonthYear(previewRow.ExcelBillingMonth, out var billingMonth, out var billingYear))
                {
                    previewRow.Status = "Fail";
                    previewRow.Message = "Billing Month is required (e.g. October 2026).";
                    preview.FailCount++;
                    preview.Rows.Add(previewRow);
                    continue;
                }

                previewRow.BillingMonth = billingMonth;
                previewRow.BillingYear = billingYear;

                if (!previewRow.PaidOn.HasValue)
                {
                    previewRow.Status = "Fail";
                    previewRow.Message = "Paid On date is missing or invalid.";
                    preview.FailCount++;
                    preview.Rows.Add(previewRow);
                    continue;
                }

                if (string.IsNullOrWhiteSpace(previewRow.CurrentStatus))
                {
                    previewRow.Status = "Fail";
                    previewRow.Message = "Current Status (column G) is required.";
                    preview.FailCount++;
                    preview.Rows.Add(previewRow);
                    continue;
                }

                if (IsOtherAmountPayment(previewRow.CurrentStatus) || IsAdvancePaidPayment(previewRow.CurrentStatus))
                {
                    previewRow.Status = "Skip";
                    previewRow.Message = $"{previewRow.CurrentStatus} is not supported in Excel Payment (Paid Amount required).";
                    preview.SkipCount++;
                    preview.Rows.Add(previewRow);
                    continue;
                }

                var periodKey = $"{billingMonth}|{billingYear}";
                if (!periodCache.TryGetValue(periodKey, out var lookups))
                {
                    lookups = LoadExcelPaymentPeriodLookups(billingMonth, billingYear);
                    periodCache[periodKey] = lookups;
                }

                lookups.Comparison.TryGetValue(previewRow.Btno, out var comparison);
                lookups.Live.TryGetValue(previewRow.Btno, out var live);

                if (comparison == null && live == null)
                {
                    previewRow.Status = "Skip";
                    previewRow.Message = $"No bill found for {previewRow.Btno} {billingMonth} {billingYear}.";
                    preview.SkipCount++;
                    preview.Rows.Add(previewRow);
                    continue;
                }

                if (comparison != null)
                {
                    previewRow.BillSource = BillSourceComparison;
                    previewRow.BillUid = comparison.Uid;
                    previewRow.DbPaymentStatus = comparison.PaymentStatus;
                    previewRow.AmountInDue = comparison.BillAmountInDueDate;
                    previewRow.AmountAfterDue = comparison.BillAmountAfterDueDate;
                }
                else if (live != null)
                {
                    previewRow.BillSource = BillSourceMaintenance;
                    previewRow.BillUid = live.Uid;
                    previewRow.DbPaymentStatus = live.PaymentStatus;
                    previewRow.AmountInDue = live.BillAmountInDueDate;
                    previewRow.AmountAfterDue = live.BillAmountAfterDueDate;
                }

                if (string.Equals(previewRow.DbPaymentStatus, previewRow.CurrentStatus, StringComparison.OrdinalIgnoreCase))
                {
                    previewRow.Status = "Skip";
                    previewRow.Message = $"Already {previewRow.DbPaymentStatus} — no change.";
                    preview.SkipCount++;
                    preview.Rows.Add(previewRow);
                    continue;
                }

                previewRow.Status = "Ready";
                previewRow.Message = $"Match {previewRow.Btno} {billingMonth} {billingYear}: {previewRow.DbPaymentStatus ?? "—"} → {previewRow.CurrentStatus}.";
                preview.ReadyCount++;
                preview.Rows.Add(previewRow);
            }

            if (preview.ReadyCount == 0 && preview.TotalRows > 0)
                preview.Messages.Add("No rows are ready to apply. Check Skip/Fail messages below.");

            return preview;
        }

        private (Dictionary<string, MBillComparison> Comparison, Dictionary<string, MaintenanceBill> Live)
            LoadExcelPaymentPeriodLookups(string billingMonth, string billingYear)
        {
            var comparisonLookup = new Dictionary<string, MBillComparison>(StringComparer.OrdinalIgnoreCase);
            var liveLookup = new Dictionary<string, MaintenanceBill>(StringComparer.OrdinalIgnoreCase);

            var months = MaintenanceBillDuplicateChecker.MonthVariants(billingMonth);
            var years = MaintenanceBillDuplicateChecker.YearVariants(billingYear);
            if (months.Count == 0 || years.Count == 0)
                return (comparisonLookup, liveLookup);

            var comparisons = _dbContext.MBillComparisons.AsNoTracking()
                .Where(e =>
                    e.Btno != null &&
                    e.BillingMonth != null &&
                    e.BillingYear != null &&
                    months.Contains(e.BillingMonth) &&
                    years.Contains(e.BillingYear))
                .OrderByDescending(e => e.Uid)
                .ToList();

            foreach (var bill in comparisons)
            {
                var key = bill.Btno!.Trim();
                if (!comparisonLookup.ContainsKey(key))
                    comparisonLookup[key] = bill;
            }

            var liveBills = _dbContext.MaintenanceBills.AsNoTracking()
                .Where(e =>
                    e.Btno != null &&
                    e.BillingMonth != null &&
                    e.BillingYear != null &&
                    months.Contains(e.BillingMonth) &&
                    years.Contains(e.BillingYear))
                .OrderByDescending(e => e.Uid)
                .ToList();

            foreach (var bill in liveBills)
            {
                var key = bill.Btno!.Trim();
                if (!liveLookup.ContainsKey(key))
                    liveLookup[key] = bill;
            }

            return (comparisonLookup, liveLookup);
        }

        private static bool TryParseExcelBillingMonthYear(string? value, out string billingMonth, out string billingYear)
        {
            billingMonth = string.Empty;
            billingYear = string.Empty;
            if (string.IsNullOrWhiteSpace(value))
                return false;

            var text = Regex.Replace(value.Trim(), @"\s+", " ");
            var match = Regex.Match(
                text,
                @"^([A-Za-z]+|\d{1,2})[ \-/]+(\d{4})$",
                RegexOptions.CultureInvariant);
            if (!match.Success)
                return false;

            billingMonth = MaintenanceBillDuplicateChecker.ToDisplayMonth(match.Groups[1].Value.Trim());
            billingYear = match.Groups[2].Value.Trim();
            return !string.IsNullOrWhiteSpace(billingMonth) && !string.IsNullOrWhiteSpace(billingYear);
        }

        private static int FindExcelPaymentHeaderRow(ExcelWorksheet worksheet)
        {
            var rows = Math.Min(worksheet.Dimension!.End.Row, 20);
            var cols = worksheet.Dimension.End.Column;
            for (var r = 1; r <= rows; r++)
            {
                var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (var c = 1; c <= cols; c++)
                {
                    var text = worksheet.Cells[r, c].Text?.Trim();
                    if (string.IsNullOrWhiteSpace(text))
                        continue;
                    keys.Add(NormalizeExcelPaymentHeader(text));
                }

                if (keys.Contains("btl") && keys.Contains("billingmonth"))
                    return r;

                if (keys.Contains("btl") && (keys.Contains("paidon") || keys.Contains("currentstatus") || keys.Contains("paymenttype")))
                    return r;
            }

            return -1;
        }

        private static Dictionary<string, int> BuildExcelPaymentHeaderMap(ExcelWorksheet worksheet, int headerRow)
        {
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var colCount = worksheet.Dimension!.End.Column;
            for (var col = 1; col <= colCount; col++)
            {
                var raw = worksheet.Cells[headerRow, col].Text?.Trim();
                if (string.IsNullOrWhiteSpace(raw))
                    continue;

                var key = NormalizeExcelPaymentHeader(raw);
                if (string.IsNullOrEmpty(key) || map.ContainsKey(key))
                    continue;

                map[key] = col;
            }

            return map;
        }

        private static string NormalizeExcelPaymentHeader(string header)
        {
            var compact = new string(header
                .Trim()
                .ToLowerInvariant()
                .Where(c => char.IsLetterOrDigit(c))
                .ToArray());

            return compact switch
            {
                "srno" or "sr" or "sno" or "serialno" => "srno",
                "btl" or "btno" or "bt" or "btnumber" or "trackingno" or "trackingnumber" => "btl",
                "billingmonth" or "billingperiod" or "billmonth" or "monthyear" => "billingmonth",
                "paidon" or "paymentdate" or "paiddate" => "paidon",
                "paymentmethod" or "paymethod" or "method" => "paymentmethod",
                "previousstatus" or "oldstatus" or "priorstatus" => "previousstatus",
                "currentstatus" or "newstatus" => "currentstatus",
                "paymenttype" or "paytype" or "type" or "paymentstatus" => "paymenttype",
                "accountdept" or "accountdepartment" or "bank" or "bankbranch" or "bankdetail" or "branch" => "accountdept",
                _ => compact
            };
        }

        private static string? GetExcelPaymentCell(ExcelWorksheet worksheet, int row, Dictionary<string, int> headerMap, string key)
        {
            if (!headerMap.TryGetValue(key, out var col))
                return null;
            return worksheet.Cells[row, col].Text?.Trim();
        }

        private static object? GetExcelPaymentCellRaw(ExcelWorksheet worksheet, int row, Dictionary<string, int> headerMap, string key)
        {
            if (!headerMap.TryGetValue(key, out var col))
                return null;
            return worksheet.Cells[row, col].Value;
        }

        private static DateTime? ParseExcelPaymentDate(object? value)
        {
            if (value == null)
                return null;

            if (value is DateTime dt)
                return dt.Date;

            if (value is double oa)
            {
                try
                {
                    return DateTime.FromOADate(oa).Date;
                }
                catch
                {
                    return null;
                }
            }

            var text = value.ToString()?.Trim();
            if (string.IsNullOrWhiteSpace(text))
                return null;

            if (DateTime.TryParse(text, out var parsed))
                return parsed.Date;

            string[] formats =
            {
                "dd-MMM-yy", "dd-MMM-yyyy", "dd/MM/yyyy", "d/M/yyyy",
                "dd-MM-yyyy", "yyyy-MM-dd", "MM/dd/yyyy"
            };

            if (DateTime.TryParseExact(text, formats, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out parsed))
                return parsed.Date;

            return null;
        }

        [HttpPost]
        public IActionResult PayMaintMultiBill([FromBody] List<string> uids)
        {
            if (!HasOperatorSetupForCurrentUser())
            {
                return Json(new { success = false, message = MissingOperatorSetupMessage });
            }

            if (uids == null || uids.Count == 0)
            {
                return BadRequest("No bills selected.");
            }

            try
            {
                int processedCount = 0;
                int alreadyPaidCount = 0;
                List<string> alreadyPaidBills = new List<string>();

                foreach (var uid in uids)
                {
                    var bill = _dbContext.MaintenanceBills.FirstOrDefault(b => b.Uid.ToString() == uid);
                    if (bill != null)
                    {
                        if (bill.PaymentStatus == "Paid")
                        {
                            alreadyPaidBills.Add(uid);
                            alreadyPaidCount++; // Increment already paid count
                            continue; // Skip already paid bills
                        }

                        bill.PaymentStatus = "Paid";
                        bill.PaymentDate = DateOnly.FromDateTime(DateTime.Now);
                        processedCount++;
                    }
                }

                _dbContext.SaveChanges();

                return Ok(new
                {
                    message = $"Successfully Paid {processedCount} bills! already Paid Bills Are {alreadyPaidCount} ",
                    processedCount = processedCount,
                    alreadyPaidCount = alreadyPaidCount,
                    processedUids = uids.Except(alreadyPaidBills),
                    alreadyPaidUids = alreadyPaidBills
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, "An error occurred while processing payments.");
            }
        }






        [HttpGet]
        public ActionResult EditMBill(int uid)
        {
            if (uid == null)
            {
                return NotFound();
            }

            // Retrieve the bill from the database using the provided UID
            var bill = _dbContext.MaintenanceBills.FirstOrDefault(b => b.Uid == uid);
            if (bill == null)
            {
                return NotFound("Bill not found");
            }

            // Return the edit view with the bill model
            return View(bill);
        }




        
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> EditMBill(MaintenanceBill model)
        {
            var billToUpdate = _dbContext.MaintenanceBills.FirstOrDefault(b => b.Uid == model.Uid);
            if (billToUpdate == null)
            {
                return NotFound("Bill not found");
            }

            var oldSnapshot = CreateBillSnapshot(billToUpdate);

            // Update all properties
            billToUpdate.InvoiceNo = model.InvoiceNo;
            billToUpdate.CustomerNo = model.CustomerNo;
            billToUpdate.CustomerName = model.CustomerName;
            billToUpdate.Btno = model.Btno;
            billToUpdate.BillingMonth = model.BillingMonth;
            billToUpdate.BillingYear = model.BillingYear;
            billToUpdate.BillingDate = model.BillingDate;
            billToUpdate.DueDate = model.DueDate;

            billToUpdate.IssueDate = model.IssueDate;
            billToUpdate.ValidDate = model.ValidDate;

            billToUpdate.MeterNo = model.MeterNo;
            billToUpdate.PaymentStatus = model.PaymentStatus;
            billToUpdate.PaymentDate = model.PaymentDate;
            billToUpdate.PaymentMethod = model.PaymentMethod;
            billToUpdate.BankDetail = model.BankDetail;
            billToUpdate.LastUpdated = DateTime.Now;
            billToUpdate.BillAmountInDueDate = model.BillAmountInDueDate;
            billToUpdate.BillSurcharge = model.BillSurcharge;
            billToUpdate.BillAmountAfterDueDate = model.BillAmountAfterDueDate;

            var newSnapshot = CreateBillSnapshot(billToUpdate);
            var (oldData, newData) = BuildDiff(oldSnapshot, newSnapshot);

            HttpContext.Items["SkipEfAudit"] = true;
            try
            {
                await _dbContext.SaveChangesAsync();
            }
            finally
            {
                HttpContext.Items.Remove("SkipEfAudit");
            }

            if (oldData.Count > 0)
            {
                await _auditLogService.LogAsync(
                    "Bills",
                    "UPDATE",
                    string.IsNullOrWhiteSpace(billToUpdate.Btno) ? billToUpdate.Uid.ToString() : billToUpdate.Btno,
                    oldData,
                    newData,
                    "Billing");
            }

            ViewBag.Message = "Bill Update Sucessfully";
            return View(model);
        }

        private static Dictionary<string, object?> CreateBillSnapshot(MaintenanceBill bill)
        {
            return new Dictionary<string, object?>
            {
                ["InvoiceNo"] = bill.InvoiceNo,
                ["CustomerNo"] = bill.CustomerNo,
                ["CustomerName"] = bill.CustomerName,
                ["Btno"] = bill.Btno,
                ["BillingMonth"] = bill.BillingMonth,
                ["BillingYear"] = bill.BillingYear,
                ["BillingDate"] = bill.BillingDate?.ToString("yyyy-MM-dd"),
                ["DueDate"] = bill.DueDate?.ToString("yyyy-MM-dd"),
                ["IssueDate"] = bill.IssueDate?.ToString("yyyy-MM-dd"),
                ["ValidDate"] = bill.ValidDate?.ToString("yyyy-MM-dd"),
                ["MeterNo"] = bill.MeterNo,
                ["PaymentStatus"] = bill.PaymentStatus,
                ["PaymentDate"] = bill.PaymentDate?.ToString("yyyy-MM-dd"),
                ["PaymentMethod"] = bill.PaymentMethod,
                ["BankDetail"] = bill.BankDetail,
                ["BillAmountInDueDate"] = bill.BillAmountInDueDate,
                ["BillSurcharge"] = bill.BillSurcharge,
                ["BillAmountAfterDueDate"] = bill.BillAmountAfterDueDate
            };
        }

        private static (Dictionary<string, object?> oldData, Dictionary<string, object?> newData) BuildDiff(
            IReadOnlyDictionary<string, object?> oldValues,
            IReadOnlyDictionary<string, object?> newValues)
        {
            var oldData = new Dictionary<string, object?>();
            var newData = new Dictionary<string, object?>();

            foreach (var key in oldValues.Keys)
            {
                oldValues.TryGetValue(key, out var oldValue);
                newValues.TryGetValue(key, out var newValue);

                if (Equals(oldValue, newValue))
                {
                    continue;
                }

                oldData[key] = oldValue;
                newData[key] = newValue;
            }

            return (oldData, newData);
        }

        public class PrintBillRequest
        {
            public string category { get; set; }
            public string uids { get; set; }
            public string project { get; set; }
            public string sector { get; set; }
            public string block { get; set; }
            public string month { get; set; }
            public string year { get; set; }
            public string tariffType { get; set; }
        }
    }
}




