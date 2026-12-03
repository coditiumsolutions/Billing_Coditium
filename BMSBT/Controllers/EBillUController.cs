using BMSBT.BillServices;
using BMSBT.DTO;
using BMSBT.Models;
using BMSBT.Requests;
using BMSBT.Roles;
using BMSBT.Services;
using BMSBT.ViewModels;
using DevExpress.CodeParser;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using X.PagedList.Extensions;
using X.PagedList;
using static BMSBT.Controllers.MaintenanceBillController;

namespace BMSBT.Controllers
{
   
    public class EBillUController : Controller
    {
        private readonly BmsbtContext _dbContext;
        private readonly ElectrcityFunctions ElectrcityFunctions;
        private readonly ICurrentOperatorService _operatorService;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IEBillComparisonArchiveService _comparisonArchiveService;

        public EBillUController(
            IHttpClientFactory httpClientFactory,
            BmsbtContext dbContext,
            ICurrentOperatorService operatorService,
            IEBillComparisonArchiveService comparisonArchiveService)
        {
            _dbContext = dbContext;
            ElectrcityFunctions = new ElectrcityFunctions(_dbContext);
            _operatorService = operatorService;
            _httpClientFactory = httpClientFactory;
            _comparisonArchiveService = comparisonArchiveService;
        }

        public override void OnActionExecuting(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context)
        {
            ViewBag.UserName = HttpContext.Session.GetString("UserName");
            ViewBag.LoginTime = HttpContext.Session.GetString("LoginTime");
            base.OnActionExecuting(context);
        }





        // Electricity Home dashboard
        public IActionResult Index(string month, string year, string project, bool generate = false)
        {
            if (HttpContext.Session.GetString("UserName") == null)
            {
                return RedirectToAction("Index", "Login");
            }

            var model = new DTO.DashboardViewModel();

            string currentMonth = DateTime.Now.ToString("MMMM");
            string currentYear = DateTime.Now.Year.ToString();

            month = string.IsNullOrWhiteSpace(month) ? null : month.Trim();
            year = string.IsNullOrWhiteSpace(year) ? null : year.Trim();
            project = string.IsNullOrWhiteSpace(project) ? null : project.Trim();

            try
            {
                model.Projects = _dbContext.CustomersDetails
                    .AsNoTracking()
                    .Where(c => c.Project != null && c.Project.Trim() != "")
                    .Select(c => c.Project.Trim())
                    .Distinct()
                    .OrderBy(p => p)
                    .ToList();

                model.Months = new List<string>
                {
                    "January", "February", "March", "April", "May", "June",
                    "July", "August", "September", "October", "November", "December"
                };

                ViewBag.SelectedMonth = month ?? currentMonth;
                ViewBag.SelectedYear = year ?? currentYear;
                ViewBag.SelectedProject = project;

                if (!generate)
                {
                    model.Years = Enumerable.Range(DateTime.Now.Year - 10, 11)
                        .Select(y => y.ToString())
                        .Reverse()
                        .ToList();
                    ViewBag.HasResults = false;
                    return View(model);
                }

                month = month ?? currentMonth;
                year = year ?? currentYear;

                model.Years = _dbContext.ElectricityBills
                    .AsNoTracking()
                    .Where(b => b.BillingYear != null && b.BillingYear.Trim() != "")
                    .Select(b => b.BillingYear!.Trim())
                    .Distinct()
                    .OrderByDescending(y => y)
                    .ToList();

                if (!model.Years.Contains(year))
                {
                    model.Years.Insert(0, year);
                }

                var customersQuery = _dbContext.CustomersDetails.AsNoTracking().AsQueryable();
                if (!string.IsNullOrWhiteSpace(project))
                {
                    customersQuery = customersQuery.Where(c =>
                        c.Project != null && c.Project.Trim() == project);
                }

                model.TotalCustomers = customersQuery.Count();

                var billsQuery =
                    from bill in _dbContext.ElectricityBills.AsNoTracking()
                    join customer in _dbContext.CustomersDetails.AsNoTracking()
                        on bill.Btno equals customer.Btno
                    where bill.BillingMonth == month
                          && bill.BillingYear == year
                    select new { bill, customer };

                if (!string.IsNullOrWhiteSpace(project))
                {
                    billsQuery = billsQuery.Where(x =>
                        x.customer.Project != null &&
                        x.customer.Project.Trim() == project);
                }

                var periodBills = billsQuery
                    .AsEnumerable()
                    .GroupBy(x => x.bill.Uid)
                    .Select(g => g.First())
                    .ToList();

                model.TotalBillsGenerated = periodBills.Count;

                static bool IsPaid(string? status)
                {
                    if (string.IsNullOrWhiteSpace(status)) return false;
                    var s = status.Trim().ToLowerInvariant();
                    return s == "paid"
                           || s == "paid with surcharge"
                           || s == "paidwithsurcharge";
                }

                static bool IsUnpaid(string? status)
                {
                    if (string.IsNullOrWhiteSpace(status)) return true;
                    var s = status.Trim().ToLowerInvariant();
                    return s == "unpaid"
                           || s == "partially paid"
                           || s == "paritally paid";
                }

                model.TotalBillsPaid = periodBills.Count(x => IsPaid(x.bill.PaymentStatus));
                model.UnpaidBillsCount = periodBills.Count(x => IsUnpaid(x.bill.PaymentStatus));

                var customerByProject = customersQuery
                    .AsEnumerable()
                    .GroupBy(c => string.IsNullOrWhiteSpace(c.Project) ? "Unknown" : c.Project.Trim())
                    .Select(g => new { Project = g.Key, Count = g.Count() })
                    .OrderBy(x => x.Project)
                    .ToList();

                var billsByProject = periodBills
                    .GroupBy(x => string.IsNullOrWhiteSpace(x.customer.Project) ? "Unknown" : x.customer.Project.Trim())
                    .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

                var projectLabels = customerByProject.Select(x => x.Project)
                    .Union(billsByProject.Keys, StringComparer.OrdinalIgnoreCase)
                    .OrderBy(p => p)
                    .ToList();

                model.ChartProjectLabels = projectLabels;
                model.ChartProjectCustomerCounts = projectLabels
                    .Select(p => customerByProject.FirstOrDefault(c =>
                        string.Equals(c.Project, p, StringComparison.OrdinalIgnoreCase))?.Count ?? 0)
                    .ToList();
                model.ChartProjectBillCounts = projectLabels
                    .Select(p => billsByProject.TryGetValue(p, out var count) ? count : 0)
                    .ToList();

                ViewBag.SelectedMonth = month;
                ViewBag.SelectedYear = year;
                ViewBag.SelectedProject = project;
                ViewBag.HasResults = true;
                ViewBag.BillingPeriod = string.IsNullOrWhiteSpace(project)
                    ? $"{year} - {month} (All Projects)"
                    : $"{year} - {month} | {project}";

                return View(model);
            }
            catch (Exception ex)
            {
                ModelState.AddModelError(string.Empty, $"An error occurred while loading the dashboard: {ex.Message}");
                ViewBag.SelectedMonth = month ?? currentMonth;
                ViewBag.SelectedYear = year ?? currentYear;
                ViewBag.SelectedProject = project;
                ViewBag.HasResults = false;
                return View(new DTO.DashboardViewModel());
            }
        }






        public IActionResult GenerateBillMain(string project, string sector, string block, int? page)
        {
            if (HttpContext.Session.GetString("UserName") == null)
            {
                return RedirectToAction("Index", "Login");
            }
            ViewBag.Username = HttpContext.Session.GetString("UserName");
            ViewBag.LoginTime = HttpContext.Session.GetString("LoginTime");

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
            int pageSize = 5000;

            return View(query.ToPagedList(pageNumber, pageSize));
        }











        public IActionResult CreateCustomer()
        {
            // Return an empty view (or you could pass an empty IPagedList<BillDTO> if needed)
            return View();
        }


       
        [HttpPost]
        public IActionResult CreateCustomer(CustomersDetail cust)
        {
            _dbContext.CustomersDetails.Add(cust);
            _dbContext.SaveChanges();
            return View();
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

            // Update customer properties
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
            var bills = _dbContext.ElectricityBills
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
                Bills = bills
            };

            return View(viewModel);
        }



       


        public IActionResult GenerateEBill(string project, string sector, string block, int? page)
        {
            if (HttpContext.Session.GetString("UserName") == null)
            {
                return RedirectToAction("Index", "Login");
            }
            ViewBag.Username = HttpContext.Session.GetString("UserName");
            ViewBag.LoginTime = HttpContext.Session.GetString("LoginTime");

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
            int pageSize = 5000;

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


        [HttpGet]
        public IActionResult EBill()
        {
            var projects = _dbContext.Configurations
                           .Where(c => c.ConfigKey == "Project")
                           .Select(c => c.ConfigValue)
                           .ToList();

            ViewBag.Projects = SplitCommaValues(projects);
            // Return an empty view (or you could pass an empty IPagedList<BillDTO> if needed)
            return View();
        }



        public IActionResult EBill(string? month, string? year, string Category, string Block)
        {

            if (string.IsNullOrEmpty(month) || string.IsNullOrEmpty(year) && string.IsNullOrEmpty(Category) && string.IsNullOrEmpty(Block))
            {
                ViewBag.ErrorMessage = "Both month and year must be selected.";
                return View("MaintenanceBills"); // Return the view with an error message
            }


            // Query electricity bills joining ElectricityBills and CustomersDetails
            var bills = (
                from bill in _dbContext.ElectricityBills
                join customer in _dbContext.CustomersDetails
                     on bill.Btno equals customer.Btno
                where bill.BillingMonth == month && bill.BillingYear == year
                select new BillDTO
                {
                    Uid = bill.Uid,
                    CustomerNo = customer.CustomerNo,
                    Btno = bill.Btno,
                    CustomerName = customer.CustomerName,
                    Cnicno = customer.Cnicno,
                    FatherName = customer.FatherName,
                    InstalledOn = customer.InstalledOn,
                    MobileNo = customer.MobileNo,
                    TelephoneNo = customer.TelephoneNo,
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

            return View("EBills", pagedBills); // Pass the view model to the view
        }










        [HttpGet]
        public IActionResult EBillAMI()
        {
            ViewBag.Projects = SplitCommaValues(
                _dbContext.Configurations
                    .Where(c => c.ConfigKey == "Project")
                    .Select(c => c.ConfigValue)
                    .ToList());

            var categories = SplitCommaValues(
                _dbContext.Configurations
                    .Where(c => c.ConfigKey == "Category" || c.ConfigKey == "Categories" || c.ConfigKey == "PlotType")
                    .Select(c => c.ConfigValue)
                    .ToList());
            ViewBag.Categories = categories.Count > 0
                ? categories
                : new List<string> { "Residential", "Commercial", "Bahria Self Consumption" };

            return View();
        }


        [HttpGet]
        public IActionResult EBillNetMeter()
        {
            ViewBag.Projects = SplitCommaValues(
                _dbContext.Configurations
                    .Where(c => c.ConfigKey == "Project")
                    .Select(c => c.ConfigValue)
                    .ToList());

            var categories = SplitCommaValues(
                _dbContext.Configurations
                    .Where(c => c.ConfigKey == "Category" || c.ConfigKey == "Categories" || c.ConfigKey == "PlotType")
                    .Select(c => c.ConfigValue)
                    .ToList());
            ViewBag.Categories = categories.Count > 0
                ? categories
                : new List<string> { "Residential", "Commercial", "Bahria Self Consumption" };

            return View();
        }



        public IActionResult EBillNetMeter(string? month, string? year, string Category, string Block)
        {

            if (string.IsNullOrEmpty(month) || string.IsNullOrEmpty(year) && string.IsNullOrEmpty(Category) && string.IsNullOrEmpty(Block))
            {
                ViewBag.ErrorMessage = "Both month and year must be selected.";
                return View("MaintenanceBills"); // Return the view with an error message
            }


            // Query electricity bills joining ElectricityBills and CustomersDetails
            var bills = (
                from bill in _dbContext.ElectricityBills
                join customer in _dbContext.CustomersDetails
                     on bill.Btno equals customer.Btno
                where bill.BillingMonth == month && bill.BillingYear == year
                select new BillDTO
                {
                    Uid = bill.Uid,
                    CustomerNo = customer.CustomerNo,
                    Btno = bill.Btno,
                    CustomerName = customer.CustomerName,
                    Cnicno = customer.Cnicno,
                    FatherName = customer.FatherName,
                    InstalledOn = customer.InstalledOn,
                    MobileNo = customer.MobileNo,
                    TelephoneNo = customer.TelephoneNo,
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

            return View("EBills", pagedBills); // Pass the view model to the view
        }













        [HttpGet]
        public IActionResult EBills()
        {
            // Return an empty view (or you could pass an empty IPagedList<BillDTO> if needed)
            return View();
        }
        public IActionResult EBillsPost(string? month, string? year)
        {

            if (string.IsNullOrEmpty(month) || string.IsNullOrEmpty(year))
            {
                ViewBag.ErrorMessage = "Both month and year must be selected.";
                return View("MaintenanceBills"); // Return the view with an error message
            }


            // Query electricity bills joining ElectricityBills and CustomersDetails
            var bills = (
                from bill in _dbContext.ElectricityBills
                join customer in _dbContext.CustomersDetails
                     on bill.Btno equals customer.Btno
                where bill.BillingMonth == month && bill.BillingYear == year && bill.Block.Contains("COM")
                select new BillDTO
                {
                    Uid = bill.Uid,
                    CustomerNo = customer.CustomerNo,
                    Btno = bill.Btno,
                    CustomerName = customer.CustomerName,
                    Cnicno = customer.Cnicno,
                    FatherName = customer.FatherName,
                    InstalledOn = customer.InstalledOn,
                    MobileNo = customer.MobileNo,
                    TelephoneNo = customer.TelephoneNo,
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
               

                    BillAmountInDueDate = bill.BillAmountInDueDate,
                    BillSurcharge = bill.BillSurcharge,
                    BillAmountAfterDueDate = bill.BillAmountAfterDueDate
                }
            ).ToList();
            bills = bills.OrderBy(x => NaturalSortKey(x.PloNo)).ToList();
            if (!bills.Any())
            {
                ViewBag.ErrorMessage = "No bills found for the selected month and year.";
            }

            // Optionally, convert to a paged list (adjust page number and page size as needed)
            var pagedBills = bills.ToPagedList(1, 5000);

            return View("EBills", pagedBills); // Pass the view model to the view
        }


       
        //[HttpGet]
        //[Route("PrintBills")]
        // GET: EBillU/PayBills
        public IActionResult PayBills(string? selectedMonth, string? selectedYear, string? selectedSector, string? btnoSearch, int? page, string? PaymentStatus)
        {
            // Default filters
            var currentMonth = DateTime.Now.ToString("MMMM");
            var currentYear = DateTime.Now.Year.ToString();
            selectedMonth = string.IsNullOrWhiteSpace(selectedMonth) ? currentMonth : selectedMonth.Trim();
            selectedYear = string.IsNullOrWhiteSpace(selectedYear) ? currentYear : selectedYear.Trim();

            var model = new BillSearchViewModel
            {
                Months = new List<string>
            {
                "January", "February", "March", "April", "May", "June",
                "July", "August", "September", "October", "November", "December"
            },
                Years = Enumerable.Range(DateTime.Now.Year - 5, 6).Select(y => y.ToString()).ToList(),
                Sectors = _dbContext.ElectricityBills
                    .Where(b => b.Block != null && b.Block.Trim() != "")
                    .Select(b => b.Block!)
                    .Distinct()
                    .OrderBy(s => s)
                    .ToList(),
                SelectedPaymentStatus = string.IsNullOrWhiteSpace(PaymentStatus) ? "" : PaymentStatus.Trim()
            };

            static bool IsUnpaid(string? status)
            {
                if (string.IsNullOrWhiteSpace(status)) return true;

                var s = status.Trim().ToLowerInvariant();
                return s == "unpaid";
            }

            var hasBtnoSearch = !string.IsNullOrWhiteSpace(btnoSearch);
            var hasBlockFilter = !string.IsNullOrWhiteSpace(selectedSector);

            if (!hasBtnoSearch && !hasBlockFilter)
            {
                model.SelectedMonth = selectedMonth;
                model.SelectedYear = selectedYear;
                model.SelectedSector = selectedSector;
                model.BtnoSearch = btnoSearch;
                ViewBag.PageNumber = 1;
                ViewBag.TotalPages = 0;
                ViewBag.TotalCount = 0;
                return View(model);
            }

            IQueryable<ElectricityBill> billsQuery = _dbContext.ElectricityBills.AsQueryable();

            // Always scope by month/year
            billsQuery = billsQuery.Where(b =>
                b.BillingMonth == selectedMonth &&
                b.BillingYear == selectedYear);

            if (hasBtnoSearch)
            {
                billsQuery = billsQuery.Where(b => b.Btno == btnoSearch);
            }

            if (hasBlockFilter)
            {
                billsQuery = billsQuery.Where(b => b.Block == selectedSector);
            }

            // Grid always shows unpaid bills only
            var unpaidBills = billsQuery
                .AsEnumerable()
                .Where(b => IsUnpaid(b.PaymentStatus))
                .ToList();

            var pageSize = 20;
            var pageNumber = page.GetValueOrDefault(1);
            if (pageNumber < 1) pageNumber = 1;

            var totalCount = unpaidBills.Count;
            var totalPages = (int)Math.Ceiling(totalCount / (double)pageSize);

            model.Results = unpaidBills
                .Skip((pageNumber - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            model.SelectedMonth = selectedMonth;
            model.SelectedYear = selectedYear;
            model.SelectedSector = selectedSector;
            model.BtnoSearch = btnoSearch;

            ViewBag.PageNumber = pageNumber;
            ViewBag.TotalPages = totalPages;
            ViewBag.TotalCount = totalCount;

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult UpdatePayStatus(int selectedBillUid, string? paymentStatus,
            string selectedMonth, string selectedYear, string? selectedSector, string? btnoSearch, int? page,
            DateOnly? paidOn, string? bankBranch)
        {
            if (HttpContext.Session.GetString("UserName") == null)
            {
                return RedirectToAction("Index", "Login");
            }

            if (selectedBillUid <= 0)
            {
                TempData["ErrorMessage"] = "Please select a bill record to update payment status.";
                return RedirectToAction("PayBills", new
                {
                    selectedMonth,
                    selectedYear,
                    selectedSector,
                    btnoSearch,
                    page,
                    PaymentStatus = paymentStatus ?? ""
                });
            }

            if (string.IsNullOrWhiteSpace(paymentStatus))
            {
                TempData["ErrorMessage"] = "Payment status should be selected.";
                return RedirectToAction("PayBills", new
                {
                    selectedMonth,
                    selectedYear,
                    selectedSector,
                    btnoSearch,
                    page,
                    PaymentStatus = ""
                });
            }

            var normalized = paymentStatus.Trim().ToLowerInvariant();
            var mappedStatus =
                normalized == "paid" ? "Paid" :
                (normalized == "paid with surcharge" || normalized == "paidwithsurcharge") ? "Paid with Surcharge" :
                (normalized == "partially paid" || normalized == "paritally paid") ? "Partially Paid" :
                paymentStatus.Trim();

            var bill = _dbContext.ElectricityBills.FirstOrDefault(b => b.Uid == selectedBillUid);
            if (bill == null)
            {
                TempData["ErrorMessage"] = "Selected bill not found.";
                return RedirectToAction("PayBills", new
                {
                    selectedMonth,
                    selectedYear,
                    selectedSector,
                    btnoSearch,
                    page,
                    PaymentStatus = paymentStatus
                });
            }

            var updatedBy = HttpContext.Session.GetString("UserName") ?? "Unknown Operator";
            var historyEntry = $"PaymentStatus Update by {updatedBy} on: {DateTime.Now:dd MMM, yyyy hh:mm:ss tt}";

            bill.PaymentStatus = mappedStatus;
            bill.PaymentDate = paidOn ?? DateOnly.FromDateTime(DateTime.Now);
            if (!string.IsNullOrWhiteSpace(bankBranch))
            {
                bill.BankDetail = bankBranch.Trim();
            }
            bill.History = string.IsNullOrWhiteSpace(bill.History)
                ? historyEntry
                : bill.History + Environment.NewLine + historyEntry;
            _dbContext.SaveChanges();

            TempData["SuccessMessage"] = "Payment status updated successfully.";
            return RedirectToAction("PayBills", new
            {
                selectedMonth,
                selectedYear,
                selectedSector,
                btnoSearch,
                page,
                PaymentStatus = paymentStatus
            });
        }


        // GET: EBillU/PrintView/5
        [HttpGet]
        public IActionResult PrintView(int id)
        {
            var bill = LoadBillForPrintView(id, "ElectricityBills");
            if (bill == null)
            {
                return NotFound();
            }

            ViewBag.BackListAction = "AllBills";
            ViewBag.BillSource = "ElectricityBills";
            ViewBag.CanCancelBill = CustomersMaintenanceController.IsCancellablePaymentStatus(bill.PaymentStatus);
            ViewBag.MDIReading = LoadMdiReadingForBill(bill);
            return View("PrintView", bill);
        }

        // GET: EBillU/PrintViewComparison/5 — EBill_Comparison rows, same layout as PrintView
        [HttpGet]
        public IActionResult PrintViewComparison(int id)
        {
            var bill = LoadBillForPrintView(id, "EBill_Comparison");
            if (bill == null)
            {
                return NotFound();
            }

            ViewBag.BackListAction = "AllBillsComparison";
            ViewBag.BillSource = "EBill_Comparison";
            ViewBag.CanCancelBill = CustomersMaintenanceController.IsCancellablePaymentStatus(bill.PaymentStatus);
            ViewBag.MDIReading = LoadMdiReadingForBill(bill);
            return View("PrintView", bill);
        }

        /// <summary>
        /// Print one electricity bill PDF via ElectricitySingleBill API (BTNo + Month + Year).
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> PrintBillPdf(int id, string? billSource = null)
        {
            try
            {
                var bill = ResolveElectricityBillForActions(id, billSource);
                if (bill == null)
                    return NotFound("Bill not found.");

                var btNo = (bill.Btno ?? string.Empty).Trim();
                var month = (bill.BillingMonth ?? string.Empty).Trim();
                var year = (bill.BillingYear ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(btNo) || string.IsNullOrWhiteSpace(month) || string.IsNullOrWhiteSpace(year))
                    return BadRequest("BTNo, BillingMonth and BillingYear are required to print.");

                return await FetchElectricitySingleBillPdfAsync(month, year, btNo);
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"Internal server error: {ex.Message}");
            }
        }

        /// <summary>
        /// RDLC single-bill PDF via ElectricityBill GetSingleEBill API.
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> PrintBillRdlc(int id, string? billSource = null)
        {
            try
            {
                var bill = ResolveElectricityBillForActions(id, billSource);
                if (bill == null)
                    return NotFound("Bill not found.");

                var btNo = (bill.Btno ?? string.Empty).Trim();
                var month = (bill.BillingMonth ?? string.Empty).Trim();
                var year = (bill.BillingYear ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(btNo) || string.IsNullOrWhiteSpace(month) || string.IsNullOrWhiteSpace(year))
                    return BadRequest("BTNo, BillingMonth and BillingYear are required to print RDLC.");

                return await FetchElectricitySingleBillRdlcPdfAsync(month, year, btNo);
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"Internal server error: {ex.Message}");
            }
        }

        /// <summary>
        /// Cancel unpaid electricity bill.
        /// EBill_Comparison (PrintViewComparison): archive to EBill_ComparisonArchived, remove from live comparison — do not touch ElectricityBills.
        /// ElectricityBills (PrintView): set PaymentStatus = Cancelled (and sync matching comparison if present).
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CancelBill(int id, string? reason, string? billSource = null)
        {
            var source = NormalizeElectricityBillSource(billSource);
            var redirectAction = source == "EBill_Comparison" ? nameof(PrintViewComparison) : nameof(PrintView);

            ElectricityBill? mapped = ResolveElectricityBillForActions(id, source);
            if (mapped == null)
                return NotFound();

            var cancelReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
            if (string.IsNullOrWhiteSpace(cancelReason))
            {
                TempData["ErrorMessage"] = "Please enter a reason before cancelling the bill.";
                return RedirectToAction(redirectAction, new { id });
            }

            if (cancelReason.Length > 500)
                cancelReason = cancelReason[..500];

            if (!CustomersMaintenanceController.IsCancellablePaymentStatus(mapped.PaymentStatus))
            {
                TempData["ErrorMessage"] =
                    $"Only unpaid bills can be cancelled. Current status: {mapped.PaymentStatus ?? "(empty)"}.";
                return RedirectToAction(redirectAction, new { id });
            }

            var user = HttpContext.Session.GetString("UserName")
                       ?? HttpContext.Session.GetString("Username")
                       ?? "System";
            var historyLine =
                $"[{DateTime.Now:dd-MMM-yyyy HH:mm}] Cancelled by {user} | Reason: {cancelReason}";

            var bt = (mapped.Btno ?? string.Empty).Trim();
            var month = (mapped.BillingMonth ?? string.Empty).Trim();
            var year = (mapped.BillingYear ?? string.Empty).Trim();

            // PrintViewComparison: archive then remove from EBill_Comparison — never touch ElectricityBills
            if (source == "EBill_Comparison")
            {
                var comparison = await _dbContext.EBillComparisons.AsNoTracking()
                    .FirstOrDefaultAsync(b => b.Uid == id);
                if (comparison == null)
                    return NotFound();

                var archived = await _comparisonArchiveService.ArchiveAndRemoveAsync(
                    comparison, user, cancelReason);

                // Allow Generate Bill to recreate this period
                var customer = await _dbContext.CustomersDetails
                    .FirstOrDefaultAsync(c => c.Btno != null && c.Btno.Trim() == bt);
                if (customer != null)
                {
                    var customerHistory =
                        $"[{DateTime.Now:dd-MMM-yyyy HH:mm}] Cancelled & archived (Comparison) by {user} | Reason: {cancelReason}";
                    customer.BillGenerationStatus = null;
                    customer.BillStatus =
                        $"Bill Cancelled (Comparison) for {month} {year} by {user}";
                    customer.History = string.IsNullOrWhiteSpace(customer.History)
                        ? customerHistory
                        : customer.History.TrimEnd() + Environment.NewLine + customerHistory;
                    await _dbContext.SaveChangesAsync();
                }

                TempData["SuccessMessage"] =
                    $"Bill {bt} ({month} {year}) cancelled and moved to Archived Bills.";
                return RedirectToAction(nameof(ArchivedBillDetails), new { id = archived.Uid });
            }

            // PrintView (ElectricityBills): mark Cancelled; sync matching comparison row if present
            var live = await _dbContext.ElectricityBills.FirstOrDefaultAsync(b => b.Uid == id);
            if (live != null)
            {
                live.PaymentStatus = "Cancelled";
                live.History = string.IsNullOrWhiteSpace(live.History)
                    ? historyLine
                    : live.History.TrimEnd() + Environment.NewLine + historyLine;
                live.LastUpdated = DateTime.Now.ToString("dd-MMM-yyyy HH:mm");
            }

            if (!string.IsNullOrWhiteSpace(bt) && !string.IsNullOrWhiteSpace(month) && !string.IsNullOrWhiteSpace(year))
            {
                var comparisonMatch = await _dbContext.EBillComparisons
                    .Where(b => b.Btno == bt && b.BillingMonth == month && b.BillingYear == year)
                    .OrderByDescending(b => b.Uid)
                    .FirstOrDefaultAsync();
                if (comparisonMatch != null
                    && CustomersMaintenanceController.IsCancellablePaymentStatus(comparisonMatch.PaymentStatus))
                {
                    comparisonMatch.PaymentStatus = "Cancelled";
                    comparisonMatch.History = string.IsNullOrWhiteSpace(comparisonMatch.History)
                        ? historyLine
                        : comparisonMatch.History.TrimEnd() + Environment.NewLine + historyLine;
                    comparisonMatch.LastUpdated = DateTime.Now.ToString("dd-MMM-yyyy HH:mm");
                }
            }

            await _dbContext.SaveChangesAsync();

            TempData["SuccessMessage"] =
                $"Bill {bt} ({month} {year}) cancelled successfully.";
            return RedirectToAction(redirectAction, new { id });
        }

        /// <summary>Cancelled / archived E-Bill Comparison bills (dbo.EBill_ComparisonArchived).</summary>
        [HttpGet]
        public async Task<IActionResult> ArchivedBills(
            string? selectedMonth,
            string? selectedYear,
            string? btNoSearch,
            int? page)
        {
            if (HttpContext.Session.GetString("UserName") == null)
                return RedirectToAction("Index", "Login");

            await _comparisonArchiveService.EnsureSchemaAsync();

            var query = _dbContext.EBillComparisonArchived.AsNoTracking().AsQueryable();

            if (!string.IsNullOrWhiteSpace(selectedMonth))
                query = query.Where(b => b.BillingMonth == selectedMonth);

            if (!string.IsNullOrWhiteSpace(selectedYear))
                query = query.Where(b => b.BillingYear == selectedYear);

            if (!string.IsNullOrWhiteSpace(btNoSearch))
            {
                var term = btNoSearch.Trim();
                query = query.Where(b => b.Btno != null && b.Btno.Contains(term));
            }

            var pageNumber = page ?? 1;
            const int pageSize = 50;
            var list = await query
                .OrderByDescending(b => b.CancelledAt)
                .ThenByDescending(b => b.Uid)
                .ToListAsync();
            var bills = list.ToPagedList(pageNumber, pageSize);

            ViewBag.SelectedMonth = selectedMonth;
            ViewBag.SelectedYear = selectedYear;
            ViewBag.BTNoSearch = btNoSearch;
            ViewBag.Months = new List<string>
            {
                "January","February","March","April","May","June",
                "July","August","September","October","November","December"
            };
            ViewBag.Years = Enumerable.Range(DateTime.Now.Year - 5, 8)
                .Select(y => y.ToString())
                .Reverse()
                .ToList();

            return View(bills);
        }

        [HttpGet]
        public async Task<IActionResult> ArchivedBillDetails(int id)
        {
            if (HttpContext.Session.GetString("UserName") == null)
                return RedirectToAction("Index", "Login");

            await _comparisonArchiveService.EnsureSchemaAsync();
            var bill = await _dbContext.EBillComparisonArchived.AsNoTracking()
                .FirstOrDefaultAsync(b => b.Uid == id);
            if (bill == null)
                return NotFound();

            return View(bill);
        }

        private ElectricityBill? ResolveElectricityBillForActions(int id, string? billSource)
        {
            var source = NormalizeElectricityBillSource(billSource);
            return LoadBillForPrintView(id, source);
        }

        private static string NormalizeElectricityBillSource(string? billSource)
        {
            if (string.Equals(billSource?.Trim(), "EBill_Comparison", StringComparison.OrdinalIgnoreCase)
                || string.Equals(billSource?.Trim(), "Comparison", StringComparison.OrdinalIgnoreCase))
            {
                return "EBill_Comparison";
            }

            return "ElectricityBills";
        }

        private async Task<IActionResult> FetchElectricitySingleBillPdfAsync(string month, string year, string btNo)
        {
            var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(120);
            client.DefaultRequestHeaders.Accept.Clear();
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/pdf"));

            var url =
                "http://172.20.228.2:81/api/ElectricitySingleBill/GetEBill" +
                $"?BillingMonths={Uri.EscapeDataString(month)}" +
                $"&BillingYears={Uri.EscapeDataString(year)}" +
                $"&BTNo={Uri.EscapeDataString(btNo)}";

            var response = await client.GetAsync(url);
            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync();
                return StatusCode((int)response.StatusCode, $"API Error: {errorContent}");
            }

            var pdfData = await response.Content.ReadAsByteArrayAsync();
            if (pdfData == null || pdfData.Length == 0)
                return BadRequest("Received empty PDF data.");

            Response.Headers["Content-Disposition"] =
                $"attachment; filename=ElectricityBill_{btNo}.pdf";
            return File(pdfData, "application/pdf");
        }

        private async Task<IActionResult> FetchElectricitySingleBillRdlcPdfAsync(string month, string year, string btNo)
        {
            var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(120);
            client.DefaultRequestHeaders.Accept.Clear();
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/pdf"));

            var url =
                "http://172.20.228.2:88/api/ElectricityBill/GetSingleEBill" +
                $"?BTNo={Uri.EscapeDataString(btNo)}" +
                $"&BillingMonth={Uri.EscapeDataString(month)}" +
                $"&BillingYear={Uri.EscapeDataString(year)}";

            var response = await client.GetAsync(url);
            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync();
                return StatusCode(
                    (int)response.StatusCode,
                    string.IsNullOrWhiteSpace(errorContent)
                        ? $"RDLC API error ({(int)response.StatusCode})."
                        : $"RDLC API error: {errorContent}");
            }

            var pdfData = await response.Content.ReadAsByteArrayAsync();
            if (pdfData == null || pdfData.Length == 0)
                return BadRequest("Received empty RDLC PDF data.");

            Response.Headers["Content-Disposition"] =
                $"attachment; filename=ElectricityBill_RDLC_{btNo}.pdf";
            return File(pdfData, "application/pdf");
        }

        private ElectricityBill? LoadBillForPrintView(int id, string tableName)
        {
            if (tableName != "ElectricityBills" && tableName != "EBill_Comparison")
            {
                throw new ArgumentException("Unsupported bill table.", nameof(tableName));
            }

            var sql = $@"
SELECT
    b.uid AS Uid,
    b.InvoiceNo,
    b.CustomerNo,
    b.CustomerName,
    b.BTNo AS Btno,
    b.BillingMonth,
    b.BillingYear,
    b.BillingDate,
    b.DueDate,
    b.ReadingDate,
    b.IssueDate,
    b.ValidDate,
    b.MeterType,
    b.MeterNo,
    b.PaymentStatus,
    CAST(b.AmountPaid AS decimal(18,2)) AS AmountPaid,
    b.AdvanceAmount,
    b.PaymentDate,
    b.PaymentMethod,
    b.BankDetail,
    CAST(b.EnergyCoast AS decimal(18,2)) AS EnergyCoast,
    b.LastUpdated,
    CAST(b.BillAmountInDueDate AS decimal(18,2)) AS BillAmountInDueDate,
    CAST(b.BillSurcharge AS decimal(18,2)) AS BillSurcharge,
    CAST(b.BillAmountAfterDueDate AS decimal(18,2)) AS BillAmountAfterDueDate,
    b.PreviousReading1,
    b.CurrentReading1,
    b.Difference1,
    b.PreviousReading2,
    b.CurrentReading2,
    b.Difference2,
    b.PreviousSolarReading,
    b.CurrentSolarReading,
    b.DifferenceSolar,
    CAST(b.TotalUnit AS decimal(18,2)) AS TotalUnit,
    CAST(b.UnitRate AS decimal(18,4)) AS UnitRate,
    CAST(b.OPC AS decimal(18,2)) AS Opc,
    CAST(b.GST AS decimal(18,2)) AS Gst,
    CAST(b.PTVFEE AS decimal(18,2)) AS Ptvfee,
    CAST(b.FURTHERTAX AS decimal(18,2)) AS Furthertax,
    CAST(b.Arrears AS decimal(18,2)) AS Arrears,
    b.History,
    b.CreatedBy,
    b.CreateOn,
    b.Block,
    b.Sector,
    CAST(b.FPACHARGES AS decimal(18,2)) AS FPACHARGES,
    CAST(b.CurrentBill AS decimal(18,2)) AS CurrentBill,
    CAST(b.BillAmount AS decimal(18,2)) AS BillAmount,
    CAST(b.MDIAmount AS decimal(18,2)) AS MDIAmount,
    CAST(b.SalesTax AS decimal(18,2)) AS SalesTax,
    CAST(b.ExtraTax AS decimal(18,2)) AS ExtraTax,
    CAST(b.IncomeTax AS decimal(18,2)) AS IncomeTax,
    b.[MF@] AS MfAt,
    b.DeferredAmount,
    b.Fine
FROM dbo.{tableName} b
WHERE b.uid = @id";

            ElectricityBill? bill = null;
            var connection = _dbContext.Database.GetDbConnection();
            var shouldClose = connection.State != System.Data.ConnectionState.Open;
            if (shouldClose)
            {
                connection.Open();
            }

            try
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandText = sql;
                var idParam = cmd.CreateParameter();
                idParam.ParameterName = "@id";
                idParam.Value = id;
                cmd.Parameters.Add(idParam);

                using var reader = cmd.ExecuteReader();
                if (reader.Read())
                {
                    static decimal? Dec(object v) => v == DBNull.Value ? null : Convert.ToDecimal(v);
                    static int? Int(object v) => v == DBNull.Value ? null : Convert.ToInt32(v);
                    static DateOnly? Date(object v) => v == DBNull.Value ? null : DateOnly.FromDateTime(Convert.ToDateTime(v));
                    static string? Str(object v) => v == DBNull.Value ? null : Convert.ToString(v);

                    bill = new ElectricityBill
                    {
                        Uid = Convert.ToInt32(reader["Uid"]),
                        InvoiceNo = Str(reader["InvoiceNo"]),
                        CustomerNo = Str(reader["CustomerNo"]),
                        CustomerName = Str(reader["CustomerName"]),
                        Btno = Str(reader["Btno"]),
                        BillingMonth = Str(reader["BillingMonth"]),
                        BillingYear = Str(reader["BillingYear"]),
                        BillingDate = Date(reader["BillingDate"]),
                        DueDate = Date(reader["DueDate"]),
                        ReadingDate = Date(reader["ReadingDate"]),
                        IssueDate = Date(reader["IssueDate"]),
                        ValidDate = Date(reader["ValidDate"]),
                        MeterType = Str(reader["MeterType"]),
                        MeterNo = Str(reader["MeterNo"]),
                        PaymentStatus = Str(reader["PaymentStatus"]),
                        AmountPaid = Dec(reader["AmountPaid"]),
                        AdvanceAmount = Int(reader["AdvanceAmount"]),
                        PaymentDate = Date(reader["PaymentDate"]),
                        PaymentMethod = Str(reader["PaymentMethod"]),
                        BankDetail = Str(reader["BankDetail"]),
                        EnergyCoast = Dec(reader["EnergyCoast"]),
                        LastUpdated = Str(reader["LastUpdated"]),
                        BillAmountInDueDate = Dec(reader["BillAmountInDueDate"]),
                        BillSurcharge = Dec(reader["BillSurcharge"]),
                        BillAmountAfterDueDate = Dec(reader["BillAmountAfterDueDate"]),
                        PreviousReading1 = Int(reader["PreviousReading1"]),
                        CurrentReading1 = Int(reader["CurrentReading1"]),
                        Difference1 = Int(reader["Difference1"]),
                        PreviousReading2 = Int(reader["PreviousReading2"]),
                        CurrentReading2 = Int(reader["CurrentReading2"]),
                        Difference2 = Int(reader["Difference2"]),
                        PreviousSolarReading = Int(reader["PreviousSolarReading"]),
                        CurrentSolarReading = Int(reader["CurrentSolarReading"]),
                        DifferenceSolar = Int(reader["DifferenceSolar"]),
                        TotalUnit = Dec(reader["TotalUnit"]),
                        UnitRate = Dec(reader["UnitRate"]),
                        Opc = Dec(reader["Opc"]),
                        Gst = Dec(reader["Gst"]),
                        Ptvfee = Dec(reader["Ptvfee"]),
                        Furthertax = Dec(reader["Furthertax"]),
                        Arrears = Dec(reader["Arrears"]),
                        History = Str(reader["History"]),
                        CreatedBy = Str(reader["CreatedBy"]),
                        CreateOn = Str(reader["CreateOn"]),
                        Block = Str(reader["Block"]),
                        Sector = Str(reader["Sector"]),
                        FPACHARGES = Dec(reader["FPACHARGES"]),
                        CurrentBill = Dec(reader["CurrentBill"]),
                        BillAmount = Dec(reader["BillAmount"]),
                        MDIAmount = Dec(reader["MDIAmount"]),
                        SalesTax = Dec(reader["SalesTax"]),
                        ExtraTax = Dec(reader["ExtraTax"]),
                        IncomeTax = Dec(reader["IncomeTax"]),
                        MfAt = Int(reader["MfAt"]),
                        DeferredAmount = Int(reader["DeferredAmount"]),
                        Fine = Int(reader["Fine"])
                    };
                }
            }
            finally
            {
                if (shouldClose)
                {
                    connection.Close();
                }
            }

            // Comparison rows may have blank UnitRate — use the live ElectricityBills rate
            // that was used when the bill was calculated (do not derive EnergyCoast / TotalUnit).
            if (bill != null
                && tableName == "EBill_Comparison"
                && !bill.UnitRate.HasValue
                && !string.IsNullOrWhiteSpace(bill.Btno)
                && !string.IsNullOrWhiteSpace(bill.BillingMonth)
                && !string.IsNullOrWhiteSpace(bill.BillingYear))
            {
                bill.UnitRate = _dbContext.ElectricityBills.AsNoTracking()
                    .Where(e =>
                        e.Btno == bill.Btno
                        && e.BillingMonth == bill.BillingMonth
                        && e.BillingYear == bill.BillingYear
                        && e.UnitRate != null)
                    .OrderByDescending(e => e.Uid)
                    .Select(e => e.UnitRate)
                    .FirstOrDefault();
            }

            // If bill.MF@ is empty, fall back to CustomersDetail.MF for display
            if (bill != null && !bill.MfAt.HasValue && !string.IsNullOrWhiteSpace(bill.Btno))
            {
                var bt = bill.Btno.Trim();
                bill.MfAt = _dbContext.CustomersDetails.AsNoTracking()
                    .Where(c => c.Btno != null && c.Btno.Trim() == bt)
                    .Select(c => c.MF)
                    .FirstOrDefault();
            }

            return bill;
        }

        /// <summary>
        /// MDI Reading for PrintView — ReadingSheet by BTNo + BillingMonth + BillingYear
        /// (CustomersDetail has no MDIReading column).
        /// </summary>
        private decimal? LoadMdiReadingForBill(ElectricityBill bill)
        {
            if (bill == null || string.IsNullOrWhiteSpace(bill.Btno)
                || string.IsNullOrWhiteSpace(bill.BillingMonth)
                || string.IsNullOrWhiteSpace(bill.BillingYear))
            {
                return null;
            }

            var bt = bill.Btno.Trim();
            var month = bill.BillingMonth.Trim();
            var year = bill.BillingYear.Trim();

            return _dbContext.ReadingSheets.AsNoTracking()
                .Where(r => r.Btno != null && r.Btno.Trim() == bt
                            && r.Month != null && r.Month.Trim() == month
                            && r.Year != null && r.Year.Trim() == year)
                .Select(r => r.MDIReading)
                .FirstOrDefault();
        }











        [HttpGet]
        [Route("GetSectorsAndBlocks")]
        public IActionResult GetSectorsAndBlocks(string project)
        {
            if (string.IsNullOrEmpty(project))
            {
                return BadRequest("Project is required.");
            }

            var sectors = _dbContext.Configurations
                              .Where(c => c.ConfigKey == project)
                              .Select(c => c.ConfigValue)
                              .ToList();

            var blocks = _dbContext.Configurations
                             .Where(c => c.ConfigKey == "Block" + project)
                             .Select(c => c.ConfigValue)
                             .ToList();

            return Json(new { sectors, blocks });
        }

        //public IActionResult EBillsPost(string? month, string? year,string Sector,string Block)
        //{

        //    if (string.IsNullOrEmpty(month) || string.IsNullOrEmpty(year) && string.IsNullOrEmpty(Sector) && string.IsNullOrEmpty(Block))
        //    {
        //        ViewBag.ErrorMessage = "Both month and year must be selected.";
        //        return View("MaintenanceBills"); // Return the view with an error message
        //    }


        //    // Query electricity bills joining ElectricityBills and CustomersDetails
        //    var bills = (
        //        from bill in _dbContext.ElectricityBills
        //        join customer in _dbContext.CustomersDetails
        //             on bill.Btno equals customer.Btno
        //        where bill.BillingMonth == month && bill.BillingYear == year
        //        select new BillDTO
        //        {
        //            Uid = bill.Uid,
        //            CustomerNo = customer.CustomerNo,
        //            Btno = bill.Btno,
        //            CustomerName = customer.CustomerName,
        //            Cnicno = customer.Cnicno,
        //            FatherName = customer.FatherName,
        //            InstalledOn = customer.InstalledOn,
        //            MobileNo = customer.MobileNo,
        //            TelephoneNo = customer.TelephoneNo,
        //            Ntnnumber = customer.Ntnnumber,
        //            City = customer.City,
        //            Project = customer.Project,
        //            SubProject = customer.SubProject,
        //            TariffName = customer.TariffName,
        //            BankNo = customer.BankNo,
        //            BtnoMaintenance = customer.BtnoMaintenance,
        //            Category = customer.Category,
        //            Block = customer.Block,
        //            PlotType = customer.PlotType,
        //            Size = customer.Size,
        //            Sector = customer.Sector,
        //            PloNo = customer.PloNo,
        //            BillStatusMaint = customer.BillStatusMaint,
        //            BillStatus = customer.BillStatus,
        //            InvoiceNo = bill.InvoiceNo,
        //            BillingMonth = bill.BillingMonth,
        //            BillingYear = bill.BillingYear,
        //            BillingDate = bill.BillingDate,
        //            DueDate = bill.DueDate,
        //            IssueDate = bill.IssueDate,
        //            ValidDate = bill.ValidDate,
        //            PaymentStatus = bill.PaymentStatus,
        //            PaymentDate = bill.PaymentDate,
        //            PaymentMethod = bill.PaymentMethod,
        //            BankDetail = bill.BankDetail,
        //            LastUpdated = bill.LastUpdated,

        //            BillAmountInDueDate = bill.BillAmountInDueDate,
        //            BillSurcharge = bill.BillSurcharge,
        //            BillAmountAfterDueDate = bill.BillAmountAfterDueDate
        //        }
        //    ).ToList();

        //    if (!bills.Any())
        //    {
        //        ViewBag.ErrorMessage = "No bills found for the selected month and year.";
        //    }

        //    // Optionally, convert to a paged list (adjust page number and page size as needed)
        //    var pagedBills = bills.ToPagedList(1, 5000);

        //    return View("EBills", pagedBills); // Pass the view model to the view
        //}




        [HttpPost]
        [Route("GenerateElectricityBills")]
        public async Task<IActionResult> GenerateElectricityBills([FromBody] ElectricityBillRequest request)
        {
            string operatorId = HttpContext.Session.GetString("OperatorId");
            string userName = HttpContext.Session.GetString("UserName");
            ViewBag.Username = userName;

            // Align with Operator Setup for this login (OperatorName), not stale EmployeeId mapping
            var resolvedSetup = OperatorSetupResolver.Resolve(_dbContext, userName, operatorId);
            if (resolvedSetup != null && !string.IsNullOrWhiteSpace(resolvedSetup.OperatorID))
            {
                operatorId = resolvedSetup.OperatorID;
                HttpContext.Session.SetString("OperatorId", operatorId);
            }

            if (string.IsNullOrEmpty(operatorId))
            {
                return new JsonResult(new { success = false, message = "Operator ID not found in session" });
            }

            await _operatorService.InitializeAsync(operatorId);
            var currentOperator = _operatorService.GetCurrentOperator();

            if (currentOperator == null)
            {
                return new JsonResult(new { success = false, message = "Operator details not found" });
            }

            if (string.IsNullOrEmpty(currentOperator.BillingMonth) || string.IsNullOrEmpty(currentOperator.BillingYear))
            {
                return new JsonResult(new { success = false, message = "Please Update Operator Setup" });
            }

            string billingMonth = currentOperator.BillingMonth;
            string billingYear = currentOperator.BillingYear.ToString();

            if (string.IsNullOrEmpty(billingMonth) || string.IsNullOrEmpty(billingYear))
            {
                return new JsonResult(new { success = false, message = "Month and Year must be provided." });
            }

            if (request?.SelectedIds == null || request.SelectedIds.Count == 0)
            {
                return new JsonResult(new { success = false, message = "No customers selected." });
            }

            ElectrcityFunctions.GetPreviousBillingPeriod(billingMonth, billingYear);
            string previousMonth = BillCreationState.PreviousMonth;
            string previousYear = BillCreationState.PreviousYear;

            DateOnly? IssueDate = currentOperator.IssueDate.HasValue
                ? DateOnly.FromDateTime(currentOperator.IssueDate.Value)
                : (DateOnly?)null;

            DateOnly? DueDate = currentOperator.DueDate.HasValue
                ? DateOnly.FromDateTime(currentOperator.DueDate.Value)
                : (DateOnly?)null;

            DateOnly? ValidDate = currentOperator.ValidDate;

            var successResults = new List<string>();
            var failureResults = new List<string>();

            foreach (var customerId in request.SelectedIds)
            {
                try
                {
                    var result = ElectrcityFunctions.GenerateEBillForCustomer(
                        customerId, billingMonth, billingYear, previousMonth, previousYear,
                        IssueDate, DueDate, ValidDate, ViewBag.UserName);

                    if (!string.IsNullOrWhiteSpace(result) &&
                        result.StartsWith("Bill created successfully", StringComparison.OrdinalIgnoreCase))
                    {
                        successResults.Add(result);
                    }
                    else
                    {
                        failureResults.Add(string.IsNullOrWhiteSpace(result) ? $"Customer ID {customerId}: Unknown error." : result);
                    }
                }
                catch (Exception ex)
                {
                    var detail = ex.Message;
                    var inner = ex.InnerException;
                    while (inner != null)
                    {
                        detail += " | " + inner.Message;
                        inner = inner.InnerException;
                    }
                    failureResults.Add($"Customer ID {customerId}: {detail}");
                }
            }

            if (successResults.Count > 0)
            {
                var message = successResults.Count == 1
                    ? "Bills Generated"
                    : $"Bills Generated ({successResults.Count})";

                if (failureResults.Count > 0)
                {
                    message += "\n\nSome bills were not generated:\n" + string.Join("\n", failureResults);
                }

                return new JsonResult(new
                {
                    success = true,
                    generatedCount = successResults.Count,
                    failedCount = failureResults.Count,
                    message,
                    results = successResults,
                    failures = failureResults
                });
            }

            return new JsonResult(new
            {
                success = false,
                generatedCount = 0,
                failedCount = failureResults.Count,
                message = "No bills were generated.\n\n" + string.Join("\n", failureResults),
                results = successResults,
                failures = failureResults
            });
        }











        [Route("PrintEMultiBill")]
        [HttpPost]
        public async Task<IActionResult> PrintEMultiBill([FromBody] PrintBillRequest request)
        {
            try
            {
                if (request == null || string.IsNullOrWhiteSpace(request.uids))
                {
                    return BadRequest("Please select at least one bill to print.");
                }

                var uidList = request.uids
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(x => int.TryParse(x, out _))
                    .Select(int.Parse)
                    .Distinct()
                    .ToList();

                if (uidList.Count == 0)
                {
                    return BadRequest("Please select at least one bill to print.");
                }

                var selectedSet = uidList.ToHashSet();

                // Load selected bills with customer filters
                var selectedBills = (
                    from bill in _dbContext.ElectricityBills
                    join customer in _dbContext.CustomersDetails on bill.Btno equals customer.Btno
                    where selectedSet.Contains(bill.Uid)
                    select new
                    {
                        bill.Uid,
                        bill.Btno,
                        bill.BillingMonth,
                        bill.BillingYear,
                        Category = customer.Category,
                        Block = customer.Block,
                        Project = customer.Project
                    }
                ).ToList();

                if (selectedBills.Count == 0)
                {
                    return BadRequest("Selected bill records were not found.");
                }

                var client = _httpClientFactory.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(90);
                client.DefaultRequestHeaders.Accept.Clear();
                client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/pdf"));

                // Try UID API first (exact selection) — may be unavailable
                var uidsParam = string.Join(",", uidList);
                foreach (var uidUrl in new[]
                {
                    $"http://172.20.229.3:84/api/ElectricityBill/GetEBillByUid?uids={uidsParam}",
                    $"http://172.20.228.2:81/api/ElectricityBill/GetEBillByUid?uids={uidsParam}"
                })
                {
                    try
                    {
                        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                        var uidResponse = await client.GetAsync(uidUrl, cts.Token);
                        if (uidResponse.IsSuccessStatusCode)
                        {
                            var pdf = await uidResponse.Content.ReadAsByteArrayAsync(cts.Token);
                            if (pdf is { Length: > 0 })
                            {
                                Response.Headers["Content-Disposition"] = "attachment; filename=ElectricityBills.pdf";
                                return File(pdf, "application/pdf");
                            }
                        }
                    }
                    catch
                    {
                        // fall through to page-filter approach
                    }
                }

                // Working API returns 1 PDF page per bill for a Category/Block/Month/Year/Project set.
                // Download each set PDF and keep only pages that map to the checked UIDs.
                using var outputDoc = new PdfSharpCore.Pdf.PdfDocument();
                var billGroups = selectedBills
                    .GroupBy(b => new
                    {
                        Category = (b.Category ?? "").Trim(),
                        Block = (b.Block ?? "").Trim(),
                        Month = (b.BillingMonth ?? "").Trim(),
                        Year = (b.BillingYear ?? "").Trim(),
                        Project = (b.Project ?? "").Trim()
                    })
                    .ToList();

                foreach (var billGroup in billGroups)
                {
                    var category = billGroup.Key.Category;
                    var block = billGroup.Key.Block;
                    var month = billGroup.Key.Month;
                    var year = billGroup.Key.Year;
                    var project = billGroup.Key.Project;

                    if (string.IsNullOrWhiteSpace(category)
                        || string.IsNullOrWhiteSpace(block)
                        || string.IsNullOrWhiteSpace(month)
                        || string.IsNullOrWhiteSpace(year))
                    {
                        return BadRequest("Selected bills are missing Category/Block/Month/Year required for printing.");
                    }

                    var groupBills = _dbContext.ElectricityBills
                        .Join(
                            _dbContext.CustomersDetails,
                            bill => bill.Btno,
                            customer => customer.Btno,
                            (bill, customer) => new { bill, customer })
                        .Where(x =>
                            x.bill.BillingMonth == month
                            && x.bill.BillingYear == year
                            && x.customer.Category != null
                            && x.customer.Category.Trim() == category
                            && x.customer.Block != null
                            && x.customer.Block.Trim() == block
                            && (project == ""
                                || (x.customer.Project != null && x.customer.Project.Trim() == project)))
                        .OrderBy(x => x.bill.Btno)
                        .Select(x => x.bill.Uid)
                        .ToList();

                    var url =
                        "http://172.20.228.2:81/api/ElectricityBill/GetEBill" +
                        $"?category={Uri.EscapeDataString(category)}" +
                        $"&block={Uri.EscapeDataString(block)}" +
                        $"&month={Uri.EscapeDataString(month)}" +
                        $"&year={Uri.EscapeDataString(year)}" +
                        $"&project={Uri.EscapeDataString(project)}";

                    var response = await client.GetAsync(url);
                    if (!response.IsSuccessStatusCode)
                    {
                        var errorContent = await response.Content.ReadAsStringAsync();
                        return StatusCode((int)response.StatusCode, $"API Error: {errorContent}");
                    }

                    var groupPdf = await response.Content.ReadAsByteArrayAsync();
                    if (groupPdf == null || groupPdf.Length == 0)
                    {
                        return BadRequest("Received empty PDF data from print service.");
                    }

                    using var inputStream = new MemoryStream(groupPdf);
                    using var inputDoc = PdfSharpCore.Pdf.IO.PdfReader.Open(
                        inputStream,
                        PdfSharpCore.Pdf.IO.PdfDocumentOpenMode.Import);

                    // Expect 1 page per bill in BTNo order
                    if (inputDoc.PageCount != groupBills.Count)
                    {
                        // Retry with Uid order mapping if counts still match
                        groupBills = _dbContext.ElectricityBills
                            .Join(
                                _dbContext.CustomersDetails,
                                bill => bill.Btno,
                                customer => customer.Btno,
                                (bill, customer) => new { bill, customer })
                            .Where(x =>
                                x.bill.BillingMonth == month
                                && x.bill.BillingYear == year
                                && x.customer.Category != null
                                && x.customer.Category.Trim() == category
                                && x.customer.Block != null
                                && x.customer.Block.Trim() == block
                                && (project == ""
                                    || (x.customer.Project != null && x.customer.Project.Trim() == project)))
                            .OrderBy(x => x.bill.Uid)
                            .Select(x => x.bill.Uid)
                            .ToList();

                        if (inputDoc.PageCount != groupBills.Count)
                        {
                            return BadRequest(
                                $"Cannot map selected bills to PDF pages (pages={inputDoc.PageCount}, bills={groupBills.Count}). " +
                                "UID print service is unavailable.");
                        }
                    }

                    for (int i = 0; i < inputDoc.PageCount; i++)
                    {
                        if (selectedSet.Contains(groupBills[i]))
                        {
                            outputDoc.AddPage(inputDoc.Pages[i]);
                        }
                    }
                }

                if (outputDoc.PageCount == 0)
                {
                    return BadRequest("No PDF pages matched the selected bills.");
                }

                using var outStream = new MemoryStream();
                outputDoc.Save(outStream, false);
                Response.Headers["Content-Disposition"] = "attachment; filename=ElectricityBills.pdf";
                return File(outStream.ToArray(), "application/pdf");
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"Internal server error: {ex.Message}");
            }
        }




        [Route("PrintEMultiBills")]
        [HttpPost]
        public async Task<IActionResult> PrintEMultiBills([FromBody] PrintBillRequest request)
        {
            try
            {

                // Optional: Validate other fields
                if (
                    string.IsNullOrEmpty(request.category) ||
                    string.IsNullOrEmpty(request.block) ||
                    string.IsNullOrEmpty(request.month) ||
                    string.IsNullOrEmpty(request.year) ||
                    string.IsNullOrEmpty(request.project))
                {
                    return BadRequest("All fields must be provided.");
                }

                // Optional: Log or process request info
                Console.WriteLine($"Generating bills for Project: {request.project}, Sector: {request.sector}, Block: {request.block}, Month: {request.month}, Year: {request.year}");

                var client = _httpClientFactory.CreateClient();
                client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/pdf"));

                // Project, block, and category accept several values separated by commas.
                var url = $"http://172.20.228.2:81/api/ElectricityBill/GetEBill?category={JoinCommaQuery(request.category)}&block={JoinCommaQuery(request.block)}&month={Uri.EscapeDataString(request.month)}&year={Uri.EscapeDataString(request.year)}&project={JoinCommaQuery(request.project)}";


                // RDLC URLs
                //var url = $"http://172.20.228.2:88/api/ElectricityBill/GetEBill?category={request.category}&block={request.block}&month={request.month}&year={request.year}&project={request.project}";


                // If needed, you can append filters to the URL or send them in headers/body to the API.
                // For now, we just log them.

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












        private static List<string> SplitCommaValues(IEnumerable<string?> values)
        {
            return values
                .SelectMany(value => (value ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Where(value => value.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static string JoinCommaQuery(string? value)
        {
            return string.Join(",",
                (value ?? string.Empty)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(Uri.EscapeDataString));
        }

        [Route("PrintEMultiBillsAMI")]
        [HttpPost]
        public async Task<IActionResult> PrintEMultiBillsAMI([FromBody] PrintBillRequest request)
        {
            try
            {
                if (
                    string.IsNullOrEmpty(request.category) ||
                    string.IsNullOrEmpty(request.block) ||
                    string.IsNullOrEmpty(request.month) ||
                    string.IsNullOrEmpty(request.year) ||
                    string.IsNullOrEmpty(request.project) ||
                    string.IsNullOrEmpty(request.tariffType))
                {
                    return BadRequest("All fields must be provided.");
                }

                Console.WriteLine($"Generating AMI bills for Project: {request.project}, Block: {request.block}, Category: {request.category}, Month: {request.month}, Year: {request.year}, TariffType: {request.tariffType}");

                var client = _httpClientFactory.CreateClient();
                client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/pdf"));

                // AMI bill API — parameters dynamically built from dropdown selections
                var url = $"http://172.20.228.2:81/api/ElectricityBillsAMI/GetAMIBill" +
                          $"?block={JoinCommaQuery(request.block)}" +
                          $"&Category={JoinCommaQuery(request.category)}" +
                          $"&month={Uri.EscapeDataString(request.month)}" +
                          $"&year={Uri.EscapeDataString(request.year)}" +
                          $"&Project={JoinCommaQuery(request.project)}" +
                          $"&TariffType={Uri.EscapeDataString(request.tariffType)}";

                var response = await client.GetAsync(url);

                if (response.IsSuccessStatusCode)
                {
                    var pdfData = await response.Content.ReadAsByteArrayAsync();

                    if (pdfData == null || pdfData.Length == 0)
                    {
                        return BadRequest("Received empty PDF data");
                    }

                    Response.Headers.Add("Content-Disposition", "attachment; filename=ElectricityBillAMI.pdf");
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




        [Route("PrintEMultiBillsNM")]
        [HttpPost]
        public async Task<IActionResult> PrintEMultiBillsNM([FromBody] PrintBillRequest request)
        {
            try
            {

                // Optional: Validate other fields
                if (
                    string.IsNullOrEmpty(request.category) ||
                    string.IsNullOrEmpty(request.block) ||
                    string.IsNullOrEmpty(request.month) ||
                    string.IsNullOrEmpty(request.year) ||
                    string.IsNullOrEmpty(request.project))
                {
                    return BadRequest("All fields must be provided.");
                }

                // Optional: Log or process request info
                Console.WriteLine($"Generating bills for Project: {request.project}, Sector: {request.sector}, Block: {request.block}, Month: {request.month}, Year: {request.year}");

                var client = _httpClientFactory.CreateClient();
                client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/pdf"));

                // Project, block, and category accept several values separated by commas.
                var url = $"http://172.20.228.2:81/api/ElectricityBillsNetMeter/GetNetMeterBill?category={JoinCommaQuery(request.category)}&block={JoinCommaQuery(request.block)}&month={Uri.EscapeDataString(request.month)}&year={Uri.EscapeDataString(request.year)}&project={JoinCommaQuery(request.project)}";

                // RDLC URLs
                //var url = $"http://172.20.228.2:88/api/NetMeterBill/GetNMBill?category={request.category}&block={request.block}&month={request.month}&year={request.year}&project={request.project}";



                // If needed, you can append filters to the URL or send them in headers/body to the API.
                // For now, we just log them.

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













        [HttpPost]
        public IActionResult PayEMultiBill([FromBody] List<string> uids)
        {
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
                    var bill = _dbContext.ElectricityBills.FirstOrDefault(b => b.Uid.ToString() == uid);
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






        public IActionResult SearchBills(string search)
        {
            // If search is empty, return an empty list
            if (string.IsNullOrEmpty(search))
            {
                return View(new List<ElectricityBill>());
            }

            //var bills = _dbContext.ElectricityBills
            //.Select(b => new ElectricityBill
            //{
            //    Uid = b.Uid,
            //    InvoiceNo = b.InvoiceNo,
            //    CustomerNo = b.CustomerNo,
            //    CustomerName = b.CustomerName,
            //    Btno = b.Btno,
            //    BillingMonth = b.BillingMonth,
            //    BillingYear = b.BillingYear,
            //    Opc = b.Opc ?? 0m // Ensure Opc is decimal
            //})
            //.Where(b => (b.Btno != null && b.Btno.Contains(search)) ||
            //            (b.CustomerName != null && b.CustomerName.Contains(search)))
            //.ToList();

            var query = _dbContext.ElectricityBills
                .Where(b => (b.Btno != null && b.Btno.Contains(search)) ||
                            (b.CustomerName != null && b.CustomerName.Contains(search)))
                .ToList();


            return View(query);
        }











        private const int AllBillsPageSize = 50;

        /// <summary>
        /// Distinct years without SQL TRIM (TRIM on ~870k ElectricityBills rows caused AllBills timeouts).
        /// </summary>
        private static List<string> NormalizeYearList(IEnumerable<string?> rawYears)
        {
            var years = rawYears
                .Where(y => !string.IsNullOrWhiteSpace(y))
                .Select(y => y!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(y => y)
                .ToList();

            if (years.Count == 0)
            {
                years = Enumerable.Range(DateTime.Now.Year - 5, 8)
                    .Select(y => y.ToString())
                    .Reverse()
                    .ToList();
            }

            return years;
        }

        private List<string> LoadCustomerProjectOptions()
        {
            return _dbContext.CustomersDetails
                .AsNoTracking()
                .Where(c => c.Project != null && c.Project != "")
                .Select(c => c.Project!)
                .Distinct()
                .AsEnumerable()
                .Select(p => p.Trim())
                .Where(p => p.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => p)
                .ToList();
        }

        private List<string> LoadCustomerBlocksForProject(string project)
        {
            return _dbContext.CustomersDetails
                .AsNoTracking()
                .Where(c => c.Project != null
                            && c.Project == project
                            && c.Block != null
                            && c.Block != "")
                .Select(c => c.Block!)
                .Distinct()
                .AsEnumerable()
                .Select(b => b.Trim())
                .Where(b => b.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(b => b)
                .ToList();
        }

        [HttpGet]
        public IActionResult AllBills(
            string? selectedProject,
            string? selectedBlock,
            string? selectedMonth,
            string? selectedYear,
            string? btNoSearch,
            int? page)
        {
            if (HttpContext.Session.GetString("UserName") == null)
            {
                return RedirectToAction("Index", "Login");
            }

            selectedProject = string.IsNullOrWhiteSpace(selectedProject) ? null : selectedProject.Trim();
            selectedBlock = string.IsNullOrWhiteSpace(selectedBlock) ? null : selectedBlock.Trim();
            selectedMonth = string.IsNullOrWhiteSpace(selectedMonth) ? null : selectedMonth.Trim();
            selectedYear = string.IsNullOrWhiteSpace(selectedYear) ? null : selectedYear.Trim();
            btNoSearch = string.IsNullOrWhiteSpace(btNoSearch) ? null : btNoSearch.Trim();

            var projects = LoadCustomerProjectOptions();

            var months = new List<string>
            {
                "January", "February", "March", "April", "May", "June",
                "July", "August", "September", "October", "November", "December"
            };

            // Avoid BillingYear.Trim() in SQL — full scan + TRIM on 870k+ rows times out the page
            var years = NormalizeYearList(
                _dbContext.ElectricityBills
                    .AsNoTracking()
                    .Where(b => b.BillingYear != null && b.BillingYear != "")
                    .Select(b => b.BillingYear!)
                    .Distinct()
                    .ToList());

            List<string> blocks = new();
            if (!string.IsNullOrEmpty(selectedProject))
            {
                blocks = LoadCustomerBlocksForProject(selectedProject);
            }

            ViewBag.Projects = projects;
            ViewBag.Blocks = blocks;
            ViewBag.Months = months;
            ViewBag.Years = years;
            ViewBag.SelectedProject = selectedProject;
            ViewBag.SelectedBlock = selectedBlock;
            ViewBag.SelectedMonth = selectedMonth;
            ViewBag.SelectedYear = selectedYear;
            ViewBag.BTNoSearch = btNoSearch;

            var hasBtNo = !string.IsNullOrEmpty(btNoSearch);
            var hasProject = !string.IsNullOrEmpty(selectedProject);
            var hasMonth = !string.IsNullOrEmpty(selectedMonth);
            var hasYear = !string.IsNullOrEmpty(selectedYear);
            var hasBlock = !string.IsNullOrEmpty(selectedBlock);

            if (!hasBtNo && !hasProject && !hasMonth && !hasYear && !hasBlock)
            {
                return View(new StaticPagedList<BillDTO>(Array.Empty<BillDTO>(), 1, AllBillsPageSize, 0));
            }

            if (!hasBtNo)
            {
                if (!hasProject || !hasMonth || !hasYear)
                {
                    ViewBag.ErrorMessage = "Select Project, Month and Year to search, or enter BT No only.";
                    return View(new StaticPagedList<BillDTO>(Array.Empty<BillDTO>(), 1, AllBillsPageSize, 0));
                }
            }

            var whereSql = new System.Text.StringBuilder(" WHERE 1=1 ");
            var parameters = new List<Microsoft.Data.SqlClient.SqlParameter>();

            // BT No search overrides Project / Block / Month / Year
            // Do not wrap BTNo/Project/Block in LTRIM(RTRIM(...)) — that prevents index use and times out on ~870k bills
            if (hasBtNo)
            {
                whereSql.Append(" AND b.BTNo LIKE @btNo ");
                parameters.Add(new Microsoft.Data.SqlClient.SqlParameter("@btNo", "%" + btNoSearch + "%"));
            }
            else
            {
                whereSql.Append(" AND c.Project = @project ");
                whereSql.Append(" AND b.BillingMonth = @month ");
                whereSql.Append(" AND b.BillingYear = @year ");
                parameters.Add(new Microsoft.Data.SqlClient.SqlParameter("@project", selectedProject));
                parameters.Add(new Microsoft.Data.SqlClient.SqlParameter("@month", selectedMonth));
                parameters.Add(new Microsoft.Data.SqlClient.SqlParameter("@year", selectedYear));

                if (hasBlock)
                {
                    whereSql.Append(" AND c.Block = @block ");
                    parameters.Add(new Microsoft.Data.SqlClient.SqlParameter("@block", selectedBlock));
                }
            }

            var fromSql = @"
FROM dbo.ElectricityBills b
INNER JOIN dbo.CustomersDetail c ON b.BTNo = c.BTNo ";

            int pageNumber = page ?? 1;
            if (pageNumber < 1) pageNumber = 1;
            int skip = (pageNumber - 1) * AllBillsPageSize;

            var countSql = "SELECT COUNT(1) " + fromSql + whereSql;
            var dataSql = @"
SELECT
    b.uid AS Uid,
    c.CustomerNo,
    b.BTNo AS Btno,
    c.CustomerName,
    b.BillingMonth,
    b.BillingYear,
    b.DueDate,
    b.PaymentStatus,
    CAST(b.BillAmountAfterDueDate AS decimal(18,2)) AS BillAmountAfterDueDate,
    CAST(b.Arrears AS decimal(18,2)) AS Arrears,
    CAST(b.AmountPaid AS decimal(18,2)) AS AmountPaid,
    CAST(b.TotalUnit AS decimal(18,2)) AS TotalUnit,
    CAST(b.BillAmount AS decimal(18,2)) AS BillAmount,
    CASE
        WHEN b.TotalUnit IS NULL OR CAST(b.TotalUnit AS decimal(18,4)) = 0 THEN NULL
        ELSE CAST(b.EnergyCoast AS decimal(18,4)) / CAST(b.TotalUnit AS decimal(18,4))
    END AS UnitRate
" + fromSql + whereSql + @"
ORDER BY
    TRY_CAST(b.BillingYear AS int) DESC,
    CASE b.BillingMonth
        WHEN 'January' THEN 1 WHEN 'February' THEN 2 WHEN 'March' THEN 3
        WHEN 'April' THEN 4 WHEN 'May' THEN 5 WHEN 'June' THEN 6
        WHEN 'July' THEN 7 WHEN 'August' THEN 8 WHEN 'September' THEN 9
        WHEN 'October' THEN 10 WHEN 'November' THEN 11 WHEN 'December' THEN 12
        ELSE 0
    END DESC,
    b.uid DESC
OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY";

            var pageParams = parameters
                .Select(p => new Microsoft.Data.SqlClient.SqlParameter(p.ParameterName, p.Value ?? DBNull.Value))
                .ToList();
            pageParams.Add(new Microsoft.Data.SqlClient.SqlParameter("@skip", skip));
            pageParams.Add(new Microsoft.Data.SqlClient.SqlParameter("@take", AllBillsPageSize));

            var countParams = parameters
                .Select(p => new Microsoft.Data.SqlClient.SqlParameter(p.ParameterName, p.Value ?? DBNull.Value))
                .ToList();

            var rows = new List<BillDTO>();
            int totalCount = 0;

            var connection = _dbContext.Database.GetDbConnection();
            var shouldClose = connection.State != System.Data.ConnectionState.Open;
            if (shouldClose)
            {
                connection.Open();
            }

            try
            {
                using (var countCmd = connection.CreateCommand())
                {
                    countCmd.CommandText = countSql;
                    foreach (var p in countParams)
                    {
                        countCmd.Parameters.Add(p);
                    }
                    totalCount = Convert.ToInt32(countCmd.ExecuteScalar());
                }

                using (var dataCmd = connection.CreateCommand())
                {
                    dataCmd.CommandText = dataSql;
                    foreach (var p in pageParams)
                    {
                        dataCmd.Parameters.Add(p);
                    }

                    using var reader = dataCmd.ExecuteReader();
                    while (reader.Read())
                    {
                        rows.Add(new BillDTO
                        {
                            Uid = reader.GetInt32(reader.GetOrdinal("Uid")),
                            CustomerNo = reader["CustomerNo"] as string ?? string.Empty,
                            Btno = reader["Btno"] as string,
                            CustomerName = reader["CustomerName"] as string,
                            BillingMonth = reader["BillingMonth"] as string,
                            BillingYear = reader["BillingYear"] as string,
                            DueDate = reader["DueDate"] == DBNull.Value ? null : DateOnly.FromDateTime(Convert.ToDateTime(reader["DueDate"])),
                            PaymentStatus = reader["PaymentStatus"] as string,
                            BillAmountAfterDueDate = reader["BillAmountAfterDueDate"] == DBNull.Value ? null : Convert.ToDecimal(reader["BillAmountAfterDueDate"]),
                            Arrears = reader["Arrears"] == DBNull.Value ? null : Convert.ToDecimal(reader["Arrears"]),
                            AmountPaid = reader["AmountPaid"] == DBNull.Value ? null : Convert.ToDecimal(reader["AmountPaid"]),
                            TotalUnit = reader["TotalUnit"] == DBNull.Value ? null : Convert.ToDecimal(reader["TotalUnit"]),
                            BillAmount = reader["BillAmount"] == DBNull.Value ? null : Convert.ToDecimal(reader["BillAmount"]),
                            UnitRate = reader["UnitRate"] == DBNull.Value ? null : Convert.ToDecimal(reader["UnitRate"])
                        });
                    }
                }
            }
            finally
            {
                if (shouldClose)
                {
                    connection.Close();
                }
            }

            var pagedBills = new StaticPagedList<BillDTO>(rows, pageNumber, AllBillsPageSize, totalCount);

            if (pagedBills.TotalItemCount == 0)
            {
                ViewBag.ErrorMessage = "No electricity bills found for the selected filters.";
            }

            return View(pagedBills);
        }

        [HttpGet]
        public IActionResult AllBillsComparison(
            string? selectedProject,
            string? selectedBlock,
            string? selectedMonth,
            string? selectedYear,
            string? btNoSearch,
            int? page)
        {
            if (HttpContext.Session.GetString("UserName") == null)
            {
                return RedirectToAction("Index", "Login");
            }

            selectedProject = string.IsNullOrWhiteSpace(selectedProject) ? null : selectedProject.Trim();
            selectedBlock = string.IsNullOrWhiteSpace(selectedBlock) ? null : selectedBlock.Trim();
            selectedMonth = string.IsNullOrWhiteSpace(selectedMonth) ? null : selectedMonth.Trim();
            selectedYear = string.IsNullOrWhiteSpace(selectedYear) ? null : selectedYear.Trim();
            btNoSearch = string.IsNullOrWhiteSpace(btNoSearch) ? null : btNoSearch.Trim();

            var projects = LoadCustomerProjectOptions();

            var months = new List<string>
            {
                "January", "February", "March", "April", "May", "June",
                "July", "August", "September", "October", "November", "December"
            };

            var years = NormalizeYearList(
                _dbContext.EBillComparisons
                    .AsNoTracking()
                    .Where(b => b.BillingYear != null && b.BillingYear != "")
                    .Select(b => b.BillingYear!)
                    .Distinct()
                    .ToList());

            List<string> blocks = new();
            if (!string.IsNullOrEmpty(selectedProject))
            {
                blocks = LoadCustomerBlocksForProject(selectedProject);
            }

            ViewBag.Projects = projects;
            ViewBag.Blocks = blocks;
            ViewBag.Months = months;
            ViewBag.Years = years;
            ViewBag.SelectedProject = selectedProject;
            ViewBag.SelectedBlock = selectedBlock;
            ViewBag.SelectedMonth = selectedMonth;
            ViewBag.SelectedYear = selectedYear;
            ViewBag.BTNoSearch = btNoSearch;

            var hasBtNo = !string.IsNullOrEmpty(btNoSearch);
            var hasProject = !string.IsNullOrEmpty(selectedProject);
            var hasMonth = !string.IsNullOrEmpty(selectedMonth);
            var hasYear = !string.IsNullOrEmpty(selectedYear);
            var hasBlock = !string.IsNullOrEmpty(selectedBlock);

            if (!hasBtNo && !hasProject && !hasMonth && !hasYear && !hasBlock)
            {
                return View(new StaticPagedList<BillDTO>(Array.Empty<BillDTO>(), 1, AllBillsPageSize, 0));
            }

            if (!hasBtNo)
            {
                if (!hasProject || !hasMonth || !hasYear)
                {
                    ViewBag.ErrorMessage = "Select Project, Month and Year to search, or enter BT No only.";
                    return View(new StaticPagedList<BillDTO>(Array.Empty<BillDTO>(), 1, AllBillsPageSize, 0));
                }
            }

            var whereSql = new System.Text.StringBuilder(" WHERE 1=1 ");
            var parameters = new List<Microsoft.Data.SqlClient.SqlParameter>();

            if (hasBtNo)
            {
                whereSql.Append(" AND b.BTNo LIKE @btNo ");
                parameters.Add(new Microsoft.Data.SqlClient.SqlParameter("@btNo", "%" + btNoSearch + "%"));
            }
            else
            {
                whereSql.Append(" AND c.Project = @project ");
                whereSql.Append(" AND b.BillingMonth = @month ");
                whereSql.Append(" AND b.BillingYear = @year ");
                parameters.Add(new Microsoft.Data.SqlClient.SqlParameter("@project", selectedProject));
                parameters.Add(new Microsoft.Data.SqlClient.SqlParameter("@month", selectedMonth));
                parameters.Add(new Microsoft.Data.SqlClient.SqlParameter("@year", selectedYear));

                if (hasBlock)
                {
                    whereSql.Append(" AND c.Block = @block ");
                    parameters.Add(new Microsoft.Data.SqlClient.SqlParameter("@block", selectedBlock));
                }
            }

            var fromSql = @"
FROM dbo.EBill_Comparison b
INNER JOIN dbo.CustomersDetail c ON b.BTNo = c.BTNo ";

            int pageNumber = page ?? 1;
            if (pageNumber < 1) pageNumber = 1;
            int skip = (pageNumber - 1) * AllBillsPageSize;

            var countSql = "SELECT COUNT(1) " + fromSql + whereSql;
            var dataSql = @"
SELECT
    b.uid AS Uid,
    c.CustomerNo,
    b.BTNo AS Btno,
    c.CustomerName,
    b.BillingMonth,
    b.BillingYear,
    b.DueDate,
    b.PaymentStatus,
    CAST(b.BillAmountAfterDueDate AS decimal(18,2)) AS BillAmountAfterDueDate,
    CAST(b.Arrears AS decimal(18,2)) AS Arrears,
    CAST(b.AmountPaid AS decimal(18,2)) AS AmountPaid,
    CAST(b.TotalUnit AS decimal(18,2)) AS TotalUnit,
    CAST(b.BillAmount AS decimal(18,2)) AS BillAmount,
    CASE
        WHEN b.TotalUnit IS NULL OR CAST(b.TotalUnit AS decimal(18,4)) = 0 THEN NULL
        ELSE CAST(b.EnergyCoast AS decimal(18,4)) / CAST(b.TotalUnit AS decimal(18,4))
    END AS UnitRate
" + fromSql + whereSql + @"
ORDER BY c.Project, c.Block, b.BTNo, b.BillingYear DESC, b.BillingMonth
OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY";

            var pageParams = parameters
                .Select(p => new Microsoft.Data.SqlClient.SqlParameter(p.ParameterName, p.Value ?? DBNull.Value))
                .ToList();
            pageParams.Add(new Microsoft.Data.SqlClient.SqlParameter("@skip", skip));
            pageParams.Add(new Microsoft.Data.SqlClient.SqlParameter("@take", AllBillsPageSize));

            var countParams = parameters
                .Select(p => new Microsoft.Data.SqlClient.SqlParameter(p.ParameterName, p.Value ?? DBNull.Value))
                .ToList();

            var rows = new List<BillDTO>();
            int totalCount = 0;

            var connection = _dbContext.Database.GetDbConnection();
            var shouldClose = connection.State != System.Data.ConnectionState.Open;
            if (shouldClose)
            {
                connection.Open();
            }

            try
            {
                using (var countCmd = connection.CreateCommand())
                {
                    countCmd.CommandText = countSql;
                    foreach (var p in countParams)
                    {
                        countCmd.Parameters.Add(p);
                    }
                    totalCount = Convert.ToInt32(countCmd.ExecuteScalar());
                }

                using (var dataCmd = connection.CreateCommand())
                {
                    dataCmd.CommandText = dataSql;
                    foreach (var p in pageParams)
                    {
                        dataCmd.Parameters.Add(p);
                    }

                    using var reader = dataCmd.ExecuteReader();
                    while (reader.Read())
                    {
                        rows.Add(new BillDTO
                        {
                            Uid = reader.GetInt32(reader.GetOrdinal("Uid")),
                            CustomerNo = reader["CustomerNo"] as string ?? string.Empty,
                            Btno = reader["Btno"] as string,
                            CustomerName = reader["CustomerName"] as string,
                            BillingMonth = reader["BillingMonth"] as string,
                            BillingYear = reader["BillingYear"] as string,
                            DueDate = reader["DueDate"] == DBNull.Value ? null : DateOnly.FromDateTime(Convert.ToDateTime(reader["DueDate"])),
                            PaymentStatus = reader["PaymentStatus"] as string,
                            BillAmountAfterDueDate = reader["BillAmountAfterDueDate"] == DBNull.Value ? null : Convert.ToDecimal(reader["BillAmountAfterDueDate"]),
                            Arrears = reader["Arrears"] == DBNull.Value ? null : Convert.ToDecimal(reader["Arrears"]),
                            AmountPaid = reader["AmountPaid"] == DBNull.Value ? null : Convert.ToDecimal(reader["AmountPaid"]),
                            TotalUnit = reader["TotalUnit"] == DBNull.Value ? null : Convert.ToDecimal(reader["TotalUnit"]),
                            BillAmount = reader["BillAmount"] == DBNull.Value ? null : Convert.ToDecimal(reader["BillAmount"]),
                            UnitRate = reader["UnitRate"] == DBNull.Value ? null : Convert.ToDecimal(reader["UnitRate"])
                        });
                    }
                }
            }
            finally
            {
                if (shouldClose)
                {
                    connection.Close();
                }
            }

            var pagedBills = new StaticPagedList<BillDTO>(rows, pageNumber, AllBillsPageSize, totalCount);

            if (pagedBills.TotalItemCount == 0)
            {
                ViewBag.ErrorMessage = "No comparison electricity bills found for the selected filters.";
            }

            return View(pagedBills);
        }

        [HttpGet]
        public IActionResult AllBillsNM(
            string? selectedProject,
            string? selectedBlock,
            string? selectedMonth,
            string? selectedYear,
            string? btNoSearch,
            int? page)
        {
            if (HttpContext.Session.GetString("UserName") == null)
            {
                return RedirectToAction("Index", "Login");
            }

            selectedProject = string.IsNullOrWhiteSpace(selectedProject) ? null : selectedProject.Trim();
            selectedBlock = string.IsNullOrWhiteSpace(selectedBlock) ? null : selectedBlock.Trim();
            selectedMonth = string.IsNullOrWhiteSpace(selectedMonth) ? null : selectedMonth.Trim();
            selectedYear = string.IsNullOrWhiteSpace(selectedYear) ? null : selectedYear.Trim();
            btNoSearch = string.IsNullOrWhiteSpace(btNoSearch) ? null : btNoSearch.Trim();

            var projects = LoadCustomerProjectOptions();

            var months = new List<string>
            {
                "January", "February", "March", "April", "May", "June",
                "July", "August", "September", "October", "November", "December"
            };

            var years = NormalizeYearList(
                _dbContext.ElectricityBillsNetMeters
                    .AsNoTracking()
                    .Where(b => b.BillingYear != null && b.BillingYear != "")
                    .Select(b => b.BillingYear!)
                    .Distinct()
                    .ToList());

            List<string> blocks = new();
            if (!string.IsNullOrEmpty(selectedProject))
            {
                blocks = LoadCustomerBlocksForProject(selectedProject);
            }

            ViewBag.Projects = projects;
            ViewBag.Blocks = blocks;
            ViewBag.Months = months;
            ViewBag.Years = years;
            ViewBag.SelectedProject = selectedProject;
            ViewBag.SelectedBlock = selectedBlock;
            ViewBag.SelectedMonth = selectedMonth;
            ViewBag.SelectedYear = selectedYear;
            ViewBag.BTNoSearch = btNoSearch;

            var hasBtNo = !string.IsNullOrEmpty(btNoSearch);
            var hasProject = !string.IsNullOrEmpty(selectedProject);
            var hasMonth = !string.IsNullOrEmpty(selectedMonth);
            var hasYear = !string.IsNullOrEmpty(selectedYear);
            var hasBlock = !string.IsNullOrEmpty(selectedBlock);

            if (!hasBtNo && !hasProject && !hasMonth && !hasYear && !hasBlock)
            {
                return View(new StaticPagedList<BillDTO>(Array.Empty<BillDTO>(), 1, AllBillsPageSize, 0));
            }

            if (!hasBtNo)
            {
                if (!hasProject || !hasMonth || !hasYear)
                {
                    ViewBag.ErrorMessage = "Select Project, Month and Year to search, or enter BT No only.";
                    return View(new StaticPagedList<BillDTO>(Array.Empty<BillDTO>(), 1, AllBillsPageSize, 0));
                }
            }

            var whereSql = new System.Text.StringBuilder(" WHERE 1=1 ");
            var parameters = new List<Microsoft.Data.SqlClient.SqlParameter>();

            if (hasBtNo)
            {
                whereSql.Append(" AND b.BTNo LIKE @btNo ");
                parameters.Add(new Microsoft.Data.SqlClient.SqlParameter("@btNo", "%" + btNoSearch + "%"));
            }
            else
            {
                whereSql.Append(" AND c.Project = @project ");
                whereSql.Append(" AND b.BillingMonth = @month ");
                whereSql.Append(" AND b.BillingYear = @year ");
                parameters.Add(new Microsoft.Data.SqlClient.SqlParameter("@project", selectedProject));
                parameters.Add(new Microsoft.Data.SqlClient.SqlParameter("@month", selectedMonth));
                parameters.Add(new Microsoft.Data.SqlClient.SqlParameter("@year", selectedYear));

                if (hasBlock)
                {
                    whereSql.Append(" AND c.Block = @block ");
                    parameters.Add(new Microsoft.Data.SqlClient.SqlParameter("@block", selectedBlock));
                }
            }

            var fromSql = @"
FROM dbo.ElectricityBillsNetMeter b
INNER JOIN dbo.CustomersDetail c ON b.BTNo = c.BTNo ";

            int pageNumber = page ?? 1;
            if (pageNumber < 1) pageNumber = 1;
            int skip = (pageNumber - 1) * AllBillsPageSize;

            var countSql = "SELECT COUNT(1) " + fromSql + whereSql;
            var dataSql = @"
SELECT
    b.uid AS Uid,
    c.CustomerNo,
    b.BTNo AS Btno,
    c.CustomerName,
    b.BillingMonth,
    b.BillingYear,
    b.DueDate,
    b.PaymentStatus,
    CAST(b.BillAmountAfterDueDate AS decimal(18,2)) AS BillAmountAfterDueDate,
    CAST(b.Arrears AS decimal(18,2)) AS Arrears,
    CAST(b.AmountPaid AS decimal(18,2)) AS AmountPaid,
    CAST(b.TotalUnit AS decimal(18,2)) AS TotalUnit,
    CAST(b.BillAmount AS decimal(18,2)) AS BillAmount,
    CASE
        WHEN b.TotalUnit IS NULL OR CAST(b.TotalUnit AS decimal(18,4)) = 0 THEN NULL
        ELSE CAST(b.EnergyCoast AS decimal(18,4)) / CAST(b.TotalUnit AS decimal(18,4))
    END AS UnitRate
" + fromSql + whereSql + @"
ORDER BY c.Project, c.Block, b.BTNo, b.BillingYear DESC, b.BillingMonth
OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY";

            var pageParams = parameters
                .Select(p => new Microsoft.Data.SqlClient.SqlParameter(p.ParameterName, p.Value ?? DBNull.Value))
                .ToList();
            pageParams.Add(new Microsoft.Data.SqlClient.SqlParameter("@skip", skip));
            pageParams.Add(new Microsoft.Data.SqlClient.SqlParameter("@take", AllBillsPageSize));

            var countParams = parameters
                .Select(p => new Microsoft.Data.SqlClient.SqlParameter(p.ParameterName, p.Value ?? DBNull.Value))
                .ToList();

            var rows = new List<BillDTO>();
            int totalCount = 0;

            var connection = _dbContext.Database.GetDbConnection();
            var shouldClose = connection.State != System.Data.ConnectionState.Open;
            if (shouldClose)
            {
                connection.Open();
            }

            try
            {
                using (var countCmd = connection.CreateCommand())
                {
                    countCmd.CommandText = countSql;
                    foreach (var p in countParams)
                    {
                        countCmd.Parameters.Add(p);
                    }
                    totalCount = Convert.ToInt32(countCmd.ExecuteScalar());
                }

                using (var dataCmd = connection.CreateCommand())
                {
                    dataCmd.CommandText = dataSql;
                    foreach (var p in pageParams)
                    {
                        dataCmd.Parameters.Add(p);
                    }

                    using var reader = dataCmd.ExecuteReader();
                    while (reader.Read())
                    {
                        rows.Add(new BillDTO
                        {
                            Uid = reader.GetInt32(reader.GetOrdinal("Uid")),
                            CustomerNo = reader["CustomerNo"] as string ?? string.Empty,
                            Btno = reader["Btno"] as string,
                            CustomerName = reader["CustomerName"] as string,
                            BillingMonth = reader["BillingMonth"] as string,
                            BillingYear = reader["BillingYear"] as string,
                            DueDate = reader["DueDate"] == DBNull.Value ? null : DateOnly.FromDateTime(Convert.ToDateTime(reader["DueDate"])),
                            PaymentStatus = reader["PaymentStatus"] as string,
                            BillAmountAfterDueDate = reader["BillAmountAfterDueDate"] == DBNull.Value ? null : Convert.ToDecimal(reader["BillAmountAfterDueDate"]),
                            Arrears = reader["Arrears"] == DBNull.Value ? null : Convert.ToDecimal(reader["Arrears"]),
                            AmountPaid = reader["AmountPaid"] == DBNull.Value ? null : Convert.ToDecimal(reader["AmountPaid"]),
                            TotalUnit = reader["TotalUnit"] == DBNull.Value ? null : Convert.ToDecimal(reader["TotalUnit"]),
                            BillAmount = reader["BillAmount"] == DBNull.Value ? null : Convert.ToDecimal(reader["BillAmount"]),
                            UnitRate = reader["UnitRate"] == DBNull.Value ? null : Convert.ToDecimal(reader["UnitRate"])
                        });
                    }
                }
            }
            finally
            {
                if (shouldClose)
                {
                    connection.Close();
                }
            }

            var pagedBills = new StaticPagedList<BillDTO>(rows, pageNumber, AllBillsPageSize, totalCount);

            if (pagedBills.TotalItemCount == 0)
            {
                ViewBag.ErrorMessage = "No Net Meter electricity bills found for the selected filters.";
            }

            return View(pagedBills);
        }

        [HttpGet]
        public JsonResult GetBlocksForAllBills(string project)
        {
            if (string.IsNullOrWhiteSpace(project))
            {
                return Json(new List<string>());
            }

            return Json(LoadCustomerBlocksForProject(project.Trim()));
        }

        public IActionResult BillReport()
        {
            var model = new BillReportViewModel
            {
                Months = Enumerable.Range(1, 12).Select(i => new SelectListItem
                {
                    Value = new DateTime(2000, i, 1).ToString("MMMM"),
                    Text = new DateTime(2000, i, 1).ToString("MMMM")
                }).ToList(),

                Years = _dbContext.ElectricityBills
                    .Select(b => b.BillingYear)
                    .Distinct()
                    .OrderByDescending(y => y)
                    .Select(y => new SelectListItem { Value = y, Text = y })
                    .ToList(),

                TotalCustomers = _dbContext.ElectricityBills.Select(b => b.Btno).Distinct().Count()
            };

            return View(model);
        }



        [HttpPost]
        public async Task<IActionResult> BillReport(BillReportViewModel model)
        {
            if (!string.IsNullOrEmpty(model.SelectedMonth) && !string.IsNullOrEmpty(model.SelectedYear))
            {
                // Get total customers from CustomersDetail table
                var totalCustomers = await _dbContext.CustomersDetails
                    .Select(c => c.Btno)
                    .Distinct()
                    .CountAsync();

                // Get total bills created for selected month & year
                var billsCreated = await _dbContext.ElectricityBills
                    .Where(b => b.BillingMonth == model.SelectedMonth && b.BillingYear == model.SelectedYear)
                    .Select(b => b.Btno)
                    .Distinct()
                    .CountAsync();

                // Calculate pending bills
                var pendingBills = totalCustomers - billsCreated;

                // Assign values to model
                model.TotalCustomers = totalCustomers;
                model.TotalBillsCreated = billsCreated;
                model.PendingBills = pendingBills;
            }

            // Keep dropdowns populated
            model.Months = Enumerable.Range(1, 12).Select(i => new SelectListItem
            {
                Value = new DateTime(2000, i, 1).ToString("MMMM"),
                Text = new DateTime(2000, i, 1).ToString("MMMM")
            }).ToList();

            model.Years = _dbContext.ElectricityBills
                .Select(b => b.BillingYear)
                .Distinct()
                .OrderByDescending(y => y)
                .Select(y => new SelectListItem { Value = y, Text = y })
                .ToList();

            return View(model);
        }






        public async Task<IActionResult> GeneratedBillsReport(string SelectedMonth, string SelectedYear)
        {
            var model = new ModedGenertedBillReport
            {
                SelectedMonth = SelectedMonth,
                SelectedYear = SelectedYear
            };

            var customers = await _dbContext.CustomersDetails.ToListAsync();
            var bills = await _dbContext.ElectricityBills
                .Where(b => b.BillingMonth == SelectedMonth && b.BillingYear == SelectedYear)
                .ToListAsync();

            model.GeneratedBills = customers.Select(c => new GeneratedBill
            {
                CustomerName = c.CustomerName,
                CustomerID = c.Btno,
                BillingMonth = SelectedMonth,
                BillingYear = SelectedYear,
                BillAmount = bills.FirstOrDefault(b => b.Btno == c.Btno)?.BillAmount ?? 0,
                BillStatus = bills.Any(b => b.Btno == c.Btno) ? "Created" : "Pending"
            }).ToList();

            return View(model);
        }







        private const int SearchBillPageSize = 50;

        [HttpGet]
        public IActionResult SearchBill(string? search, string? month, string? year, int? page)
        {
            var pagedBills = BuildSearchBillByKeyword(search, month, year, page);
            return View(pagedBills);
        }

        [HttpGet]
        public IActionResult PaidDetails(string? search, string? month, string? year, int? page)
        {
            var pagedBills = BuildSearchBillByKeyword(search, month, year, page);
            return View(pagedBills);
        }

        [HttpGet]
        public IActionResult PaidDetailsView(int id)
        {
            var bill = (
                from electricityBill in _dbContext.ElectricityBills
                join customer in _dbContext.CustomersDetails
                    on electricityBill.Btno equals customer.Btno into customerJoin
                from customer in customerJoin.DefaultIfEmpty()
                where electricityBill.Uid == id
                select new BillDTO
                {
                    Uid = electricityBill.Uid,
                    CustomerNo = customer != null ? customer.CustomerNo : string.Empty,
                    Btno = electricityBill.Btno,
                    CustomerName = customer != null ? customer.CustomerName : electricityBill.CustomerName,
                    Cnicno = customer != null ? customer.Cnicno : null,
                    FatherName = customer != null ? customer.FatherName : null,
                    InstalledOn = customer != null ? customer.InstalledOn : null,
                    MobileNo = customer != null ? customer.MobileNo : null,
                    TelephoneNo = customer != null ? customer.TelephoneNo : null,
                    Ntnnumber = customer != null ? customer.Ntnnumber : null,
                    City = customer != null ? customer.City : null,
                    Project = customer != null ? customer.Project : string.Empty,
                    SubProject = customer != null ? customer.SubProject : string.Empty,
                    TariffName = customer != null ? customer.TariffName : string.Empty,
                    BankNo = customer != null ? customer.BankNo : null,
                    BtnoMaintenance = customer != null ? customer.BtnoMaintenance : null,
                    Category = customer != null ? customer.Category : string.Empty,
                    Block = customer != null ? customer.Block : (electricityBill.Block ?? string.Empty),
                    PlotType = customer != null ? customer.PlotType : null,
                    Size = customer != null ? customer.Size : null,
                    Sector = customer != null ? customer.Sector : string.Empty,
                    PloNo = customer != null ? customer.PloNo : string.Empty,
                    BillStatusMaint = customer != null ? customer.BillStatusMaint : null,
                    BillStatus = customer != null ? customer.BillStatus : null,
                    InvoiceNo = electricityBill.InvoiceNo,
                    BillingMonth = electricityBill.BillingMonth,
                    BillingYear = electricityBill.BillingYear,
                    BillingDate = electricityBill.BillingDate,
                    DueDate = electricityBill.DueDate,
                    IssueDate = electricityBill.IssueDate,
                    ValidDate = electricityBill.ValidDate,
                    PaymentStatus = electricityBill.PaymentStatus,
                    PaymentDate = electricityBill.PaymentDate,
                    PaymentMethod = electricityBill.PaymentMethod,
                    BankDetail = electricityBill.BankDetail,
                    History = electricityBill.History,
                    BillAmountInDueDate = electricityBill.BillAmountInDueDate,
                    BillSurcharge = electricityBill.BillSurcharge,
                    BillAmountAfterDueDate = electricityBill.BillAmountAfterDueDate
                }).FirstOrDefault();

            if (bill == null)
            {
                return NotFound();
            }

            return View(bill);
        }

        [HttpGet]
        public IActionResult PrintBill(string? month, string? year, string? BtNo, string? block, int? page)
        {
            var pagedBills = BuildBillSearchResults(month, year, BtNo, block, page);
            return View(pagedBills);
        }

        [HttpPost]
        public IActionResult SearchBillPost(string? search, string? month, string? year)
        {
            return RedirectToAction(nameof(SearchBill), new { search, month, year, page = 1 });
        }

        [HttpPost]
        public IActionResult PaidDetailsPost(string? search, string? month, string? year)
        {
            return RedirectToAction(nameof(PaidDetails), new { search, month, year, page = 1 });
        }

        /// <summary>
        /// Prints selected bills via ElectricitySingleBill API using parallel BTNo / Month / Year arrays.
        /// Example: .../GetEBill?BillingMonths=July,July&BillingYears=2026,2026&BTNo=BTL-10014,BTL-10000
        /// </summary>
        [Route("PrintElectricitySingleBills")]
        [HttpPost]
        public async Task<IActionResult> PrintElectricitySingleBills([FromBody] ElectricitySingleBillPrintRequest request)
        {
            try
            {
                if (request?.Items == null || request.Items.Count == 0)
                {
                    return BadRequest("Please select at least one bill to print.");
                }

                var btNos = new List<string>();
                var months = new List<string>();
                var years = new List<string>();

                foreach (var item in request.Items)
                {
                    var btNo = item.BtNo?.Trim();
                    var month = item.Month?.Trim();
                    var year = item.Year?.Trim();

                    if (string.IsNullOrWhiteSpace(btNo)
                        || string.IsNullOrWhiteSpace(month)
                        || string.IsNullOrWhiteSpace(year))
                    {
                        return BadRequest("Each selected bill must include BTNo, Month and Year.");
                    }

                    btNos.Add(btNo);
                    months.Add(month);
                    years.Add(year);
                }

                var url =
                    "http://172.20.228.2:81/api/ElectricitySingleBill/GetEBill" +
                    $"?BillingMonths={Uri.EscapeDataString(string.Join(",", months))}" +
                    $"&BillingYears={Uri.EscapeDataString(string.Join(",", years))}" +
                    $"&BTNo={Uri.EscapeDataString(string.Join(",", btNos))}";

                var client = _httpClientFactory.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(120);
                client.DefaultRequestHeaders.Accept.Clear();
                client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/pdf"));

                var response = await client.GetAsync(url);
                if (!response.IsSuccessStatusCode)
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    return StatusCode((int)response.StatusCode, $"API Error: {errorContent}");
                }

                var pdfData = await response.Content.ReadAsByteArrayAsync();
                if (pdfData == null || pdfData.Length == 0)
                {
                    return BadRequest("Received empty PDF data from print service.");
                }

                Response.Headers["Content-Disposition"] = "attachment; filename=ElectricitySingleBills.pdf";
                return File(pdfData, "application/pdf");
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"Internal server error: {ex.Message}");
            }
        }

        /// <summary>
        /// Search bills by keyword (BTNo / Name / CNIC). Optional BillingMonth and BillingYear narrow results.
        /// Search text is required.
        /// </summary>
        private IPagedList<BillDTO> BuildSearchBillByKeyword(string? search, string? month, string? year, int? page)
        {
            search = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
            month = string.IsNullOrWhiteSpace(month) ? null : month.Trim();
            year = string.IsNullOrWhiteSpace(year) ? null : year.Trim();

            ViewBag.SelectedSearch = search;
            ViewBag.SelectedMonth = month;
            ViewBag.SelectedYear = year;

            if (string.IsNullOrEmpty(search))
            {
                if (!string.IsNullOrEmpty(month) || !string.IsNullOrEmpty(year))
                {
                    ViewBag.ErrorMessage = "Please enter BTNo, Name or CNIC to search. Month and Year are optional filters only.";
                }
                return new StaticPagedList<BillDTO>(Array.Empty<BillDTO>(), 1, SearchBillPageSize, 0);
            }

            var term = search.ToLower();

            var baseQuery =
                from bill in _dbContext.ElectricityBills
                join customer in _dbContext.CustomersDetails
                    on bill.Btno equals customer.Btno
                where (bill.Btno != null && bill.Btno.ToLower().Contains(term))
                      || (customer.CustomerName != null && customer.CustomerName.ToLower().Contains(term))
                      || (customer.Cnicno != null && customer.Cnicno.ToLower().Contains(term))
                select new { bill, customer };

            if (!string.IsNullOrEmpty(month))
            {
                baseQuery = baseQuery.Where(x => x.bill.BillingMonth == month);
            }

            if (!string.IsNullOrEmpty(year))
            {
                baseQuery = baseQuery.Where(x => x.bill.BillingYear == year);
            }

            var ordered = baseQuery
                .OrderBy(x => x.customer.Block)
                .ThenBy(x => x.bill.Btno)
                .ThenByDescending(x => x.bill.BillingYear)
                .ThenBy(x => x.bill.BillingMonth)
                .Select(x => new BillDTO
                {
                    Uid = x.bill.Uid,
                    CustomerNo = x.customer.CustomerNo,
                    Btno = x.bill.Btno,
                    CustomerName = x.customer.CustomerName,
                    Cnicno = x.customer.Cnicno,
                    FatherName = x.customer.FatherName,
                    InstalledOn = x.customer.InstalledOn,
                    MobileNo = x.customer.MobileNo,
                    TelephoneNo = x.customer.TelephoneNo,
                    Ntnnumber = x.customer.Ntnnumber,
                    City = x.customer.City,
                    Project = x.customer.Project,
                    SubProject = x.customer.SubProject,
                    TariffName = x.customer.TariffName,
                    BankNo = x.customer.BankNo,
                    BtnoMaintenance = x.customer.BtnoMaintenance,
                    Category = x.customer.Category,
                    Block = x.customer.Block,
                    PlotType = x.customer.PlotType,
                    Size = x.customer.Size,
                    Sector = x.customer.Sector,
                    PloNo = x.customer.PloNo,
                    BillStatusMaint = x.customer.BillStatusMaint,
                    BillStatus = x.customer.BillStatus,
                    InvoiceNo = x.bill.InvoiceNo,
                    BillingMonth = x.bill.BillingMonth,
                    BillingYear = x.bill.BillingYear,
                    BillingDate = x.bill.BillingDate,
                    DueDate = x.bill.DueDate,
                    IssueDate = x.bill.IssueDate,
                    ValidDate = x.bill.ValidDate,
                    PaymentStatus = x.bill.PaymentStatus,
                    PaymentDate = x.bill.PaymentDate,
                    PaymentMethod = x.bill.PaymentMethod,
                    BankDetail = x.bill.BankDetail,
                    History = x.bill.History,
                    BillAmountInDueDate = x.bill.BillAmountInDueDate,
                    BillSurcharge = x.bill.BillSurcharge,
                    BillAmountAfterDueDate = x.bill.BillAmountAfterDueDate
                });

            int pageNumber = page ?? 1;
            var pagedBills = ordered.ToPagedList(pageNumber, SearchBillPageSize);

            if (pagedBills.TotalItemCount == 0)
            {
                ViewBag.ErrorMessage = "No bills found for the provided search.";
            }

            return pagedBills;
        }

        private IPagedList<BillDTO> BuildBillSearchResults(
            string? month,
            string? year,
            string? BtNo,
            string? block,
            int? page)
        {
            month = string.IsNullOrWhiteSpace(month) ? null : month.Trim();
            year = string.IsNullOrWhiteSpace(year) ? null : year.Trim();
            BtNo = string.IsNullOrWhiteSpace(BtNo) ? null : BtNo.Trim();
            block = string.IsNullOrWhiteSpace(block) ? null : block.Trim();

            ViewBag.SelectedMonth = month;
            ViewBag.SelectedYear = year;
            ViewBag.SelectedBtNo = BtNo;
            ViewBag.SelectedBlock = block;
            PopulateSearchBillBlocks(block);

            var hasBtNo = !string.IsNullOrEmpty(BtNo);
            var hasMonth = !string.IsNullOrEmpty(month);
            var hasYear = !string.IsNullOrEmpty(year);
            var hasBlock = !string.IsNullOrEmpty(block);
            var hasAnyFilter = hasBtNo || hasMonth || hasYear || hasBlock;

            if (!hasAnyFilter)
            {
                return new StaticPagedList<BillDTO>(Array.Empty<BillDTO>(), 1, SearchBillPageSize, 0);
            }

            if (hasBlock && (!hasMonth || !hasYear) && !hasBtNo)
            {
                ViewBag.ErrorMessage = "When filtering by Block, please also select Month and Year.";
                return new StaticPagedList<BillDTO>(Array.Empty<BillDTO>(), 1, SearchBillPageSize, 0);
            }

            if ((hasMonth && !hasYear) || (!hasMonth && hasYear))
            {
                ViewBag.ErrorMessage = "Please select both Month and Year together, or search by BTNo only.";
                return new StaticPagedList<BillDTO>(Array.Empty<BillDTO>(), 1, SearchBillPageSize, 0);
            }

            var baseQuery =
                from bill in _dbContext.ElectricityBills
                join customer in _dbContext.CustomersDetails
                    on bill.Btno equals customer.Btno
                select new { bill, customer };

            if (hasBtNo)
            {
                baseQuery = baseQuery.Where(x => x.bill.Btno != null && x.bill.Btno.Trim() == BtNo);
            }

            if (hasMonth && hasYear)
            {
                baseQuery = baseQuery.Where(x => x.bill.BillingMonth == month && x.bill.BillingYear == year);
            }

            if (hasBlock)
            {
                baseQuery = baseQuery.Where(x => x.customer.Block != null && x.customer.Block.Trim() == block);
            }

            var ordered = baseQuery
                .OrderBy(x => x.customer.Block)
                .ThenBy(x => x.bill.Btno)
                .ThenByDescending(x => x.bill.BillingYear)
                .ThenBy(x => x.bill.BillingMonth)
                .Select(x => new BillDTO
                {
                    Uid = x.bill.Uid,
                    CustomerNo = x.customer.CustomerNo,
                    Btno = x.bill.Btno,
                    CustomerName = x.customer.CustomerName,
                    Cnicno = x.customer.Cnicno,
                    FatherName = x.customer.FatherName,
                    InstalledOn = x.customer.InstalledOn,
                    MobileNo = x.customer.MobileNo,
                    TelephoneNo = x.customer.TelephoneNo,
                    Ntnnumber = x.customer.Ntnnumber,
                    City = x.customer.City,
                    Project = x.customer.Project,
                    SubProject = x.customer.SubProject,
                    TariffName = x.customer.TariffName,
                    BankNo = x.customer.BankNo,
                    BtnoMaintenance = x.customer.BtnoMaintenance,
                    Category = x.customer.Category,
                    Block = x.customer.Block,
                    PlotType = x.customer.PlotType,
                    Size = x.customer.Size,
                    Sector = x.customer.Sector,
                    PloNo = x.customer.PloNo,
                    BillStatusMaint = x.customer.BillStatusMaint,
                    BillStatus = x.customer.BillStatus,
                    InvoiceNo = x.bill.InvoiceNo,
                    BillingMonth = x.bill.BillingMonth,
                    BillingYear = x.bill.BillingYear,
                    BillingDate = x.bill.BillingDate,
                    DueDate = x.bill.DueDate,
                    IssueDate = x.bill.IssueDate,
                    ValidDate = x.bill.ValidDate,
                    PaymentStatus = x.bill.PaymentStatus,
                    PaymentDate = x.bill.PaymentDate,
                    PaymentMethod = x.bill.PaymentMethod,
                    BankDetail = x.bill.BankDetail,
                    BillAmountInDueDate = x.bill.BillAmountInDueDate,
                    BillSurcharge = x.bill.BillSurcharge,
                    BillAmountAfterDueDate = x.bill.BillAmountAfterDueDate
                });

            int pageNumber = page ?? 1;
            var pagedBills = ordered.ToPagedList(pageNumber, SearchBillPageSize);

            if (pagedBills.TotalItemCount == 0)
            {
                ViewBag.ErrorMessage = "No bills found for the provided criteria.";
            }

            return pagedBills;
        }

        private void PopulateSearchBillBlocks(string? selectedBlock)
        {
            ViewBag.Blocks = _dbContext.CustomersDetails
                .Where(c => c.Block != null && c.Block.Trim() != "")
                .Select(c => c.Block!.Trim())
                .Distinct()
                .OrderBy(b => b)
                .ToList();
            ViewBag.SelectedBlock = selectedBlock;
        }


        private string NaturalSortKey(string input)
        {
            if (string.IsNullOrEmpty(input)) return input;
            return Regex.Replace(input, @"\d+", match => match.Value.PadLeft(10, '0'));
        }


        //[HttpPost]
        //public async Task<IActionResult> GeneratedBillsReport(BillReportViewModel model)
        //{
        //    if (!string.IsNullOrEmpty(model.SelectedMonth) && !string.IsNullOrEmpty(model.SelectedYear))
        //    {
        //        var customers = await _dbContext.CustomersDetails.ToListAsync(); // Fetch all customers

        //        var billedCustomers = await _dbContext.ElectricityBills
        //            .Where(b => b.BillingMonth == model.SelectedMonth && b.BillingYear == model.SelectedYear)
        //            .Select(b => b.Btno)
        //            .ToListAsync();

        //        model.TotalCustomers = customers.Count;
        //        model.TotalBillsCreated = billedCustomers.Count;
        //        model.PendingBills = model.TotalCustomers - model.TotalBillsCreated;

        //        // Get detailed customer records (both billed and pending)
        //        model.BilledCustomers = customers.Where(c => billedCustomers.Contains(c.Btno)).ToList();
        //        model.PendingCustomers = customers.Where(c => !billedCustomers.Contains(c.Btno)).ToList();
        //    }

        //    // Maintain month & year lists
        //    model.Months = Enumerable.Range(1, 12).Select(i => new SelectListItem
        //    {
        //        Value = new DateTime(2000, i, 1).ToString("MMMM"),
        //        Text = new DateTime(2000, i, 1).ToString("MMMM")
        //    }).ToList();

        //    model.Years = _dbContext.ElectricityBills
        //        .Select(b => b.BillingYear)
        //        .Distinct()
        //        .OrderByDescending(y => y)
        //        .Select(y => new SelectListItem { Value = y, Text = y })
        //        .ToList();

        //    return View(model);
        //}






        public IActionResult Customers()
        {
            if (HttpContext.Session.GetString("UserName") == null)
            {
                return RedirectToAction("Index", "Login");
            }

            var projects = _dbContext.Configurations
                .AsNoTracking()
                .Where(c => c.ConfigKey != null &&
                            c.ConfigValue != null &&
                            c.ConfigKey.Trim().ToLower() == "project" &&
                            c.ConfigValue.Trim() != "")
                .Select(c => c.ConfigValue!.Trim())
                .Distinct()
                .OrderBy(p => p)
                .ToList();

            var model = new EBillCustomerFilterViewModel
            {
                Projects = projects,
                Blocks = new List<string>(),
                Customers = new List<CustomersDetail>().ToPagedList(1, 20)
            };

            return View(model);
        }

        [HttpGet]
        public JsonResult GetCustomerBlocksByProject(string project)
        {
            var blocksQuery = _dbContext.CustomersDetails.AsQueryable();

            if (!string.IsNullOrWhiteSpace(project))
            {
                blocksQuery = blocksQuery.Where(c => c.Project == project);
            }

            var blocks = blocksQuery
                .Select(c => c.Block)
                .Where(b => b != null && b != "")
                .Distinct()
                .OrderBy(b => b)
                .ToList();

            return Json(blocks);
        }

        [HttpGet]
        public PartialViewResult FilterCustomers(string project, string block, string btNo, int? page)
        {
            var query = _dbContext.CustomersDetails.AsQueryable();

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

            const int pageSize = 20;
            var pageNumber = page ?? 1;

            var customers = query
                .OrderBy(c => c.Project)
                .ThenBy(c => c.Block)
                .ThenBy(c => c.Btno)
                .ToPagedList(pageNumber, pageSize);

            return PartialView("_EBillCustomersGrid", customers);
        }

    }

}

