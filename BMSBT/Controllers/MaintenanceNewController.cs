using BMSBT.BillServices;
using BMSBT.Models;
using BMSBT.Requests;
using BMSBT.ViewModels;
using BMSBT.DTO;
using BMSBT.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Linq;
using X.PagedList;
using X.PagedList.Extensions;
using X.PagedList.Mvc.Core;
using static BMSBT.Controllers.MaintenanceBillController;

namespace BMSBT.Controllers
{
    public class MaintenanceNewController : Controller
    {
        private readonly BmsbtContext _dbContext;
        private readonly MaintenanceFunctions MaintenanceFunctions;
        private readonly ICurrentOperatorService _operatorService;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IBillingLogicReader _billingLogicReader;
        private readonly IMaintenanceBillArchiveService _archiveService;

       
        public MaintenanceNewController(
            IHttpClientFactory httpClientFactory,
            BmsbtContext context,
            ICurrentOperatorService operatorService,
            IBillingLogicReader billingLogicReader,
            IMaintenanceBillArchiveService archiveService)
        {
            _dbContext = context;
            MaintenanceFunctions = new MaintenanceFunctions(_dbContext);
            _operatorService = operatorService;
            _httpClientFactory = httpClientFactory;
            _billingLogicReader = billingLogicReader;
            _archiveService = archiveService;
        }

        public override void OnActionExecuting(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context)
        {
            ViewBag.UserName = HttpContext.Session.GetString("UserName");
            ViewBag.LoginTime = HttpContext.Session.GetString("LoginTime");
            base.OnActionExecuting(context);
        }






        public IActionResult Index(string selectedYear, string selectedMonth, string project, bool generate = false)
        {
            var currentYear = DateTime.Now.Year.ToString();
            var currentMonth = DateTime.Now.ToString("MMMM");

            selectedYear = string.IsNullOrWhiteSpace(selectedYear) ? null : selectedYear.Trim();
            selectedMonth = string.IsNullOrWhiteSpace(selectedMonth) ? null : selectedMonth.Trim();
            project = string.IsNullOrWhiteSpace(project) ? null : project.Trim();

            ViewBag.SelectedYear = selectedYear ?? currentYear;
            ViewBag.SelectedMonth = selectedMonth ?? currentMonth;
            ViewBag.SelectedProject = project;

            var projects = _dbContext.CustomersMaintenance
                .AsNoTracking()
                .Where(c => c.Project != null && c.Project.Trim() != "")
                .Select(c => c.Project.Trim())
                .Distinct()
                .OrderBy(p => p)
                .ToList();
            ViewBag.Projects = projects;

            if (!generate)
            {
                ViewBag.HasResults = false;
                return View();
            }

            selectedYear = selectedYear ?? currentYear;
            selectedMonth = selectedMonth ?? currentMonth;
            ViewBag.SelectedYear = selectedYear;
            ViewBag.SelectedMonth = selectedMonth;

            // Customers (optionally filtered by project)
            var customersQuery = _dbContext.CustomersMaintenance.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(project))
            {
                customersQuery = customersQuery.Where(c =>
                    c.Project != null && c.Project.Trim() == project);
            }

            var customerCountsByProject = customersQuery
                .Where(c => c.Project != null && c.Project != "")
                .GroupBy(c => c.Project)
                .Select(g => new
                {
                    Project = g.Key,
                    Count = g.Count()
                })
                .OrderBy(g => g.Project)
                .ToList();

            ViewBag.ProjectCustomerCounts = customerCountsByProject;

            // Maintenance Bills summary (Generated, Paid, Unpaid) based on selected month/year/project
            var billsQuery =
                from bill in _dbContext.MaintenanceBills.AsNoTracking()
                join customer in _dbContext.CustomersMaintenance.AsNoTracking()
                    on bill.Btno equals customer.BTNo
                where bill.BillingYear == selectedYear
                      && bill.BillingMonth == selectedMonth
                select new { bill, customer };

            if (!string.IsNullOrWhiteSpace(project))
            {
                billsQuery = billsQuery.Where(x =>
                    x.customer.Project != null &&
                    x.customer.Project.Trim() == project);
            }

            var billsJoined = billsQuery.ToList();
            var billsData = billsJoined
                .GroupBy(x => x.bill.Uid)
                .Select(g => g.First())
                .ToList();

            int totalBills = billsData.Count;
            int totalAmountGenerated = billsData.Sum(x => x.bill.BillAmountInDueDate ?? 0);

            // Individual Status Calculations
            var paidBills = billsData.Where(x => x.bill.PaymentStatus == "paid" || x.bill.PaymentStatus == "Paid").ToList();
            var surchargeBills = billsData.Where(x =>
                x.bill.PaymentStatus == "paid with surcharge" ||
                x.bill.PaymentStatus == "Paid with Surcharge" ||
                x.bill.PaymentStatus == "PaidWithSurcharge" ||
                x.bill.PaymentStatus == "Paid with surcharge").ToList();
            var partialBills = billsData.Where(x =>
                x.bill.PaymentStatus == "paritally paid" ||
                x.bill.PaymentStatus == "Partially Paid" ||
                x.bill.PaymentStatus == "partially paid").ToList();
            var unpaidBills = billsData.Where(x =>
                x.bill.PaymentStatus == "unpaid" ||
                x.bill.PaymentStatus == "Unpaid" ||
                string.IsNullOrEmpty(x.bill.PaymentStatus)).ToList();

            var paidCustomersCount = paidBills
                .Where(x => !string.IsNullOrWhiteSpace(x.bill.Btno))
                .Select(x => x.bill.Btno!.Trim())
                .Distinct()
                .Count();
            var unpaidCustomersCount = unpaidBills
                .Where(x => !string.IsNullOrWhiteSpace(x.bill.Btno))
                .Select(x => x.bill.Btno!.Trim())
                .Distinct()
                .Count();

            // Bills by project for charts
            var billsByProject = billsData
                .GroupBy(x =>
                    string.IsNullOrWhiteSpace(x.customer.Project) ? "Unknown" : x.customer.Project.Trim())
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

            var projectLabels = customerCountsByProject
                .Select(x => x.Project)
                .Union(billsByProject.Keys, StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => p)
                .ToList();

            ViewBag.ChartProjectLabels = projectLabels;
            ViewBag.ChartProjectCustomerCounts = projectLabels
                .Select(p => customerCountsByProject.FirstOrDefault(c =>
                    string.Equals(c.Project, p, StringComparison.OrdinalIgnoreCase))?.Count ?? 0)
                .ToList();
            ViewBag.ChartProjectBillCounts = projectLabels
                .Select(p => billsByProject.TryGetValue(p, out var count) ? count : 0)
                .ToList();

            ViewBag.TotalCustomers = customersQuery.Count();
            ViewBag.TotalBills = totalBills;
            ViewBag.TotalAmountGenerated = totalAmountGenerated;
            ViewBag.PaidCustomersCount = paidCustomersCount;
            ViewBag.UnpaidCustomersCount = unpaidCustomersCount;

            ViewBag.PaidCount = paidBills.Count;
            ViewBag.PaidAmount = paidBills.Sum(x => x.bill.BillAmountInDueDate ?? 0);

            ViewBag.SurchargeCount = surchargeBills.Count;
            ViewBag.SurchargeAmount = surchargeBills.Sum(x => x.bill.BillAmountInDueDate ?? 0);

            ViewBag.PartialCount = partialBills.Count;
            ViewBag.PartialAmount = partialBills.Sum(x => x.bill.BillAmountInDueDate ?? 0);

            ViewBag.UnpaidBillsCount = unpaidBills.Count;
            ViewBag.BillUnpaidAmount = unpaidBills.Sum(x => x.bill.BillAmountInDueDate ?? 0);
            ViewBag.HasResults = true;

            return View();
        }

        [HttpGet]
        public IActionResult MaintenanceReports()
        {
            var vm = new MaintenanceSummaryReportViewModel
            {
                Projects = GetMaintenanceReportProjects(),
                Blocks = new List<string>()
            };
            return View("MaintenanceReports", vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult MaintenanceReports(MaintenanceSummaryReportViewModel model)
        {
            model.Projects = GetMaintenanceReportProjects();
            model.Blocks = GetMaintenanceReportBlocks(model.SelectedProject);

            if (string.IsNullOrWhiteSpace(model.SelectedProject)
                || string.IsNullOrWhiteSpace(model.SelectedYear)
                || string.IsNullOrWhiteSpace(model.SelectedMonth))
            {
                ViewBag.ErrorMessage = "Please select Project, Year, and Month. Block is optional (leave empty for all blocks in the project).";
                return View("MaintenanceReports", model);
            }

            var projectTrim = model.SelectedProject.Trim();

            var customersQuery = _dbContext.CustomersMaintenance
                .AsNoTracking()
                .Where(c => c.Project.Trim() == projectTrim);
            if (!string.IsNullOrWhiteSpace(model.SelectedBlock))
            {
                customersQuery = customersQuery.Where(c => c.Block == model.SelectedBlock);
            }

            model.TotalCustomers = customersQuery.Count();

            var blockFilter = model.SelectedBlock;
            var billsQuery =
                from bill in _dbContext.MaintenanceBills.AsNoTracking()
                join c in _dbContext.CustomersMaintenance.AsNoTracking() on bill.Btno equals c.BTNo
                where bill.BillingMonth == model.SelectedMonth
                      && bill.BillingYear == model.SelectedYear
                      && c.Project.Trim() == projectTrim
                      && (string.IsNullOrWhiteSpace(blockFilter) || c.Block == blockFilter)
                select bill;

            var billsList = billsQuery.ToList();
            model.TotalBillsGenerated = billsList.Count;
            model.PaidBillsCount = billsList.Count(b =>
                b.PaymentStatus == "paid" || b.PaymentStatus == "Paid");
            model.UnpaidBillsCount = billsList.Count(b =>
                b.PaymentStatus == "unpaid"
                || b.PaymentStatus == "Unpaid"
                || string.IsNullOrEmpty(b.PaymentStatus));
            model.HasResults = true;

            return View("MaintenanceReports", model);
        }

        private List<string> GetMaintenanceReportProjects()
        {
            return _dbContext.CustomersMaintenance
                .AsNoTracking()
                .Where(p => !string.IsNullOrWhiteSpace(p.Project))
                .Select(p => p.Project!.Trim())
                .Distinct()
                .OrderBy(p => p)
                .ToList();
        }

        private List<string> GetMaintenanceReportBlocks(string? project)
        {
            if (string.IsNullOrWhiteSpace(project))
            {
                return new List<string>();
            }

            var trim = project.Trim();
            return _dbContext.CustomersMaintenance
                .AsNoTracking()
                .Where(c => c.Project.Trim() == trim)
                .Select(c => c.Block)
                .Distinct()
                .OrderBy(b => b)
                .ToList();
        }

        public IActionResult CustomersMaintenance()
        {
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

            var model = new MaintenanceCustomerFilterViewModel
            {
                Projects = projects,
                Blocks = new List<string>(),
                Customers = new List<CustomersMaintenance>().ToPagedList(1, 20)
            };

            return View(model);
        }

        [HttpGet]
        public JsonResult GetBlocksByProject(string project)
        {
            var blocksQuery = _dbContext.CustomersMaintenance.AsNoTracking().AsQueryable();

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
        public PartialViewResult FilterCustomers(string project, string block, string btNo, string plotNo, int? page)
        {
            var query = _dbContext.CustomersMaintenance.AsQueryable();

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
                query = query.Where(c => c.BTNo != null && c.BTNo.Contains(term));
            }

            if (!string.IsNullOrWhiteSpace(plotNo))
            {
                var plotTerm = plotNo.Trim();
                query = query.Where(c => c.PloNo != null && c.PloNo.Contains(plotTerm));
            }

            int pageSize = 20;
            int pageNumber = (page ?? 1);

            var customers = query
                .OrderBy(c => c.Project)
                .ThenBy(c => c.Block)
                .ThenBy(c => c.BTNo)
                .ToPagedList(pageNumber, pageSize);

            return PartialView("_MaintenanceCustomersGrid", customers);
        }



        private static readonly int[] GenerateBillAllowedPageSizes = { 20, 50, 100, 150, 200 };
        private const int GenerateBillDefaultPageSize = 50;

        /// <summary>
        /// Multi BTNo generate/delete page (no grid). Uses operator billing month/year.
        /// </summary>
        public IActionResult MultiBills()
        {
            string userName = HttpContext.Session.GetString("UserName");
            ViewBag.OperatorName = userName;

            if (!string.IsNullOrEmpty(userName))
            {
                var userKey = userName.Trim();
                var operatorSetup = _dbContext.OperatorsSetups
                    .AsNoTracking()
                    .FirstOrDefault(o =>
                        (o.OperatorName != null && o.OperatorName == userKey) ||
                        (o.OperatorID != null && o.OperatorID == userKey));

                if (operatorSetup == null)
                {
                    operatorSetup = _dbContext.OperatorsSetups
                        .AsNoTracking()
                        .AsEnumerable()
                        .FirstOrDefault(o =>
                            string.Equals(o.OperatorName?.Trim(), userKey, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(o.OperatorID?.Trim(), userKey, StringComparison.OrdinalIgnoreCase));
                }

                if (operatorSetup != null)
                {
                    ViewBag.BillingMonth = operatorSetup.BillingMonth?.Trim();
                    ViewBag.BillingYear = operatorSetup.BillingYear?.Trim();
                }
            }

            return View();
        }

        public IActionResult GenerateBill(
            string selectedProject,
            string selectedBlock,
            string selectedStatus,
            string btNoSearch,
            int? page,
            int pageSize = GenerateBillDefaultPageSize)
        {
            // Strip spaces from BTNo search (e.g. "BTL - 15131" → "BTL-15131") before search/generate.
            btNoSearch = NormalizeGenerateBillBtNoSearch(btNoSearch);

            if (!GenerateBillAllowedPageSizes.Contains(pageSize))
            {
                pageSize = GenerateBillDefaultPageSize;
            }

            string userName = HttpContext.Session.GetString("UserName");
            ViewBag.OperatorName = userName;

            string? billingMonth = null;
            string? billingYear = null;

            if (!string.IsNullOrEmpty(userName))
            {
                var userKey = userName.Trim();
                var operatorSetup = _dbContext.OperatorsSetups
                    .AsNoTracking()
                    .FirstOrDefault(o =>
                        (o.OperatorName != null && o.OperatorName == userKey) ||
                        (o.OperatorID != null && o.OperatorID == userKey));

                // Fallback case-insensitive match only if exact miss
                if (operatorSetup == null)
                {
                    operatorSetup = _dbContext.OperatorsSetups
                        .AsNoTracking()
                        .AsEnumerable()
                        .FirstOrDefault(o =>
                            string.Equals(o.OperatorName?.Trim(), userKey, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(o.OperatorID?.Trim(), userKey, StringComparison.OrdinalIgnoreCase));
                }

                if (operatorSetup != null)
                {
                    billingMonth = operatorSetup.BillingMonth?.Trim();
                    billingYear = operatorSetup.BillingYear?.Trim();
                    ViewBag.BillingMonth = billingMonth;
                    ViewBag.BillingYear = billingYear;
                }
            }

            var projects = _dbContext.CustomersMaintenance
                .AsNoTracking()
                .Where(p => p.Project != null && p.Project != "")
                .Select(p => p.Project)
                .Distinct()
                .OrderBy(p => p)
                .ToList();

            var blocks = new List<string>();
            if (!string.IsNullOrWhiteSpace(selectedProject))
            {
                var trimProj = selectedProject.Trim();
                blocks = _dbContext.CustomersMaintenance
                    .AsNoTracking()
                    .Where(c => c.Project == trimProj && c.Block != null && c.Block != "")
                    .Select(c => c.Block)
                    .Distinct()
                    .OrderBy(b => b)
                    .ToList();
            }

            if (string.IsNullOrWhiteSpace(selectedStatus))
            {
                selectedStatus = "Not Generated";
            }

            IPagedList<CustomersMaintenance> pagedCustomers =
                new StaticPagedList<CustomersMaintenance>(Array.Empty<CustomersMaintenance>(), 1, pageSize, 0);

            bool hasBtNoSearch = !string.IsNullOrWhiteSpace(btNoSearch);
            bool hasProjectFilter = !string.IsNullOrWhiteSpace(selectedProject);
            bool canApplyStatusFilter = !string.IsNullOrWhiteSpace(billingMonth)
                                        && !string.IsNullOrWhiteSpace(billingYear);

            // Search when BTNo is entered and/or Project is selected
            if (hasBtNoSearch || hasProjectFilter)
            {
                var query = _dbContext.CustomersMaintenance.AsNoTracking()
                    .WhereNotOnCancellationList(_dbContext);

                if (hasProjectFilter)
                {
                    var trimProject = selectedProject.Trim();
                    query = query.Where(c => c.Project == trimProject);
                }

                if (!string.IsNullOrWhiteSpace(selectedBlock))
                {
                    var trimBlock = selectedBlock.Trim();
                    query = query.Where(c => c.Block == trimBlock);
                }

                if (hasBtNoSearch)
                {
                    var terms = ParseGenerateBillBtNos(btNoSearch);
                    if (terms.Count == 1)
                    {
                        var term = terms[0];
                        query = query.Where(c =>
                            (c.BTNo != null && c.BTNo.Contains(term)) ||
                            (c.BTNoMaintenance != null && c.BTNoMaintenance.Contains(term)));
                    }
                    else if (terms.Count > 1)
                    {
                        query = query.Where(c =>
                            (c.BTNo != null && terms.Contains(c.BTNo)) ||
                            (c.BTNoMaintenance != null && terms.Contains(c.BTNoMaintenance)));
                    }
                }

                // Status = Generated / Not Generated from MaintenanceBills (BillingMonth + BillingYear + BTNo)
                // BillGenerationStatus is only used for Generation Remark column (not here)
                if (canApplyStatusFilter)
                {
                    var month = billingMonth!;
                    var year = billingYear!;
                    var billedBtNosQuery = _dbContext.MaintenanceBills
                        .AsNoTracking()
                        .Where(b => b.BillingMonth == month
                                    && b.BillingYear == year
                                    && b.Btno != null
                                    && (b.PaymentStatus == null
                                        || b.PaymentStatus.ToLower() != "cancelled"))
                        .Select(b => b.Btno!);

                    if (string.Equals(selectedStatus, "Generated", StringComparison.OrdinalIgnoreCase))
                    {
                        query = query.Where(c =>
                            (c.BTNo != null && billedBtNosQuery.Contains(c.BTNo)) ||
                            (c.BTNoMaintenance != null && billedBtNosQuery.Contains(c.BTNoMaintenance)));
                    }
                    else if (string.Equals(selectedStatus, "Not Generated", StringComparison.OrdinalIgnoreCase))
                    {
                        query = query.Where(c =>
                            (c.BTNo == null || !billedBtNosQuery.Contains(c.BTNo)) &&
                            (c.BTNoMaintenance == null || !billedBtNosQuery.Contains(c.BTNoMaintenance)));
                    }
                }

                int pageNumber = page ?? 1;
                pagedCustomers = query
                    .OrderBy(c => c.Block)
                    .ThenBy(c => c.BTNo)
                    .ToPagedList(pageNumber, pageSize);
            }

            // Status column: when Status filter is applied, page rows already match it.
            // Otherwise resolve bill presence only for current page BTNos (~50).
            var billedBtNoSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (pagedCustomers.Count > 0 && canApplyStatusFilter)
            {
                if (string.Equals(selectedStatus, "Generated", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var c in pagedCustomers)
                    {
                        if (!string.IsNullOrWhiteSpace(c.BTNo))
                            billedBtNoSet.Add(c.BTNo!);
                        if (!string.IsNullOrWhiteSpace(c.BTNoMaintenance))
                            billedBtNoSet.Add(c.BTNoMaintenance!);
                    }
                }
                else if (!string.Equals(selectedStatus, "Not Generated", StringComparison.OrdinalIgnoreCase))
                {
                    var pageBtNos = pagedCustomers
                        .SelectMany(c => new[] { c.BTNo, c.BTNoMaintenance })
                        .Where(s => !string.IsNullOrWhiteSpace(s))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    if (pageBtNos.Count > 0)
                    {
                        var month = billingMonth!;
                        var year = billingYear!;
                        var billedOnPage = _dbContext.MaintenanceBills
                            .AsNoTracking()
                            .Where(b => b.BillingMonth == month
                                        && b.BillingYear == year
                                        && b.Btno != null
                                        && pageBtNos.Contains(b.Btno)
                                        && (b.PaymentStatus == null
                                            || b.PaymentStatus.ToLower() != "cancelled"))
                            .Select(b => b.Btno!)
                            .Distinct()
                            .ToList();

                        billedBtNoSet = new HashSet<string>(billedOnPage, StringComparer.OrdinalIgnoreCase);
                    }
                }
                // Not Generated filter → leave set empty so Status column shows Not Generated
            }

            ViewBag.Projects = projects;
            ViewBag.Blocks = blocks;
            ViewBag.SelectedProject = selectedProject;
            ViewBag.SelectedBlock = selectedBlock;
            ViewBag.SelectedStatus = selectedStatus;
            ViewBag.BTNoSearch = btNoSearch;
            ViewBag.PageSize = pageSize;
            ViewBag.Statuses = new List<string> { "Not Generated", "Generated" };
            ViewBag.BilledBtNos = billedBtNoSet;

            return View(pagedCustomers);
        }




        [HttpPost]
        
        public async Task<IActionResult> GenerateMaintenanceBills([FromBody] MaintenanceBillRequest request)
        {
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

            // Generate bills for each selected customer ID
            foreach (var customerId in request.SelectedIds)
            {
                // Call the function to generate the bill for each customer
                var result = MaintenanceFunctions.GenerateBillForCustomer(customerId, billingMonth, billingYear, previousMonth, previousYear, IssueDate, DueDate);
                results.Add(result);
            }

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





        //[HttpGet] // Changed from [HttpPost]
        //public IActionResult MaintenanceBillsSearch(string billingMonth, string billingYear, string block, string btNo, int? page)
        //{
        //    ViewBag.Months = GetMonths();
        //    ViewBag.Years = GetYears();

        //    var query = _dbContext.MaintenanceBills.AsQueryable();
        //    bool hasFilter = false;

        //    if (!string.IsNullOrEmpty(billingMonth))
        //    {
        //        query = query.Where(x => x.BillingMonth == billingMonth);
        //        hasFilter = true;
        //    }

        //    if (!string.IsNullOrEmpty(billingYear))
        //    {
        //        query = query.Where(x => x.BillingYear == billingYear);
        //        hasFilter = true;
        //    }

        //    if (!string.IsNullOrEmpty(block))
        //    {
        //        query = query.Where(x => x.Btno == block);
        //        hasFilter = true;
        //    }

        //    if (!string.IsNullOrEmpty(btNo))
        //    {
        //        query = query.Where(x => x.Btno == btNo);
        //        hasFilter = true;
        //    }

        //    const int pageSize = 50;
        //    var pageNumber = page ?? 1;

        //    var totalRecords = query.Count();
        //    var items = query.Skip((pageNumber - 1) * pageSize).Take(pageSize).ToList();

        //    // Always show grid if there are records, regardless of filters
        //    ViewBag.ShowGrid = items.Any() || hasFilter || pageNumber > 1;

        //    return View(new PaginationViewModel<MaintenanceBill>
        //    {
        //        Items = items,
        //        PageNumber = pageNumber,
        //        PageSize = pageSize,
        //        TotalRecords = totalRecords
        //    });
        //}

        private List<string> GetMonths()
        {
            return new List<string> { "January", "February", "March", "April", "May", "June", "July",
                              "August", "September", "October", "November", "December" };
        }

        private List<string> GetYears()
        {
            return new List<string> { "2024", "2025" };
        }




        //[HttpGet]
        //public IActionResult MaintenanceBillsSearch(string billingMonth, string billingYear, string block, string btNo, int? page)
        //{
        //    ViewBag.Months = GetMonths();
        //    ViewBag.Years = GetYears();

        //    // Start with a join between MaintenanceBills and CustomersDetail
        //    //var query = from mb in _dbContext.MaintenanceBills
        //    //            join cd in _dbContext.CustomersDetails on mb.Btno equals cd.Btno into customerJoin
        //    //            from customer in customerJoin.DefaultIfEmpty() // Left join
        //    //            select new
        //    //            {
        //    //                MaintenanceBill = mb,
        //    //                CustomerBlock = customer.Block
        //    //            };


        //    var query = from mb in _dbContext.MaintenanceBills
        //                join cd in _dbContext.CustomersDetails on mb.Btno equals cd.Btno into customerJoin
        //                from customer in customerJoin.DefaultIfEmpty()
        //                select new MaintenanceBillViewModel  // Using ViewModel
        //                {
        //                    MaintenanceBill = mb,
        //                    Block = customer.Block
        //                };

        //    bool hasFilter = false;

        //    if (!string.IsNullOrEmpty(billingMonth))
        //    {
        //        query = query.Where(x => x.MaintenanceBill.BillingMonth == billingMonth);
        //        hasFilter = true;
        //    }

        //    if (!string.IsNullOrEmpty(billingYear))
        //    {
        //        query = query.Where(x => x.MaintenanceBill.BillingYear == billingYear);
        //        hasFilter = true;
        //    }

        //    if (!string.IsNullOrEmpty(block))
        //    {
        //        query = query.Where(x => x.Block == block);
        //        hasFilter = true;
        //    }

        //    if (!string.IsNullOrEmpty(btNo))
        //    {
        //        query = query.Where(x => x.MaintenanceBill.Btno == btNo);
        //        hasFilter = true;
        //    }

        //    const int pageSize = 50;
        //    var pageNumber = page ?? 1;

        //    // Get total count before pagination
        //    var totalRecords = query.Count();

        //    // Apply pagination and select only the MaintenanceBill entities
        //    var items = query
        //        .Skip((pageNumber - 1) * pageSize)
        //        .Take(pageSize)
        //        .Select(x => x.MaintenanceBill)
        //        .ToList();

        //    ViewBag.ShowGrid = hasFilter || pageNumber > 1;

        //    return View(new PaginationViewModel<MaintenanceBillViewModel>
        //    {
        //        Items = items,
        //        PageNumber = pageNumber,
        //        PageSize = pageSize,
        //        TotalRecords = totalRecords
        //    });
        //}


        [HttpGet]
        public IActionResult MaintenanceBillsSearch(string billingMonth, string billingYear, string block, string btNo, int? page)
        {
            ViewBag.Months = GetMonths();
            ViewBag.Years = GetYears();


               ViewBag.Blocks = _dbContext.CustomersMaintenance
                .Select(c => c.Block)
                .Where(b => !string.IsNullOrEmpty(b))
                .Distinct()
                .OrderBy(b => b)
                .ToList();
            ViewBag.SelectedBlock = block; // This comes from your action parameter


            // Check if all filter parameters are empty
            bool noFilterSelected = string.IsNullOrEmpty(billingMonth) &&
                                    string.IsNullOrEmpty(billingYear) &&
                                    string.IsNullOrEmpty(block) &&
                                    string.IsNullOrEmpty(btNo);

            // Set ViewBag message and empty grid if no filter is selected
            if (noFilterSelected)
            {
                ViewBag.Message = "Please select bill generation criteria.";
                ViewBag.ShowGrid = false;

                return View(new PaginationViewModel<MaintenanceBillViewModel>
                {
                    Items = new List<MaintenanceBillViewModel>(),
                    PageNumber = 1,
                    PageSize = 50,
                    TotalRecords = 0
                });
            }




            //var baseQuery = from mb in _dbContext.MaintenanceBills
            //                join cd in _dbContext.CustomersMaintenance on mb.Btno equals cd.Btno
            //                select new { mb, cd };

            var baseQuery = from mb in _dbContext.MaintenanceBills
                            join cm in _dbContext.CustomersMaintenance on mb.Btno equals cm.BTNo
                            select new { mb, cm };


            // Apply filters
            if (!string.IsNullOrEmpty(billingMonth))
            {
                baseQuery = baseQuery.Where(x => x.mb.BillingMonth == billingMonth);
            }

            if (!string.IsNullOrEmpty(billingYear))
            {
                baseQuery = baseQuery.Where(x => x.mb.BillingYear == billingYear);
            }

            if (!string.IsNullOrEmpty(block))
            {
                baseQuery = baseQuery.Where(x => x.cm.Block == block);
            }

            if (!string.IsNullOrEmpty(btNo))
            {
                baseQuery = baseQuery.Where(x => x.mb.Btno == btNo);
            }

            var query = baseQuery.Select(x => new MaintenanceBillViewModel
            {
                Uid = x.mb.Uid, // ✅ Make sure mb.Uid is correctly mapped
                InvoiceNo = x.mb.InvoiceNo,
                CustomerName = x.mb.CustomerName,
                Btno = x.mb.Btno,
                BillingMonth = x.mb.BillingMonth,
                BillingYear = x.mb.BillingYear,
                BillAmountInDueDate = x.mb.BillAmountInDueDate,
                BillAmountAfterDueDate = x.mb.BillAmountAfterDueDate,
                PaymentStatus = x.mb.PaymentStatus,
                Block = x.cm.Block,
                DueDate = x.mb.DueDate,
              
                //DueDate = x.mb.DueDate.HasValue
                //    ? x.mb.DueDate.Value.ToString("dd/MM/yyyy")
                //    : null // Format the DueDate as "dd/MM/yyyy"        

            });

            const int pageSize = 50;
            var pageNumber = page ?? 1;

            var totalRecords = query.Count();
            var items = query.Skip((pageNumber - 1) * pageSize)
                            .Take(pageSize)
                            .ToList();

            ViewBag.ShowGrid = items.Any() ||
                             !string.IsNullOrEmpty(billingMonth) ||
                             !string.IsNullOrEmpty(billingYear) ||
                             !string.IsNullOrEmpty(block) ||
                             !string.IsNullOrEmpty(btNo);

            return View(new PaginationViewModel<MaintenanceBillViewModel>
            {
                Items = items,
                PageNumber = pageNumber,
                PageSize = pageSize,
                TotalRecords = totalRecords
            });
        }





        public IActionResult Details(int id)
        {
            var bill = _dbContext.MaintenanceBills.FirstOrDefault(x => x.Uid == id);
            if (bill == null)
            {
                return NotFound();
            }

            EnsureFineDeptFromFines(bill);
            LoadCustomerPlotFieldsForBill(bill.Btno);
            ViewBag.CanCancelBill = CustomersMaintenanceController.IsCancellablePaymentStatus(bill.PaymentStatus);
            return View(bill);
        }

        /// <summary>
        /// Cancel unpaid bill by Uid: archive to MaintenanceBillsArchived, delete from live tables.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CancelBill(int id, string? reason)
        {
            var bill = await _dbContext.MaintenanceBills.AsNoTracking()
                .FirstOrDefaultAsync(b => b.Uid == id);
            if (bill == null)
            {
                return NotFound();
            }

            var cancelReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
            if (string.IsNullOrWhiteSpace(cancelReason))
            {
                TempData["ErrorMessage"] = "Please enter a reason before cancelling the bill.";
                return RedirectToAction(nameof(Details), new { id });
            }

            if (cancelReason.Length > 500)
            {
                cancelReason = cancelReason[..500];
            }

            if (!CustomersMaintenanceController.IsCancellablePaymentStatus(bill.PaymentStatus))
            {
                TempData["ErrorMessage"] =
                    $"Only unpaid bills can be cancelled. Current status: {bill.PaymentStatus ?? "(empty)"}.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var user = HttpContext.Session.GetString("UserName")
                       ?? HttpContext.Session.GetString("Username")
                       ?? "System";
            var bt = bill.Btno;
            var month = bill.BillingMonth;
            var year = bill.BillingYear;

            var archived = await _archiveService.ArchiveAndRemoveAsync(
                bill, user, cancelReason);

            if (!string.IsNullOrWhiteSpace(bt))
            {
                var btTrim = bt.Trim();
                var customer = await _dbContext.CustomersMaintenance
                    .FirstOrDefaultAsync(c =>
                        (c.BTNo != null && c.BTNo == btTrim) ||
                        (c.BTNoMaintenance != null && c.BTNoMaintenance == btTrim));
                if (customer != null)
                {
                    var historyLine =
                        $"[{DateTime.Now:dd-MMM-yyyy HH:mm}] Cancelled & archived by {user} | Reason: {cancelReason}";
                    customer.BillStatusMaint = null;
                    customer.BillGenerationStatus = null;
                    customer.History = string.IsNullOrWhiteSpace(customer.History)
                        ? historyLine
                        : customer.History.TrimEnd() + Environment.NewLine + historyLine;
                    await _dbContext.SaveChangesAsync();
                }
            }

            TempData["SuccessMessage"] =
                $"Bill {bt} ({month} {year}) cancelled and moved to Archived Bills.";
            return RedirectToAction(nameof(ArchivedBillDetails), new { id = archived.Uid });
        }

        /// <summary>Cancelled / archived maintenance bills (dbo.MaintenanceBillsArchived).</summary>
        [HttpGet]
        public async Task<IActionResult> ArchivedBills(
            string? selectedMonth,
            string? selectedYear,
            string? btNoSearch,
            int? page)
        {
            await _archiveService.EnsureSchemaAsync();

            var query = _dbContext.MaintenanceBillsArchived.AsNoTracking().AsQueryable();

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
            var pageSize = 50;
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
            await _archiveService.EnsureSchemaAsync();
            var bill = await _dbContext.MaintenanceBillsArchived.AsNoTracking()
                .FirstOrDefaultAsync(b => b.Uid == id);
            if (bill == null)
                return NotFound();

            LoadCustomerPlotFieldsForBill(bill.Btno);
            return View(bill);
        }

        [HttpGet]
        public IActionResult Edit(int id)
        {
            var bill = _dbContext.MaintenanceBills.Find(id);
            //var bill = _dbContext.MaintenanceBills.FirstOrDefault(x => x.Uid == id);
            if (bill == null)
            {
                return NotFound();
            }

            // Load Block options from CustomersMaintenance
            ViewBag.BlockList = _dbContext.CustomersMaintenance
                .Select(x => x.Block)
                .Distinct()
                .OrderBy(x => x)
                .ToList();

            return View(bill);
        }



        //[HttpPost]
        //[ValidateAntiForgeryToken]
        //public IActionResult Edit(int id, MaintenanceBill updatedBill)
        //{

        //    if (id != updatedBill.Uid)
        //    {
        //        return BadRequest();
        //    }

        //    if (!ModelState.IsValid)
        //    {
        //        return View(updatedBill);
        //    }

        //    var existingBill = _dbContext.MaintenanceBills.FirstOrDefault(x => x.Uid == id);
        //    if (existingBill == null)
        //    {
        //        return NotFound();
        //    }

        //    // Update properties
        //    existingBill.CustomerName = updatedBill.CustomerName;
        //    existingBill.Btno = updatedBill.Btno;
        //    existingBill.BillingMonth = updatedBill.BillingMonth;
        //    existingBill.BillingYear = updatedBill.BillingYear;
        //    existingBill.BillAmountInDueDate = updatedBill.BillAmountInDueDate;
        //    existingBill.BillAmountAfterDueDate = updatedBill.BillAmountAfterDueDate;
        //    existingBill.PaymentStatus = updatedBill.PaymentStatus;
        //    existingBill.LastUpdated = DateTime.Now;

        //    _dbContext.SaveChanges();

        //    return RedirectToAction(nameof(MaintenanceBillsSearch));
        //}


        ////Working
        //[HttpPost]
        //[ValidateAntiForgeryToken]
        //public async Task<IActionResult> Edit(MaintenanceBill bill)
        //{
        //    if (!ModelState.IsValid)
        //        return View(bill);

        //    var existingBill = await _dbContext.MaintenanceBills.FindAsync(bill.Uid);
        //    if (existingBill == null)
        //        return NotFound();

        //    // Only update DueDate
        //    if (existingBill.DueDate != bill.DueDate)
        //    {
        //        string user = HttpContext.Session.GetString("Username") ?? "Unknown User";
        //        string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        //        string newEntry = $"DueDate updated to {bill.DueDate:yyyy-MM-dd} by {user} at {timestamp}";

        //        // Append to history
        //        if (!string.IsNullOrEmpty(existingBill.History))
        //        {
        //            existingBill.History += Environment.NewLine + newEntry;
        //        }
        //        else
        //        {
        //            existingBill.History = newEntry;
        //        }

        //        existingBill.DueDate = bill.DueDate;
        //    }

        //    // Save changes
        //    await _dbContext.SaveChangesAsync();
        //    return RedirectToAction("MaintenanceBillsSearch");
        //}


        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(MaintenanceBill model, string action)
        {
            var bill = await _dbContext.MaintenanceBills.FindAsync(model.Uid);
            if (bill == null) return NotFound();

            string user = HttpContext.Session.GetString("Username") ?? "Unknown User";
            string timestamp = DateTime.Now.ToString("dd-MMM-yyyy HH:mm");

            if (action == "delete")
            {
                // Soft delete
                if (!bill.Btno.EndsWith("-Delete"))
                {
                    bill.Btno += "-Delete";
                    bill.BillingMonth += "-Delete";
                }

                bill.History += Environment.NewLine + $"Soft deleted by {user} on {timestamp}";

                await _dbContext.SaveChangesAsync();
                return RedirectToAction("MaintenanceBillsSearch");
            }

            if (action == "update")
            {
                if (bill.DueDate != model.DueDate)
                {
                    bill.History += Environment.NewLine + $"DueDate updated from {bill.DueDate:dd-MMM-yyyy} to {model.DueDate:dd-MMM-yyyy} by {user} on {timestamp}";
                    bill.DueDate = model.DueDate;
                }

                await _dbContext.SaveChangesAsync();
                return RedirectToAction("MaintenanceBillsSearch");
            }

            return View(model);
        }














        [Route("PrintMMultiBills")]
        [HttpGet]
        public async Task<IActionResult> PrintMMultiBills()
        {
            var projects = _dbContext.Configurations
                         .Where(c => c.ConfigKey == "Project")
                         .Select(c => c.ConfigValue)
                         .ToList();

            ViewBag.Projects = SplitCommaValues(projects);
            
            return View();
        }

        /// <summary>
        /// Same print API as PrintMMultiBills, with a compact 4-column filter layout.
        /// </summary>
        [Route("Print-Bills")]
        [HttpGet]
        public IActionResult PrintBills()
        {
            var projects = _dbContext.Configurations
                         .Where(c => c.ConfigKey == "Project")
                         .Select(c => c.ConfigValue)
                         .ToList();

            ViewBag.Projects = SplitCommaValues(projects);
            return View();
        }




        [Route("PrintMMultiBills")]
        [HttpPost]
        public async Task<IActionResult> PrintMMultiBills([FromBody] PrintBillRequest request)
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
                var url = $"http://172.20.228.2:81/api/MaintenanceBill/GetMBill?category={JoinCommaQuery(request.category)}&block={JoinCommaQuery(request.block)}&month={Uri.EscapeDataString(request.month)}&year={Uri.EscapeDataString(request.year)}&project={JoinCommaQuery(request.project)}";

                // RDLC API
                //var url = $"http://172.20.228.2:88/api/MaintenanceBill/GetMBill?category={request.category}&block={request.block}&month={request.month}&year={request.year}&project={request.project}";


          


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






        [Route("PrintMBillsAMI")]
        [HttpGet]
        public IActionResult PrintMBillsAMI()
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
                : new List<string> { "Residential", "Commercial" };

            return View();
        }

        [Route("PrintMBillsAMI")]
        [HttpPost]
        public async Task<IActionResult> PrintMBillsAMI([FromBody] PrintBillRequest request)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(request.category) ||
                    string.IsNullOrWhiteSpace(request.block) ||
                    string.IsNullOrWhiteSpace(request.month) ||
                    string.IsNullOrWhiteSpace(request.year) ||
                    string.IsNullOrWhiteSpace(request.project))
                {
                    return BadRequest("All fields must be provided.");
                }

                var client = _httpClientFactory.CreateClient();
                client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/pdf"));

                var url =
                    $"http://172.20.228.2:81/api/MaintenanceBillsAMI/GetAMIBill" +
                    $"?block={JoinCommaQuery(request.block)}" +
                    $"&Category={JoinCommaQuery(request.category)}" +
                    $"&month={Uri.EscapeDataString(request.month)}" +
                    $"&year={Uri.EscapeDataString(request.year)}" +
                    $"&Project={JoinCommaQuery(request.project)}";

                var response = await client.GetAsync(url);

                if (!response.IsSuccessStatusCode)
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    return StatusCode((int)response.StatusCode, $"API Error: {errorContent}");
                }

                var pdfData = await response.Content.ReadAsByteArrayAsync();

                if (pdfData == null || pdfData.Length == 0)
                {
                    return BadRequest("Received empty PDF data");
                }

                Response.Headers["Content-Disposition"] = "attachment; filename=MaintenanceBillAMI.pdf";
                return File(pdfData, "application/pdf");
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"Internal server error: {ex.Message}");
            }
        }




        /// <summary>
        /// Print one bill from Details. GetMBill matches BTNo+Month+Year and includes every live row —
        /// so unpaid duplicates for the same period are archived first (keeps the opened bill).
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> PrintBillPdf(int id)
        {
            try
            {
                var bill = await _dbContext.MaintenanceBills.AsNoTracking()
                    .FirstOrDefaultAsync(b => b.Uid == id);
                if (bill == null)
                    return NotFound("Bill not found.");

                var btNo = (bill.Btno ?? string.Empty).Trim();
                var month = (bill.BillingMonth ?? string.Empty).Trim();
                var year = (bill.BillingYear ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(btNo) || string.IsNullOrWhiteSpace(month) || string.IsNullOrWhiteSpace(year))
                    return BadRequest("BTNo, BillingMonth and BillingYear are required to print.");

                // GetMBill has no Uid filter — archive other unpaid duplicates for this period.
                var duplicates = await _dbContext.MaintenanceBills
                    .Where(b => b.Uid != id
                                && b.Btno == btNo
                                && b.BillingMonth == month
                                && b.BillingYear == year)
                    .ToListAsync();

                var user = HttpContext.Session.GetString("UserName")
                           ?? HttpContext.Session.GetString("Username")
                           ?? "System";

                foreach (var dup in duplicates)
                {
                    if (!CustomersMaintenanceController.IsCancellablePaymentStatus(dup.PaymentStatus))
                        continue;

                    await _archiveService.ArchiveAndRemoveAsync(
                        dup,
                        user,
                        $"Auto-archived unpaid duplicate before print of Uid {id}");
                }

                var remainingOthers = await _dbContext.MaintenanceBills.AsNoTracking()
                    .Where(b => b.Uid != id
                                && b.Btno == btNo
                                && b.BillingMonth == month
                                && b.BillingYear == year)
                    .Select(b => new { b.Uid, b.PaymentStatus })
                    .ToListAsync();

                if (remainingOthers.Count > 0)
                {
                    var list = string.Join(", ", remainingOthers.Select(x => $"{x.Uid} ({x.PaymentStatus})"));
                    return BadRequest(
                        $"Cannot print a single PDF: other live bill(s) still exist for {btNo} {month} {year}: {list}. Cancel those duplicates first.");
                }

                return await FetchSsqCursorMBillPdfAsync(month, year, btNo);
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"Internal server error: {ex.Message}");
            }
        }

        /// <summary>
        /// RDLC single-bill PDF via GetSingleMBill (BTNo + BillingMonth + BillingYear from this Details row).
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> PrintBillRdlc(int id)
        {
            try
            {
                var bill = await _dbContext.MaintenanceBills.AsNoTracking()
                    .FirstOrDefaultAsync(b => b.Uid == id);
                if (bill == null)
                    return NotFound("Bill not found.");

                var btNo = (bill.Btno ?? string.Empty).Trim();
                var month = (bill.BillingMonth ?? string.Empty).Trim();
                var year = (bill.BillingYear ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(btNo) || string.IsNullOrWhiteSpace(month) || string.IsNullOrWhiteSpace(year))
                    return BadRequest("BTNo, BillingMonth and BillingYear are required to print RDLC.");

                return await FetchSingleMBillRdlcPdfAsync(month, year, btNo);
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"Internal server error: {ex.Message}");
            }
        }

        [Route("SSQCursorPrintMMultiBills")]
        [HttpPost]
        public async Task<IActionResult> SSQCursorPrintMMultiBills(
        [FromBody] SSQCursorPrintBillRequest request)
        {
            try
            {
                // ✅ Validate required parameters
                if (string.IsNullOrWhiteSpace(request.month) ||
                    string.IsNullOrWhiteSpace(request.year) ||
                    string.IsNullOrWhiteSpace(request.btNo))
                {
                    return BadRequest("BillingMonth, BillingYear and BTNo are required.");
                }

                return await FetchSsqCursorMBillPdfAsync(request.month, request.year, request.btNo);
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"Internal server error: {ex.Message}");
            }
        }

        private async Task<IActionResult> FetchSsqCursorMBillPdfAsync(string month, string year, string btNo)
        {
            Console.WriteLine(
                $"SSQ Cursor Print → BTNo: {btNo}, Month: {month}, Year: {year}"
            );

            var client = _httpClientFactory.CreateClient();
            client.DefaultRequestHeaders.Accept
                  .Add(new MediaTypeWithQualityHeaderValue("application/pdf"));

            var url =
                $"http://172.20.228.2:81/api/SSQCursorMaintenance/GetMBill" +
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
            {
                return BadRequest("Received empty PDF data.");
            }

            Response.Headers["Content-Disposition"] =
                $"attachment; filename=MaintenanceBill_{btNo}.pdf";

            return File(pdfData, "application/pdf");
        }

        /// <summary>
        /// RDLC report API: http://172.20.228.2:88/api/MaintenanceBill/GetSingleMBill
        /// </summary>
        private async Task<IActionResult> FetchSingleMBillRdlcPdfAsync(string month, string year, string btNo)
        {
            Console.WriteLine(
                $"RDLC GetSingleMBill → BTNo: {btNo}, Month: {month}, Year: {year}"
            );

            var client = _httpClientFactory.CreateClient();
            client.DefaultRequestHeaders.Accept
                  .Add(new MediaTypeWithQualityHeaderValue("application/pdf"));

            var url =
                $"http://172.20.228.2:88/api/MaintenanceBill/GetSingleMBill" +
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
                $"attachment; filename=MaintenanceBill_RDLC_{btNo}.pdf";

            return File(pdfData, "application/pdf");
        }







        public IActionResult SearchBill(string? month, string? year, string? BtNo, string? project, string? block)
        {
            ViewBag.SelectedMonth = month;
            ViewBag.SelectedYear = year;
            ViewBag.SelectedBtNo = BtNo;
            ViewBag.SelectedProject = project;
            ViewBag.SelectedBlock = block;

            var projects = _dbContext.CustomersMaintenance
                .Where(p => !string.IsNullOrWhiteSpace(p.Project))
                .Select(p => p.Project!.Trim())
                .Distinct()
                .OrderBy(p => p)
                .ToList();
            ViewBag.Projects = projects;

            if (!string.IsNullOrWhiteSpace(project))
            {
                var trimProj = project.Trim();
                ViewBag.Blocks = _dbContext.CustomersMaintenance
                    .Where(c => c.Project != null && c.Project.Trim() == trimProj && !string.IsNullOrWhiteSpace(c.Block))
                    .Select(c => c.Block!.Trim())
                    .Distinct()
                    .OrderBy(b => b)
                    .ToList();
            }
            else
            {
                ViewBag.Blocks = new List<string>();
            }

            // If nothing is provided
            if (string.IsNullOrEmpty(BtNo) && string.IsNullOrEmpty(month) && string.IsNullOrEmpty(year) && string.IsNullOrWhiteSpace(project))
            {
                return View("SearchBill");
            }

            var query = from bill in _dbContext.MaintenanceBills
                        join customer in _dbContext.CustomersMaintenance
                            on bill.Btno equals customer.BTNo into customerJoin
                        from customer in customerJoin.DefaultIfEmpty()
                        select new MaintenanceBillDTO
                        {
                            Uid = bill.Uid,
                            CustomerNo = bill.CustomerNo ?? (customer != null ? customer.CustomerNo : ""),
                            Btno = bill.Btno,
                            CustomerName = bill.CustomerName ?? (customer != null ? customer.CustomerName : ""),
                            Cnicno = customer != null ? customer.CNICNo : "",
                            FatherName = customer != null ? customer.FatherName : "",
                            InstalledOn = customer != null ? customer.InstalledOn : "",
                            MobileNo = customer != null ? customer.MobileNo : "",
                            TelephoneNo = customer != null ? customer.TelephoneNo : "",
                            Ntnnumber = customer != null ? customer.NTNNumber : "",
                            City = customer != null ? customer.City : "",
                            Project = customer != null ? customer.Project : "",
                            SubProject = customer != null ? customer.SubProject : "",
                            TariffName = customer != null ? customer.TariffName : "",
                            BankNo = customer != null ? customer.BankNo : "",
                            BtnoMaintenance = customer != null ? customer.BTNoMaintenance : "",
                            Category = customer != null ? customer.Category : "",
                            Block = customer != null ? customer.Block : "",
                            PlotType = customer != null ? customer.PlotStatus : "",
                            Size = customer != null ? customer.Size : "",
                            Sector = customer != null ? customer.Sector : "",
                            PloNo = customer != null ? customer.PloNo : "",
                            BillStatusMaint = customer != null ? customer.BillStatusMaint : "",
                            BillStatus = customer != null ? customer.BillStatus : "",
                            GenStatus = MaintenanceBillDuplicateChecker.TryGetGenStatusFromBillHistory(bill.History)
                                ?? (customer != null ? customer.BillGenerationStatus : ""),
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
                            BillAmountAfterDueDate = bill.BillAmountAfterDueDate,
                            MaintCharges = bill.MaintCharges,
                            Arrears = bill.Arrears
                        };

            // Apply filters based on inputs
            if (!string.IsNullOrEmpty(BtNo))
            {
                var trimmedBtNo = BtNo.Trim();
                query = query.Where(b => b.Btno == trimmedBtNo);

                if (!string.IsNullOrEmpty(month) && !string.IsNullOrEmpty(year))
                {
                    query = query.Where(b => b.BillingMonth == month && b.BillingYear == year);
                }
            }
            else if (!string.IsNullOrEmpty(month) && !string.IsNullOrEmpty(year))
            {
                // BtNo is empty, filter by month/year only
                query = query.Where(b => b.BillingMonth == month && b.BillingYear == year);
            }

            if (!string.IsNullOrWhiteSpace(project))
            {
                var trimProj = project.Trim();
                query = query.Where(b => b.Project.Trim() == trimProj);
            }

            if (!string.IsNullOrWhiteSpace(block))
            {
                var trimBlock = block.Trim();
                query = query.Where(b => b.Block != null && b.Block.Trim() == trimBlock);
            }

            var billsList = query.ToList()
                .OrderBy(b => b.Btno ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ToList();

            ViewBag.SearchResultCount = billsList.Count;

            if (!billsList.Any())
            {
                ViewBag.ErrorMessage = "No bills found for the provided criteria.";
            }

            // Pass full result set so block/category counts match SearchResultCount (was capped at 5000).
            var pageSize = billsList.Count == 0 ? 1 : billsList.Count;
            var pagedBills = billsList.ToPagedList(1, pageSize);
            return View("SearchBill", pagedBills);
        }

        [HttpGet]
        public IActionResult Operations(string? month, string? year, string? btno)
        {
            var model = new MaintenanceOperationsViewModel
            {
                BillingMonth = month,
                BillingYear = year,
                Btno = btno
            };

            if (!string.IsNullOrEmpty(btno) && !string.IsNullOrEmpty(month) && !string.IsNullOrEmpty(year))
            {
                var bill = _dbContext.MaintenanceBills
                    .FirstOrDefault(b => b.Btno == btno.Trim() && b.BillingMonth == month && b.BillingYear == year);

                if (bill != null)
                {
                    model.Bill = bill;
                    model.Customer = _dbContext.CustomersMaintenance
                        .FirstOrDefault(c => c.BTNo == btno.Trim());
                }
                else
                {
                    model.ErrorMessage = "No Bill Found";
                }
            }

            return View(model);
        }

        [HttpPost]
        public IActionResult UpdatePaymentStatus(int billUid, string status)
        {
            var bill = _dbContext.MaintenanceBills.Find(billUid);
            if (bill != null)
            {
                bill.PaymentStatus = status;
                bill.LastUpdated = DateTime.Now;
                _dbContext.SaveChanges();
                TempData["SuccessMessage"] = "Payment status updated successfully";

                return RedirectToAction("Operations", new
                {
                    month = bill.BillingMonth,
                    year = bill.BillingYear,
                    btno = bill.Btno
                });
            }

            TempData["ErrorMessage"] = "Bill not found for update";
            return RedirectToAction("Operations");
        }

        private const int AllMBillsPageSize = 50;

        /// <summary>All bills grid — data from dbo.MaintenanceBills only.</summary>
        [HttpGet]
        public IActionResult MBills(
            string? selectedProject,
            string? selectedBlock,
            string? selectedMonth,
            string? selectedYear,
            string? btNoSearch,
            int? page)
        {
            return BuildAllBillsPage(
                useComparisonTable: false,
                viewName: "MBills",
                selectedProject,
                selectedBlock,
                selectedMonth,
                selectedYear,
                btNoSearch,
                page);
        }

        /// <summary>Comparison bills grid — data from dbo.MBill_Comparison only.</summary>
        [HttpGet]
        public IActionResult MBillsComparison(
            string? selectedProject,
            string? selectedBlock,
            string? selectedMonth,
            string? selectedYear,
            string? btNoSearch,
            int? page)
        {
            return BuildAllBillsPage(
                useComparisonTable: true,
                viewName: "MBillsComparison",
                selectedProject,
                selectedBlock,
                selectedMonth,
                selectedYear,
                btNoSearch,
                page);
        }

        /// <summary>
        /// Remove all whitespace from the Search by BTNo field while keeping comma/semicolon/newline separators.
        /// </summary>
        private static string? NormalizeGenerateBillBtNoSearch(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            // Keep separators; strip spaces/tabs inside each BTNo token.
            var cleaned = string.Join(",",
                raw.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(RemoveAllWhitespace)
                    .Where(s => s.Length > 0));

            return string.IsNullOrEmpty(cleaned) ? null : cleaned;
        }

        private static string RemoveAllWhitespace(string value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;

            return new string(value.Where(c => !char.IsWhiteSpace(c)).ToArray());
        }

        /// <summary>
        /// Split GenerateBill BTNo search into distinct values (comma, semicolon, newline).
        /// Spaces inside a BTNo are removed (e.g. "BTL - 15131" → "BTL-15131").
        /// </summary>
        private static List<string> ParseGenerateBillBtNos(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return new List<string>();

            return raw
                .Split(new[] { ',', ';', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(RemoveAllWhitespace)
                .Where(s => s.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        // GET: MaintenanceNew/PrintViewComparison/5 — MBill_Comparison row, table layout like EBillU/PrintView
        [HttpGet]
        public IActionResult PrintViewComparison(int id)
        {
            if (HttpContext.Session.GetString("UserName") == null)
            {
                return RedirectToAction("Index", "Login");
            }

            var bill = _dbContext.MBillComparisons.AsNoTracking().FirstOrDefault(x => x.Uid == id);
            if (bill == null)
            {
                return NotFound();
            }

            LoadCustomerPlotFieldsForBill(bill.Btno);
            return View(bill);
        }

        /// <summary>
        /// Hard-delete current MBill_Comparison bill from PrintViewComparison.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteComparisonBill(int id)
        {
            if (HttpContext.Session.GetString("UserName") == null)
            {
                return RedirectToAction("Index", "Login");
            }

            var bill = await _dbContext.MBillComparisons.FirstOrDefaultAsync(x => x.Uid == id);
            if (bill == null)
            {
                TempData["ErrorMessage"] = "Bill was not found or already deleted.";
                return RedirectToAction(nameof(MBillsComparison));
            }

            var btNo = bill.Btno;
            var month = bill.BillingMonth;
            var year = bill.BillingYear;
            var invoiceNo = bill.InvoiceNo;

            _dbContext.MBillComparisons.Remove(bill);
            await _dbContext.SaveChangesAsync();

            TempData["SuccessMessage"] =
                $"Deleted bill UID {id}" +
                (string.IsNullOrWhiteSpace(btNo) ? "" : $" (BTNo {btNo})") +
                (string.IsNullOrWhiteSpace(invoiceNo) ? "" : $", Invoice {invoiceNo}") +
                (string.IsNullOrWhiteSpace(month) && string.IsNullOrWhiteSpace(year)
                    ? "."
                    : $" for {month} {year}.");

            return RedirectToAction(nameof(MBillsComparison));
        }

        /// <summary>
        /// Loads PlotNo / Size / PlotType / Sector / Project / Block from CustomersMaintenance for bill detail pages.
        /// </summary>
        private void LoadCustomerPlotFieldsForBill(string? btNo)
        {
            ViewBag.PlotNo = null;
            ViewBag.Size = null;
            ViewBag.PlotType = null;
            ViewBag.Sector = null;
            ViewBag.Project = null;
            ViewBag.Block = null;

            if (string.IsNullOrWhiteSpace(btNo))
                return;

            var key = btNo.Trim();
            var customer = _dbContext.CustomersMaintenance
                .AsNoTracking()
                .Where(c =>
                    (c.BTNo != null && c.BTNo == key) ||
                    (c.BTNoMaintenance != null && c.BTNoMaintenance == key))
                .Select(c => new { c.PloNo, c.Size, c.PlotStatus, c.Sector, c.Project, c.Block })
                .FirstOrDefault();

            if (customer == null)
                return;

            ViewBag.PlotNo = customer.PloNo;
            ViewBag.Size = customer.Size;
            ViewBag.PlotType = customer.PlotStatus;
            ViewBag.Sector = customer.Sector;
            ViewBag.Project = customer.Project;
            ViewBag.Block = customer.Block;
        }

        /// <summary>
        /// Backfills MaintenanceBill.FineDept from Fine.Department when the bill field is empty
        /// but matching Maintenance fine row(s) exist for the same BT / month / year.
        /// </summary>
        private void EnsureFineDeptFromFines(MaintenanceBill bill)
        {
            if (bill == null || !string.IsNullOrWhiteSpace(bill.FineDept))
                return;

            var fineDept = ResolveFineDeptFromFines(bill.Btno, bill.BillingMonth, bill.BillingYear);
            if (string.IsNullOrWhiteSpace(fineDept))
                return;

            bill.FineDept = fineDept;
            _dbContext.SaveChanges();
        }

        private string? ResolveFineDeptFromFines(string? btNo, string? billingMonth, string? billingYear)
        {
            if (string.IsNullOrWhiteSpace(btNo) ||
                string.IsNullOrWhiteSpace(billingMonth) ||
                string.IsNullOrWhiteSpace(billingYear))
                return null;

            var btKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { btNo.Trim() };
            var key = btNo.Trim();
            var customer = _dbContext.CustomersMaintenance
                .AsNoTracking()
                .Where(c =>
                    (c.BTNo != null && c.BTNo == key) ||
                    (c.BTNoMaintenance != null && c.BTNoMaintenance == key))
                .Select(c => new { c.BTNo, c.BTNoMaintenance })
                .FirstOrDefault();
            if (customer != null)
            {
                if (!string.IsNullOrWhiteSpace(customer.BTNo))
                    btKeys.Add(customer.BTNo.Trim());
                if (!string.IsNullOrWhiteSpace(customer.BTNoMaintenance))
                    btKeys.Add(customer.BTNoMaintenance.Trim());
            }

            var monthSet = MaintenanceBillDuplicateChecker.MonthVariants(billingMonth)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var yearInts = MaintenanceBillDuplicateChecker.YearVariants(billingYear)
                .Select(y => int.TryParse(y, out var yi) ? (int?)yi : null)
                .Where(y => y.HasValue)
                .Select(y => y!.Value)
                .Distinct()
                .ToList();

            if (btKeys.Count == 0 || monthSet.Count == 0 || yearInts.Count == 0)
                return null;

            var btKeyArray = btKeys.ToArray();
            var candidates = _dbContext.Fine
                .AsNoTracking()
                .Where(f =>
                    f.BTNo != null
                    && btKeyArray.Contains(f.BTNo)
                    && yearInts.Contains(f.FineYear)
                    && f.FineService != null
                    && f.FineService.ToLower() == "maintenance")
                .Select(f => new { f.FineMonth, f.Department })
                .ToList();

            var departments = candidates
                .Where(f =>
                    !string.IsNullOrWhiteSpace(f.FineMonth)
                    && monthSet.Contains(f.FineMonth.Trim())
                    && !string.IsNullOrWhiteSpace(f.Department))
                .Select(f => f.Department!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (departments.Count == 0)
                return null;

            var joined = string.Join(", ", departments);
            return joined.Length <= 100 ? joined : joined[..100];
        }

        /// <summary>
        /// Correction 1: September 2026 Unpaid bills with Arrears credit covering MaintCharges + TaxAmount.
        /// Sets AdvanceAmount, resets AmountInDue/Surcharge/AfterDue, marks Paid, clears Arrears.
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> Correction1()
        {
            if (HttpContext.Session.GetString("UserName") == null)
            {
                return RedirectToAction("Index", "Login");
            }

            const string sql = @"
UPDATE dbo.MaintenanceBills
SET
    AdvanceAmount = ABS(Arrears)
        - (ISNULL(MaintCharges, 0) + ISNULL(TaxAmount, 0)),

    BillAmountInDueDate =
        ISNULL(MaintCharges, 0) + ISNULL(TaxAmount, 0),

    BillSurcharge = ROUND(
        (ISNULL(MaintCharges, 0) + ISNULL(TaxAmount, 0)) * 0.10, 0
    ),

    BillAmountAfterDueDate =
        (ISNULL(MaintCharges, 0) + ISNULL(TaxAmount, 0))
        + ROUND(
            (ISNULL(MaintCharges, 0) + ISNULL(TaxAmount, 0)) * 0.10, 0
        ),

    PaymentStatus = 'Paid',

    Arrears = 0

WHERE BillingMonth = 'September'
  AND BillingYear = '2026'
  AND PaymentStatus = 'Unpaid'
  AND Arrears < 0
  AND ABS(Arrears) >=
      (ISNULL(MaintCharges, 0) + ISNULL(TaxAmount, 0));";

            var rowsAffected = await _dbContext.Database.ExecuteSqlRawAsync(sql);
            TempData["SuccessMessage"] =
                $"Correction 1 completed. Updated {rowsAffected} MaintenanceBills record(s) for September 2026.";

            return RedirectToAction(nameof(Index));
        }

        /// <summary>
        /// Correction 2: September 2026 Partially Paid bills with Arrears credit covering MaintCharges + TaxAmount.
        /// Sets AdvanceAmount from ABS(Arrears)+PaidAmount, resets due amounts, marks Paid, clears Arrears.
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> Correction2()
        {
            if (HttpContext.Session.GetString("UserName") == null)
            {
                return RedirectToAction("Index", "Login");
            }

            const string sql = @"
UPDATE dbo.MaintenanceBills
SET
    AdvanceAmount = ABS(Arrears) + PaidAmount
        - (ISNULL(MaintCharges, 0) + ISNULL(TaxAmount, 0)),

    BillAmountInDueDate =
        ISNULL(MaintCharges, 0) + ISNULL(TaxAmount, 0),

    BillSurcharge = ROUND(
        (ISNULL(MaintCharges, 0) + ISNULL(TaxAmount, 0)) * 0.10, 0
    ),

    BillAmountAfterDueDate =
        (ISNULL(MaintCharges, 0) + ISNULL(TaxAmount, 0))
        + ROUND(
            (ISNULL(MaintCharges, 0) + ISNULL(TaxAmount, 0)) * 0.10, 0
        ),

    PaymentStatus = 'Paid',
    PaidAmount = ISNULL(MaintCharges, 0) + ISNULL(TaxAmount, 0),

    Arrears = 0

WHERE BillingMonth = 'September'
  AND BillingYear = '2026'
  AND PaymentStatus = 'Partially Paid'
  AND Arrears < 0
  AND ABS(Arrears) >=
      (ISNULL(MaintCharges, 0) + ISNULL(TaxAmount, 0));";

            var rowsAffected = await _dbContext.Database.ExecuteSqlRawAsync(sql);
            TempData["SuccessMessage"] =
                $"Correction 2 completed. Updated {rowsAffected} MaintenanceBills record(s) for September 2026.";

            return RedirectToAction(nameof(Index));
        }

        /// <summary>
        /// Correction 3: September 2026 Partially Paid bills where PaidAmount &gt; BillAmountInDueDate.
        /// Sets AdvanceAmount = PaidAmount - BillAmountInDueDate and marks Paid.
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> Correction3()
        {
            if (HttpContext.Session.GetString("UserName") == null)
            {
                return RedirectToAction("Index", "Login");
            }

            const string sql = @"
UPDATE dbo.MaintenanceBills
SET
    AdvanceAmount = PaidAmount - BillAmountInDueDate,
    PaymentStatus = 'Paid'
WHERE PaymentStatus = 'Partially Paid'
  AND PaidAmount > BillAmountInDueDate
  AND BillAmountInDueDate > 0
  AND BillingMonth = 'September'
  AND BillingYear = '2026';";

            var rowsAffected = await _dbContext.Database.ExecuteSqlRawAsync(sql);
            TempData["SuccessMessage"] =
                $"Correction 3 completed. Updated {rowsAffected} MaintenanceBills record(s) for September 2026.";

            return RedirectToAction(nameof(Index));
        }

        private IActionResult BuildAllBillsPage(
            bool useComparisonTable,
            string viewName,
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

            var projects = _dbContext.CustomersMaintenance
                .AsNoTracking()
                .Where(c => c.Project != null && c.Project != "")
                .Select(c => c.Project)
                .Distinct()
                .OrderBy(p => p)
                .ToList();

            var months = new List<string>
            {
                "January", "February", "March", "April", "May", "June",
                "July", "August", "September", "October", "November", "December"
            };

            // Year list must come from the same source table as the grid rows.
            List<string> years = useComparisonTable
                ? _dbContext.MBillComparisons.AsNoTracking()
                    .Where(b => b.BillingYear != null && b.BillingYear != "")
                    .Select(b => b.BillingYear!)
                    .Distinct()
                    .OrderByDescending(y => y)
                    .ToList()
                : _dbContext.MaintenanceBills.AsNoTracking()
                    .Where(b => b.BillingYear != null && b.BillingYear != "")
                    .Select(b => b.BillingYear!)
                    .Distinct()
                    .OrderByDescending(y => y)
                    .ToList();

            if (!years.Any())
            {
                years = Enumerable.Range(DateTime.Now.Year - 5, 8)
                    .Select(y => y.ToString())
                    .Reverse()
                    .ToList();
            }

            List<string> blocks = new();
            if (!string.IsNullOrEmpty(selectedProject))
            {
                blocks = _dbContext.CustomersMaintenance
                    .AsNoTracking()
                    .Where(c => c.Project == selectedProject && c.Block != null && c.Block != "")
                    .Select(c => c.Block)
                    .Distinct()
                    .OrderBy(b => b)
                    .ToList();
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
            ViewBag.FromComparison = useComparisonTable;
            ViewBag.SourceTable = useComparisonTable ? "MBill_Comparison" : "MaintenanceBills";

            var hasBtNo = !string.IsNullOrEmpty(btNoSearch);
            var hasProject = !string.IsNullOrEmpty(selectedProject);
            var hasMonth = !string.IsNullOrEmpty(selectedMonth);
            var hasYear = !string.IsNullOrEmpty(selectedYear);
            var hasBlock = !string.IsNullOrEmpty(selectedBlock);

            // Empty first load
            if (!hasProject && !hasMonth && !hasYear && !hasBlock && !hasBtNo)
            {
                return View(viewName, new StaticPagedList<MaintenanceBillListDto>(
                    Array.Empty<MaintenanceBillListDto>(), 1, AllMBillsPageSize, 0));
            }

            // BTNo-only search: ignore Project / Block / Month / Year
            // Otherwise Project + Month + Year are required
            if (!hasBtNo && (!hasProject || !hasMonth || !hasYear))
            {
                ViewBag.ErrorMessage = "Select Project, Month and Year to search, or enter BTNo / House No / Plot No alone.";
                return View(viewName, new StaticPagedList<MaintenanceBillListDto>(
                    Array.Empty<MaintenanceBillListDto>(), 1, AllMBillsPageSize, 0));
            }

            IQueryable<MaintenanceBillListDto> query = useComparisonTable
                ? QueryMBillComparisonRows(btNoSearch, selectedProject, selectedBlock, hasBtNo, hasBlock)
                : QueryMaintenanceBillsRows(btNoSearch, selectedProject, selectedBlock, hasBtNo, hasBlock);

            // Month / Year from dropdowns (project search path only — not BTNo-only search)
            if (!hasBtNo)
            {
                var monthVariants = MaintenanceBillDuplicateChecker.MonthVariants(selectedMonth).ToList();
                var yearVariants = MaintenanceBillDuplicateChecker.YearVariants(selectedYear).ToList();
                query = query.Where(r =>
                    r.BillingMonth != null && monthVariants.Contains(r.BillingMonth) &&
                    r.BillingYear != null && yearVariants.Contains(r.BillingYear));
            }

            int pageNumber = page ?? 1;
            if (pageNumber < 1) pageNumber = 1;

            // BTNo search: latest billing period first (year → calendar month → newest Uid).
            // Project/month/year search: keep BTNo order within that period.
            IOrderedQueryable<MaintenanceBillListDto> ordered = hasBtNo
                ? query
                    .OrderByDescending(r => r.BillingYear)
                    .ThenByDescending(r =>
                        r.BillingMonth == "January" ? 1 :
                        r.BillingMonth == "February" ? 2 :
                        r.BillingMonth == "March" ? 3 :
                        r.BillingMonth == "April" ? 4 :
                        r.BillingMonth == "May" ? 5 :
                        r.BillingMonth == "June" ? 6 :
                        r.BillingMonth == "July" ? 7 :
                        r.BillingMonth == "August" ? 8 :
                        r.BillingMonth == "September" ? 9 :
                        r.BillingMonth == "October" ? 10 :
                        r.BillingMonth == "November" ? 11 :
                        r.BillingMonth == "December" ? 12 : 0)
                    .ThenByDescending(r => r.Uid)
                : query
                    .OrderBy(r => r.Btno)
                    .ThenByDescending(r => r.Uid);

            var paged = ordered.ToPagedList(pageNumber, AllMBillsPageSize);

            return View(viewName, paged);
        }

        /// <summary>Grid rows from dbo.MaintenanceBills only.</summary>
        private IQueryable<MaintenanceBillListDto> QueryMaintenanceBillsRows(
            string? btNoSearch,
            string? selectedProject,
            string? selectedBlock,
            bool hasBtNo,
            bool hasBlock)
        {
            if (hasBtNo)
            {
                var matchingBtNos = ResolveSearchBtNos(btNoSearch!);

                return
                    from b in _dbContext.MaintenanceBills.AsNoTracking()
                    where b.Btno != null && matchingBtNos.Contains(b.Btno)
                    select new MaintenanceBillListDto
                    {
                        Uid = b.Uid,
                        Btno = b.Btno,
                        HouseNo = _dbContext.CustomersMaintenance.AsNoTracking()
                            .Where(c => c.BTNo == b.Btno || c.BTNoMaintenance == b.Btno)
                            .Select(c => c.PloNo)
                            .FirstOrDefault(),
                        CustomerName = b.CustomerName,
                        Project = selectedProject,
                        Block = selectedBlock,
                        BillingMonth = b.BillingMonth,
                        BillingYear = b.BillingYear,
                        BillAmountInDueDate = b.BillAmountInDueDate,
                        BillAmountAfterDueDate = b.BillAmountAfterDueDate,
                        Arrears = b.Arrears,
                        PaidAmount = b.PaidAmount,
                        MaintCharges = b.MaintCharges,
                        PaymentStatus = b.PaymentStatus
                    };
            }

            var projectBtNos = ResolveProjectBtNos(selectedProject!, selectedBlock, hasBlock);

            return
                from b in _dbContext.MaintenanceBills.AsNoTracking()
                where b.Btno != null && projectBtNos.Contains(b.Btno)
                select new MaintenanceBillListDto
                {
                    Uid = b.Uid,
                    Btno = b.Btno,
                    HouseNo = _dbContext.CustomersMaintenance.AsNoTracking()
                        .Where(c => c.BTNo == b.Btno || c.BTNoMaintenance == b.Btno)
                        .Select(c => c.PloNo)
                        .FirstOrDefault(),
                    CustomerName = b.CustomerName,
                    Project = selectedProject,
                    Block = selectedBlock,
                    BillingMonth = b.BillingMonth,
                    BillingYear = b.BillingYear,
                    BillAmountInDueDate = b.BillAmountInDueDate,
                    BillAmountAfterDueDate = b.BillAmountAfterDueDate,
                    Arrears = b.Arrears,
                    PaidAmount = b.PaidAmount,
                    MaintCharges = b.MaintCharges,
                    PaymentStatus = b.PaymentStatus
                };
        }

        /// <summary>Grid rows from dbo.MBill_Comparison only.</summary>
        private IQueryable<MaintenanceBillListDto> QueryMBillComparisonRows(
            string? btNoSearch,
            string? selectedProject,
            string? selectedBlock,
            bool hasBtNo,
            bool hasBlock)
        {
            if (hasBtNo)
            {
                var matchingBtNos = ResolveSearchBtNos(btNoSearch!);

                return
                    from b in _dbContext.MBillComparisons.AsNoTracking()
                    where b.Btno != null && matchingBtNos.Contains(b.Btno)
                    select new MaintenanceBillListDto
                    {
                        Uid = b.Uid,
                        Btno = b.Btno,
                        HouseNo = _dbContext.CustomersMaintenance.AsNoTracking()
                            .Where(c => c.BTNo == b.Btno || c.BTNoMaintenance == b.Btno)
                            .Select(c => c.PloNo)
                            .FirstOrDefault(),
                        CustomerName = b.CustomerName,
                        Project = selectedProject,
                        Block = selectedBlock,
                        BillingMonth = b.BillingMonth,
                        BillingYear = b.BillingYear,
                        BillAmountInDueDate = b.BillAmountInDueDate,
                        BillAmountAfterDueDate = b.BillAmountAfterDueDate,
                        Arrears = b.Arrears,
                        PaidAmount = b.PaidAmount,
                        MaintCharges = b.MaintCharges,
                        PaymentStatus = b.PaymentStatus
                    };
            }

            var projectBtNos = ResolveProjectBtNos(selectedProject!, selectedBlock, hasBlock);

            return
                from b in _dbContext.MBillComparisons.AsNoTracking()
                where b.Btno != null && projectBtNos.Contains(b.Btno)
                select new MaintenanceBillListDto
                {
                    Uid = b.Uid,
                    Btno = b.Btno,
                    HouseNo = _dbContext.CustomersMaintenance.AsNoTracking()
                        .Where(c => c.BTNo == b.Btno || c.BTNoMaintenance == b.Btno)
                        .Select(c => c.PloNo)
                        .FirstOrDefault(),
                    CustomerName = b.CustomerName,
                    Project = selectedProject,
                    Block = selectedBlock,
                    BillingMonth = b.BillingMonth,
                    BillingYear = b.BillingYear,
                    BillAmountInDueDate = b.BillAmountInDueDate,
                    BillAmountAfterDueDate = b.BillAmountAfterDueDate,
                    Arrears = b.Arrears,
                    PaidAmount = b.PaidAmount,
                    MaintCharges = b.MaintCharges,
                    PaymentStatus = b.PaymentStatus
                };
        }

        private IQueryable<string> ResolveProjectBtNos(string selectedProject, string? selectedBlock, bool hasBlock)
        {
            var customerQuery = _dbContext.CustomersMaintenance.AsNoTracking()
                .Where(c => c.Project == selectedProject);

            if (hasBlock)
            {
                customerQuery = customerQuery.Where(c => c.Block == selectedBlock);
            }

            return customerQuery
                .Select(c => c.BTNo)
                .Where(b => b != null && b != "")
                .Concat(
                    customerQuery
                        .Select(c => c.BTNoMaintenance)
                        .Where(b => b != null && b != ""))
                .Select(b => b!)
                .Distinct();
        }

        /// <summary>
        /// Resolve bill BTNos for free-text search by BTNo, House No, or Plot No (CustomersMaintenance.PloNo).
        /// </summary>
        private IQueryable<string> ResolveSearchBtNos(string searchTerm)
        {
            var term = searchTerm.Trim();

            var matchedCustomers = _dbContext.CustomersMaintenance.AsNoTracking()
                .Where(c =>
                    (c.BTNo != null && c.BTNo.Contains(term)) ||
                    (c.BTNoMaintenance != null && c.BTNoMaintenance.Contains(term)) ||
                    (c.PloNo != null && c.PloNo.Contains(term)));

            return matchedCustomers
                .Select(c => c.BTNo)
                .Where(b => b != null && b != "")
                .Concat(
                    matchedCustomers
                        .Select(c => c.BTNoMaintenance)
                        .Where(b => b != null && b != ""))
                .Concat(
                    _dbContext.MaintenanceBills.AsNoTracking()
                        .Where(b => b.Btno != null && b.Btno.Contains(term))
                        .Select(b => b.Btno!))
                .Concat(
                    _dbContext.MBillComparisons.AsNoTracking()
                        .Where(b => b.Btno != null && b.Btno.Contains(term))
                        .Select(b => b.Btno!))
                .Select(b => b!)
                .Distinct();
        }
    }
}