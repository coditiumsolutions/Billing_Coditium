using BMSBT.DTO;
using BMSBT.Models;
using BMSBT.Services;
using BMSBT.ViewModels;
using Microsoft.AspNetCore.Mvc;
using X.PagedList;
using X.PagedList.Extensions;

namespace BMSBT.Controllers
{
    public class SGCustomersController : Controller
    {
        private readonly BmsbtContext _dbContext;
        private static readonly int[] GenerateBillPageSizes = { 50, 100, 150, 200 };
        private const int DefaultGenerateBillPageSize = 50;

        public SGCustomersController(BmsbtContext context)
        {
            _dbContext = context;
        }

        public IActionResult Index()
        {
            return View();
        }


        public IActionResult GroupedBySubProjectAndSector()
        {
            var groupedData = _dbContext.CustomersDetails
                .GroupBy(c => new { c.Block, c.Sector })
                .Select(g => new GroupedCustomersViewModel
                {
                    SubProject = g.Key.Block,
                    Sector = g.Key.Sector,
                    Customers = g.ToList()
                }).ToList();

            return View(groupedData);
        }


        public IActionResult CategorizedBySubProject()
        {
            var groupedData = _dbContext.CustomersDetails
                .Where(c => c.BillGenerationStatus == null || c.BillGenerationStatus == "Not Generated") // Filter here
                .GroupBy(c => c.SubProject)
                .Select(g => new SubProjectCustomersViewModel
                {
                    SubProject = g.Key,
                    Customers = g.ToList()
                }).ToList();

            return View(groupedData);
        }


        public IActionResult CategorizedBySector()
        {
            var groupedData = _dbContext.CustomersDetails
                .Where(c => c.BillGenerationStatus == null || c.BillGenerationStatus == "Not Generated")
                .GroupBy(c => c.Sector)
                .Select(g => new SectorCustomersViewModel
                {
                    Sector = g.Key,
                    Customers = g.ToList()
                })
                .ToList();

            return View(groupedData);
        }




        public IActionResult CategorizedBySectorByProject(string selectedProject)
        {
            // Dropdown projects
            var projects = _dbContext.CustomersDetails
                .Select(p => p.Project)
                .Distinct()
                .ToList();

            // Start with empty result
            var filteredData = new List<SectorCustomersViewModel>();


            // Only load if project is selected
            if (!string.IsNullOrEmpty(selectedProject))
            {
                filteredData = _dbContext.CustomersDetails
                    .Where(c =>
                        (c.BillGenerationStatus == null || c.BillGenerationStatus == "Not Generated") &&
                        c.Project == selectedProject)
                    .GroupBy(c => c.Sector)
                    .Select(g => new SectorCustomersViewModel
                    {
                        Sector = g.Key,
                        Customers = g.ToList()
                    })
                    .ToList();
            }

            ViewBag.Projects = projects;
            ViewBag.SelectedProject = selectedProject;

            return View(filteredData);

        }


        public IActionResult ViewCustomer(int id)
        {
            var customer = _dbContext.CustomersDetails.FirstOrDefault(c => c.Uid == id);
            if (customer == null)
                return NotFound();

            return View(customer); // You’ll create this View next
        }





        public IActionResult GenerateBill(
            string selectedProject,
            string selectedBlock,
            string selectedStatus,
            string btNoSearch,
            int? page,
            int? pageSize)
        {
            // Multi BTNo: comma / semicolon / newline separated (same as GenerateBillMSearch)
            return BuildGenerateBillPage(
                selectedProject, selectedBlock, selectedStatus, btNoSearch, page, pageSize,
                isMultiBtSearch: true);
        }

        /// <summary>
        /// Same as GenerateBill, but Search by BTNo accepts multiple values
        /// (comma / semicolon / newline separated), e.g. BTK-10012, BTK-10013, BTK-10018.
        /// </summary>
        public IActionResult GenerateBillMSearch(
            string selectedProject,
            string selectedBlock,
            string selectedStatus,
            string btNoSearch,
            int? page,
            int? pageSize)
        {
            return BuildGenerateBillPage(
                selectedProject, selectedBlock, selectedStatus, btNoSearch, page, pageSize,
                isMultiBtSearch: true);
        }

        private IActionResult BuildGenerateBillPage(
            string selectedProject,
            string selectedBlock,
            string selectedStatus,
            string btNoSearch,
            int? page,
            int? pageSize,
            bool isMultiBtSearch)
        {
            string userName = HttpContext.Session.GetString("UserName");
            string? operatorId = HttpContext.Session.GetString("OperatorId");

            // Prefer OperatorsSetup by login name (not Users.EmployeeId / wrong OperatorId)
            var operatorSetup = OperatorSetupResolver.Resolve(_dbContext, userName, operatorId);

            string? billingMonth = operatorSetup?.BillingMonth?.Trim();
            string? billingYear = operatorSetup?.BillingYear?.Trim();
            ViewBag.OperatorName = operatorSetup?.OperatorName ?? userName;
            ViewBag.BillingMonth = billingMonth;
            ViewBag.BillingYear = billingYear;

            int resolvedPageSize = pageSize.HasValue && GenerateBillPageSizes.Contains(pageSize.Value)
                ? pageSize.Value
                : DefaultGenerateBillPageSize;

            // Keep session aligned so Generate Bill API uses the same period
            if (operatorSetup != null && !string.IsNullOrWhiteSpace(operatorSetup.OperatorID))
            {
                HttpContext.Session.SetString("OperatorId", operatorSetup.OperatorID);
                var detail = new Dictionary<string, string>
                {
                    { "OperatorId", operatorSetup.OperatorID ?? "" },
                    { "OperatorName", operatorSetup.OperatorName ?? "" },
                    { "BillingMonth", operatorSetup.BillingMonth ?? "" },
                    { "BillingYear", operatorSetup.BillingYear ?? "" }
                };
                HttpContext.Session.SetString("OperatorSetupDetail", System.Text.Json.JsonSerializer.Serialize(detail));
            }

            var projects = _dbContext.CustomersDetails
                .Where(p => p.Project != null && p.Project.Trim() != "")
                .Select(p => p.Project!.Trim())
                .Distinct()
                .OrderBy(p => p)
                .ToList();

            var blocks = new List<string>();
            if (!string.IsNullOrWhiteSpace(selectedProject))
            {
                var trimProject = selectedProject.Trim();
                blocks = _dbContext.CustomersDetails
                    .Where(c => c.Project != null
                                && c.Project.Trim() == trimProject
                                && c.Block != null
                                && c.Block.Trim() != "")
                    .Select(c => c.Block!.Trim())
                    .Distinct()
                    .OrderBy(b => b)
                    .ToList();
            }

            // Default status for bill generation screen
            if (string.IsNullOrWhiteSpace(selectedStatus))
            {
                selectedStatus = "Not Generated";
            }

            IPagedList<CustomersDetail> pagedCustomers =
                new StaticPagedList<CustomersDetail>(Array.Empty<CustomersDetail>(), 1, resolvedPageSize, 0);

            btNoSearch = string.IsNullOrWhiteSpace(btNoSearch) ? null : btNoSearch.Trim();
            selectedProject = string.IsNullOrWhiteSpace(selectedProject) ? null : selectedProject.Trim();
            selectedBlock = string.IsNullOrWhiteSpace(selectedBlock) ? null : selectedBlock.Trim();

            var multiBtTerms = isMultiBtSearch ? ParseMultiBtNos(btNoSearch) : new List<string>();
            bool hasBtNoSearch = isMultiBtSearch
                ? multiBtTerms.Count > 0
                : !string.IsNullOrEmpty(btNoSearch);
            bool hasProjectFilter = !string.IsNullOrEmpty(selectedProject);
            bool canApplyStatusFilter = !string.IsNullOrWhiteSpace(billingMonth)
                                        && !string.IsNullOrWhiteSpace(billingYear);

            // Search when BTNo is entered and/or Project is selected (other filters are optional)
            if (hasBtNoSearch || hasProjectFilter)
            {
                var query = _dbContext.CustomersDetails.AsQueryable();

                // Standard Generate Bill excludes Net Meter (handled under NetMeter Bills)
                query = query.Where(c =>
                    c.TariffType == null
                    || c.TariffType.Trim() != "Net Meter");

                if (hasProjectFilter)
                {
                    var trimProject = selectedProject!;
                    query = query.Where(c => c.Project != null && c.Project.Trim() == trimProject);
                }

                if (!string.IsNullOrEmpty(selectedBlock))
                {
                    var trimBlock = selectedBlock!;
                    query = query.Where(c => c.Block != null && c.Block.Trim() == trimBlock);
                }

                if (hasBtNoSearch)
                {
                    if (isMultiBtSearch)
                    {
                        // Exact match on trimmed BTNo for each entered value
                        query = query.Where(c => c.Btno != null && multiBtTerms.Contains(c.Btno.Trim()));
                    }
                    else
                    {
                        var term = btNoSearch!;
                        query = query.Where(c => c.Btno != null && c.Btno.Trim().Contains(term));
                    }
                }

                // Generation status: comparison bills for operator month/year (non–Net Meter)
                if (canApplyStatusFilter)
                {
                    var billedBtNos = _dbContext.EBillComparisons
                        .Where(b => b.BillingMonth == billingMonth
                                    && b.BillingYear == billingYear
                                    && b.Btno != null)
                        .Select(b => b.Btno!)
                        .Distinct();

                    if (string.Equals(selectedStatus, "Generated", StringComparison.OrdinalIgnoreCase))
                    {
                        query = query.Where(c => c.Btno != null && billedBtNos.Contains(c.Btno));
                    }
                    else if (string.Equals(selectedStatus, "Not Generated", StringComparison.OrdinalIgnoreCase))
                    {
                        query = query.Where(c => c.Btno == null || !billedBtNos.Contains(c.Btno));
                    }
                }

                int pageNumber = page ?? 1;
                pagedCustomers = query
                    .OrderBy(c => c.Block)
                    .ThenBy(c => c.Btno)
                    .ToPagedList(pageNumber, resolvedPageSize);
            }

            ViewBag.Projects = projects;
            ViewBag.Blocks = blocks;
            ViewBag.SelectedProject = selectedProject;
            ViewBag.SelectedBlock = selectedBlock;
            ViewBag.SelectedStatus = selectedStatus;
            ViewBag.BTNoSearch = btNoSearch;
            ViewBag.PageSize = resolvedPageSize;
            ViewBag.PageSizes = GenerateBillPageSizes;
            ViewBag.Statuses = new List<string> { "Not Generated", "Generated" };
            ViewBag.IsMultiBtSearch = isMultiBtSearch;
            ViewBag.MultiBtCount = multiBtTerms.Count;

            return View("GenerateBill", pagedCustomers);
        }

        /// <summary>
        /// Splits multi BTNo input on comma, semicolon, newline, or whitespace.
        /// </summary>
        private static List<string> ParseMultiBtNos(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return new List<string>();

            return raw
                .Split(new[] { ',', ';', '\n', '\r', '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.Trim())
                .Where(t => t.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// Customers with TariffType = Net Meter (NetMeter Bills module).
        /// </summary>
        public IActionResult CustomersNM(
            string selectedProject,
            string selectedBlock,
            string btNoSearch,
            int? page,
            int? pageSize)
        {
            int resolvedPageSize = pageSize.HasValue && GenerateBillPageSizes.Contains(pageSize.Value)
                ? pageSize.Value
                : DefaultGenerateBillPageSize;

            btNoSearch = string.IsNullOrWhiteSpace(btNoSearch) ? null : btNoSearch.Trim();
            selectedProject = string.IsNullOrWhiteSpace(selectedProject) ? null : selectedProject.Trim();
            selectedBlock = string.IsNullOrWhiteSpace(selectedBlock) ? null : selectedBlock.Trim();

            var projects = _dbContext.CustomersDetails
                .Where(c => c.TariffType != null
                            && c.TariffType.Trim() == "Net Meter"
                            && c.Project != null
                            && c.Project.Trim() != "")
                .Select(c => c.Project!.Trim())
                .Distinct()
                .OrderBy(p => p)
                .ToList();

            var blocks = new List<string>();
            if (!string.IsNullOrEmpty(selectedProject))
            {
                blocks = _dbContext.CustomersDetails
                    .Where(c => c.TariffType != null
                                && c.TariffType.Trim() == "Net Meter"
                                && c.Project != null
                                && c.Project.Trim() == selectedProject
                                && c.Block != null
                                && c.Block.Trim() != "")
                    .Select(c => c.Block!.Trim())
                    .Distinct()
                    .OrderBy(b => b)
                    .ToList();
            }

            IPagedList<CustomersDetail> pagedCustomers =
                new StaticPagedList<CustomersDetail>(Array.Empty<CustomersDetail>(), 1, resolvedPageSize, 0);

            bool hasBtNoSearch = !string.IsNullOrEmpty(btNoSearch);
            bool hasProjectFilter = !string.IsNullOrEmpty(selectedProject);

            if (hasBtNoSearch || hasProjectFilter)
            {
                var query = _dbContext.CustomersDetails
                    .Where(c => c.TariffType != null && c.TariffType.Trim() == "Net Meter");

                if (hasProjectFilter)
                {
                    query = query.Where(c => c.Project != null && c.Project.Trim() == selectedProject);
                }

                if (!string.IsNullOrEmpty(selectedBlock))
                {
                    query = query.Where(c => c.Block != null && c.Block.Trim() == selectedBlock);
                }

                if (hasBtNoSearch)
                {
                    var term = btNoSearch!;
                    query = query.Where(c => c.Btno != null && c.Btno.Trim().Contains(term));
                }

                int pageNumber = page ?? 1;
                pagedCustomers = query
                    .OrderBy(c => c.Block)
                    .ThenBy(c => c.Btno)
                    .ToPagedList(pageNumber, resolvedPageSize);
            }

            ViewBag.Projects = projects;
            ViewBag.Blocks = blocks;
            ViewBag.SelectedProject = selectedProject;
            ViewBag.SelectedBlock = selectedBlock;
            ViewBag.BTNoSearch = btNoSearch;
            ViewBag.PageSize = resolvedPageSize;
            ViewBag.PageSizes = GenerateBillPageSizes;

            return View(pagedCustomers);
        }

        [HttpGet]
        public JsonResult GetBlocksByProject(string project)
        {
            if (string.IsNullOrWhiteSpace(project))
            {
                return Json(new List<string>());
            }

            var trimProject = project.Trim();
            var blocks = _dbContext.CustomersDetails
                .Where(c => c.Project != null
                            && c.Project.Trim() == trimProject
                            && c.Block != null
                            && c.Block.Trim() != "")
                .Select(c => c.Block!.Trim())
                .Distinct()
                .OrderBy(b => b)
                .ToList();

            return Json(blocks);
        }

        [HttpGet]
        public JsonResult GetNetMeterBlocksByProject(string project)
        {
            if (string.IsNullOrWhiteSpace(project))
            {
                return Json(new List<string>());
            }

            var trimProject = project.Trim();
            var blocks = _dbContext.CustomersDetails
                .Where(c => c.TariffType != null
                            && c.TariffType.Trim() == "Net Meter"
                            && c.Project != null
                            && c.Project.Trim() == trimProject
                            && c.Block != null
                            && c.Block.Trim() != "")
                .Select(c => c.Block!.Trim())
                .Distinct()
                .OrderBy(b => b)
                .ToList();

            return Json(blocks);
        }




        public IActionResult ViewBillsByYear(string selectedYear, string selectedMonth)
        {
           var years = _dbContext.ElectricityBills
          .Where(b => b.BillingYear != null)
          .Select(b => b.BillingYear.Trim())
          .Distinct()
          .OrderByDescending(y => y)
          .ToList();

         var months = _dbContext.ElectricityBills
        .Where(b => b.BillingMonth != null)
        .Select(b => b.BillingMonth.Trim())
        .Distinct()
        .OrderBy(m => m)
        .ToList();

            var filteredData = new List<BillsViewModel>();



            // Load data only if both filters are selected
            if (!string.IsNullOrEmpty(selectedYear) && !string.IsNullOrEmpty(selectedMonth))
            {
                var query = _dbContext.ElectricityBills
                    .Where(b => b.BillingYear == selectedYear && b.BillingMonth == selectedMonth && b.Sector != null);

                filteredData = query
                    .GroupBy(b => b.Sector.Trim())
                    .Select(g => new BillsViewModel
                    {
                        Sector = g.Key,
                        Bills = g.ToList()
                    })
                    .OrderBy(g => g.Sector)
                    .ToList();
            }

            ViewBag.Years = years;
            ViewBag.Months = months;
            ViewBag.SelectedYear = selectedYear;
            ViewBag.SelectedMonth = selectedMonth;

            return View(filteredData);
        }





    }
}
