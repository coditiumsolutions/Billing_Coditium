using BMSBT.DTO;
using BMSBT.Models;
using BMSBT.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace BMSBT.Controllers;

/// <summary>
/// Lightweight API controller for inserting MaintenanceBills.
/// This is intentionally isolated from existing MaintenanceNew UI and controllers.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class MaintenanceBillInsertController : ControllerBase
{
    private readonly IMaintenanceBillInsertService _service;
    private readonly IMdBillingService _mdBillingService;
    private readonly BmsbtContext _dbContext;
    private readonly IAuditLogService _auditLogService;

    public MaintenanceBillInsertController(
        IMaintenanceBillInsertService service,
        IMdBillingService mdBillingService,
        BmsbtContext dbContext,
        IAuditLogService auditLogService)
    {
        _service = service;
        _mdBillingService = mdBillingService;
        _dbContext = dbContext;
        _auditLogService = auditLogService;
    }

    /// <summary>
    /// Creates a new MaintenanceBills record using default business rules.
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] MaintenanceBillCreateDto dto, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var result = await _service.CreateAsync(dto, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = result.Uid }, result);
    }

    /// <summary>
    /// Simple lookup endpoint mainly to satisfy CreatedAtAction.
    /// </summary>
    [HttpGet("{id:int}")]
    public IActionResult GetById(int id)
    {
        // This endpoint is intentionally minimal and read-only,
        // to avoid interfering with existing MaintenanceNew flows.
        return NoContent();
    }

    /// <summary>
    /// Resolves OperatorsSetup for the logged-in user (OperatorName = session UserName),
    /// then falls back to session OperatorId.
    /// </summary>
    private OperatorsSetup? ResolveCurrentOperatorSetup()
    {
        var userName = HttpContext.Session.GetString("UserName");
        var operatorId = HttpContext.Session.GetString("OperatorId");
        return OperatorSetupResolver.Resolve(_dbContext, userName, operatorId);
    }

    /// <summary>
    /// Generate maintenance bills for a comma / newline separated list of BT numbers.
    /// Used by MaintenanceNew/MultiBills.
    /// Uses BillingMonth/BillingYear/dates from the current operator's OperatorsSetup.
    /// </summary>
    [HttpPost("from-btnos")]
    public async Task<IActionResult> CreateFromBtNos([FromBody] MaintenanceBtNoBulkRequest request, CancellationToken cancellationToken)
    {
        var btNos = ParseBtNos(request?.BtNos);
        if (btNos.Count == 0)
        {
            return BadRequest(new { success = false, message = "Enter one or more BT numbers." });
        }

        var customers = _dbContext.CustomersMaintenance
            .AsNoTracking()
            .Where(c =>
                (c.BTNo != null && btNos.Contains(c.BTNo)) ||
                (c.BTNoMaintenance != null && btNos.Contains(c.BTNoMaintenance)))
            .Select(c => new { c.Uid, c.BTNo, c.BTNoMaintenance })
            .ToList();

        if (customers.Count == 0)
        {
            return NotFound(new { success = false, message = "No matching customers found for the entered BT numbers." });
        }

        var foundKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in customers)
        {
            if (!string.IsNullOrWhiteSpace(c.BTNo)) foundKeys.Add(c.BTNo.Trim());
            if (!string.IsNullOrWhiteSpace(c.BTNoMaintenance)) foundKeys.Add(c.BTNoMaintenance.Trim());
        }

        var missing = btNos.Where(b => !foundKeys.Contains(b)).ToList();
        var bulkRequest = new MaintenanceBulkGenerateRequest
        {
            CustomerUids = customers.Select(c => c.Uid).Distinct().ToArray(),
            BtNoSearch = string.Join(", ", btNos.Take(10)),
            BillCategory = "Residential",
            AllowDuplicate = request?.AllowDuplicate ?? false
        };

        var result = await CreateFromCustomerSelection(bulkRequest, cancellationToken);
        if (missing.Count == 0 || result is not OkObjectResult)
            return result;

        // Preserve generate success and note any BTNos that did not match a customer.
        return Ok(new
        {
            success = true,
            message = $"Maintenance bills process completed for {customers.Count} customer(s). {missing.Count} BTNo(s) not found: {string.Join(", ", missing.Take(20))}{(missing.Count > 20 ? "…" : "")}",
            missingBtNos = missing,
            requestedCount = btNos.Count,
            matchedCustomers = customers.Count
        });
    }

    /// <summary>
    /// Delete MBill_Comparison rows for entered BT numbers for the current operator billing period.
    /// Used by MaintenanceNew/MultiBills.
    /// </summary>
    [HttpPost("delete-by-btnos")]
    public async Task<IActionResult> DeleteByBtNos([FromBody] MaintenanceBtNoBulkRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var btNos = ParseBtNos(request?.BtNos);
            if (btNos.Count == 0)
            {
                return BadRequest(new { success = false, message = "Enter one or more BT numbers." });
            }

            var op = ResolveCurrentOperatorSetup();
            if (op == null)
            {
                return BadRequest(new { success = false, message = "Operator Setup not found for your login. Add your name in Operator Setup." });
            }

            if (string.IsNullOrEmpty(op.BillingMonth) || string.IsNullOrEmpty(op.BillingYear))
            {
                return BadRequest(new { success = false, message = "Please update your Operator Setup with BillingMonth and BillingYear." });
            }

            string billingMonth = op.BillingMonth.Trim();
            string billingYear = op.BillingYear.Trim();

            var rows = await _dbContext.MBillComparisons
                .Where(m =>
                    m.Btno != null &&
                    btNos.Contains(m.Btno) &&
                    m.BillingMonth == billingMonth &&
                    m.BillingYear == billingYear)
                .ToListAsync(cancellationToken);

            if (rows.Count == 0)
            {
                return Ok(new
                {
                    success = true,
                    message = $"No MBill_Comparison rows found for {billingMonth} {billingYear} for the entered BT numbers.",
                    deletedCount = 0,
                    billingMonth,
                    billingYear
                });
            }

            _dbContext.MBillComparisons.RemoveRange(rows);
            await _dbContext.SaveChangesAsync(cancellationToken);

            var deletedBtNos = rows
                .Select(r => r.Btno)
                .Where(b => !string.IsNullOrWhiteSpace(b))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(b => b)
                .ToList();

            await _auditLogService.LogAsync(
                "Bills",
                "DELETE",
                string.Join(",", deletedBtNos.Take(25)),
                null,
                new
                {
                    Action = "MultiBillDelete",
                    DeletedCount = rows.Count,
                    RequestedCount = btNos.Count,
                    BillingMonth = billingMonth,
                    BillingYear = billingYear,
                    ChangedBy = HttpContext.Session.GetString("UserName") ?? "System"
                },
                "Billing");

            return Ok(new
            {
                success = true,
                message = $"Deleted {rows.Count} bill(s) from MBill_Comparison for {billingMonth} {billingYear}.",
                deletedCount = rows.Count,
                deletedBtNos,
                billingMonth,
                billingYear
            });
        }
        catch (Exception ex)
        {
            var message = ex.InnerException != null ? ex.InnerException.Message : ex.Message;
            return StatusCode(500, new { success = false, message = $"Error deleting bills: {message}" });
        }
    }

    private static List<string> ParseBtNos(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return new List<string>();

        return raw
            .Split(new[] { ',', ';', '\n', '\r', '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    [HttpPost("from-customers")]
    public async Task<IActionResult> CreateFromCustomerSelection([FromBody] MaintenanceBulkGenerateRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var customerUids = request.CustomerUids;
            if (customerUids == null || customerUids.Length == 0)
            {
                return BadRequest(new { success = false, message = "No customers selected." });
            }

            // Pick BillingMonth, BillingYear and dates from the current operator's OperatorsSetup
            var op = ResolveCurrentOperatorSetup();
            if (op == null)
            {
                return BadRequest(new { success = false, message = "Operator Setup not found for your login. Add your name in Operator Setup." });
            }

            if (string.IsNullOrEmpty(op.BillingMonth) || string.IsNullOrEmpty(op.BillingYear))
            {
                return BadRequest(new { success = false, message = "Please update your Operator Setup with BillingMonth and BillingYear." });
            }

            // Keep session OperatorId in sync with the resolved setup row
            if (!string.IsNullOrWhiteSpace(op.OperatorID))
                HttpContext.Session.SetString("OperatorId", op.OperatorID.Trim());

            string billingMonth = op.BillingMonth;
            string billingYear = op.BillingYear;
            DateOnly? billingDate = op.ReadingDate.HasValue ? DateOnly.FromDateTime(op.ReadingDate.Value) : (DateOnly?)null;
            DateOnly? issueDate = op.IssueDate.HasValue ? DateOnly.FromDateTime(op.IssueDate.Value) : (DateOnly?)null;
            DateOnly? dueDate = op.DueDate.HasValue ? DateOnly.FromDateTime(op.DueDate.Value) : (DateOnly?)null;
            DateOnly? validDate = op.ValidDate.HasValue ? DateOnly.FromDateTime(op.ValidDate.Value) : (DateOnly?)null;

            var customers = _dbContext.CustomersMaintenance
                .Where(c => customerUids.Contains(c.Uid))
                .ToList();

            if (!customers.Any())
            {
                return NotFound(new { success = false, message = "No matching customers found." });
            }

            var updates = new List<object>();
            var generatedBtNos = new List<string>();

            HttpContext.Items["SkipEfAudit"] = true;
            try
            {
                foreach (var customer in customers)
                {
                    string btNoForLookup = customer.BTNoMaintenance ?? customer.BTNo;
                    string statusValue = "";
                    bool shouldGenerate = false;
                    var btKeysForDuplicate = MaintenanceBillDuplicateChecker.CollectCustomerBtKeys(customer);

                    // Primary rule: if MBill_Comparison already has BTNo + Month + Year → do not generate
                    var alreadyInComparison = !request.AllowDuplicate
                        && MaintenanceBillDuplicateChecker.BillExists(
                            _dbContext, btKeysForDuplicate, billingMonth, billingYear);

                    if (alreadyInComparison)
                    {
                        statusValue = MaintenanceBillDuplicateChecker.BuildAlreadyGeneratedStatus(billingMonth, billingYear);
                        customer.BillGenerationStatus = statusValue;
                        updates.Add(new
                        {
                            uid = customer.Uid,
                            status = statusValue,
                            billStatus = customer.BillStatusMaint ?? ""
                        });
                        continue;
                    }

                    // 1. Calculate Last Month
                    var (lastMonth, lastYear) = GetPreviousMonthYear(billingMonth, billingYear);

                    // 2. Check if Last Month Bill exists (MBill_Comparison or legacy MaintenanceBills)
                    var lastMonthBillExists =
                        _dbContext.MBillComparisons.Any(b =>
                            b.Btno == btNoForLookup &&
                            b.BillingMonth == lastMonth &&
                            b.BillingYear == lastYear)
                        || _dbContext.MaintenanceBills.Any(b =>
                            b.Btno == btNoForLookup &&
                            b.BillingMonth == lastMonth &&
                            b.BillingYear == lastYear);

                    if (lastMonthBillExists)
                    {
                        // Normal flow: Last month exists, generate current month
                        shouldGenerate = true;
                    }
                    else
                    {
                        // 3. Last Month NOT found, check previous 3 months (before the last month)
                        var olderMonths = GetPreviousMonths(lastMonth, lastYear, 3);
                        bool anyOlderBillExists = false;

                        foreach (var m in olderMonths)
                        {
                            if (_dbContext.MBillComparisons.Any(b =>
                                    b.Btno == btNoForLookup &&
                                    b.BillingMonth == m.month &&
                                    b.BillingYear == m.year)
                                || _dbContext.MaintenanceBills.Any(b =>
                                    b.Btno == btNoForLookup &&
                                    b.BillingMonth == m.month &&
                                    b.BillingYear == m.year))
                            {
                                anyOlderBillExists = true;
                                break;
                            }
                        }

                        if (!anyOlderBillExists)
                        {
                            // Case: ZERO bills found in the last 4 months (Last month + 3 months before it)
                            // Result: Generate current month bill
                            shouldGenerate = true;
                        }
                        else
                        {
                            // Case: Last month missing BUT older bills exist
                            // Result: Skip generation, update status
                            statusValue = "Last Bill Not Exist";
                            customer.BillGenerationStatus = statusValue;
                            shouldGenerate = false;
                        }
                    }

                    if (shouldGenerate)
                    {
                        var isDuplicate = !request.AllowDuplicate
                            && MaintenanceBillDuplicateChecker.BillExists(
                                _dbContext, btKeysForDuplicate, billingMonth, billingYear);

                        if (isDuplicate)
                        {
                            statusValue = MaintenanceBillDuplicateChecker.BuildAlreadyGeneratedStatus(billingMonth, billingYear);
                            customer.BillGenerationStatus = statusValue;
                        }
                        else
                        {
                            var additionalBtNos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            if (!string.IsNullOrWhiteSpace(customer.BTNo))
                                additionalBtNos.Add(customer.BTNo.Trim());
                            if (!string.IsNullOrWhiteSpace(customer.BTNoMaintenance))
                                additionalBtNos.Add(customer.BTNoMaintenance.Trim());

                            var dto = new MaintenanceBillCreateDto
                            {
                                CustomerNo = customer.CustomerNo ?? string.Empty,
                                CustomerName = customer.CustomerName ?? string.Empty,
                                BTNo = btNoForLookup,
                                BtNosForAdditionalChargeLookup = additionalBtNos.ToList(),
                                PlotStatus = customer.PlotStatus,
                                MeterNo = customer.MeterNo,

                                // Tariff matching attributes (required for tariff lookup)
                                Project = customer.Project,
                                Category = customer.Category ?? customer.PlotStatus,
                                Size = customer.Size,
                                Block = customer.Block,
                                PlazaFloor = customer.PlazaFloor,

                                // Billing period and dates
                                BillingMonth = billingMonth,
                                BillingYear = billingYear,
                                BillingDate = billingDate,
                                IssueDate = issueDate,
                                DueDate = dueDate,
                                ValidDate = validDate
                            };

                            var hadExistingBillForPeriod = MaintenanceBillDuplicateChecker.BillExists(
                                _dbContext, btKeysForDuplicate, billingMonth, billingYear);

                            var isDuplicateInsert = request.AllowDuplicate && hadExistingBillForPeriod;
                            if (isDuplicateInsert)
                                dto.GenStatus = MaintenanceBillDuplicateChecker.DuplicateBillGenStatus;

                            try
                            {
                                await _service.CreateAsync(dto, cancellationToken);

                                if (isDuplicateInsert)
                                {
                                    // New bill only: mark duplicate; do not change customer gen status (prior bills unchanged).
                                    statusValue = MaintenanceBillDuplicateChecker.DuplicateBillGenStatus;
                                }
                                else
                                {
                                    statusValue = MaintenanceBillDuplicateChecker.BuildGeneratedSuccessStatus(billingMonth, billingYear);
                                    customer.BillGenerationStatus = statusValue;
                                    customer.BillStatusMaint = "Unpaid";
                                }

                                if (!string.IsNullOrWhiteSpace(btNoForLookup))
                                {
                                    generatedBtNos.Add(btNoForLookup.Trim());
                                }
                            }
                            catch (InvalidOperationException ex)
                                when (ex.Message == MaintenanceBillInsertService.SizeNotDefinedStatus)
                            {
                                // No tariff for Project+Category+Size or All+Category+Size
                                statusValue = MaintenanceBillInsertService.SizeNotDefinedStatus;
                                customer.BillGenerationStatus = statusValue;
                            }
                        }
                    }

                    updates.Add(new
                    {
                        uid = customer.Uid,
                        status = statusValue,
                        billStatus = customer.BillStatusMaint ?? ""
                    });
                }

                // Save all customer status updates to the database
                await _dbContext.SaveChangesAsync(cancellationToken);
            }
            finally
            {
                HttpContext.Items.Remove("SkipEfAudit");
            }

            var generatedCount = generatedBtNos.Count;
            var btNoSearchValue = string.IsNullOrWhiteSpace(request.BtNoSearch) ? "All" : request.BtNoSearch.Trim();
            var selectedProjectValue = string.IsNullOrWhiteSpace(request.SelectedProject) ? "All" : request.SelectedProject.Trim();
            var billCategoryValue = string.IsNullOrWhiteSpace(request.BillCategory) ? "Residential" : request.BillCategory.Trim();
            var changedBy = HttpContext.Session.GetString("UserName") ?? "System";

            await _auditLogService.LogAsync(
                "Bills",
                "INSERT",
                generatedCount > 0 ? string.Join(",", generatedBtNos.Take(25)) : btNoSearchValue,
                null,
                new
                {
                    Action = "BulkBillGeneration",
                    GeneratedCount = generatedCount,
                    RequestedCount = customerUids.Length,
                    SelectedProject = selectedProjectValue,
                    BillCategory = billCategoryValue,
                    BtNoSearch = btNoSearchValue,
                    BillingMonth = billingMonth,
                    BillingYear = billingYear,
                    AllowDuplicate = request.AllowDuplicate,
                    ChangedBy = changedBy
                },
                "Billing");

            return Ok(new { success = true, message = $"Maintenance bills process completed for {billingMonth} {billingYear}.", updates });
        }
        catch (Exception ex)
        {
            // Log the full exception details
            var message = ex.InnerException != null ? ex.InnerException.Message : ex.Message;
            return StatusCode(500, new { success = false, message = $"Error generating MBills: {message}", details = ex.StackTrace });
        }
    }

    /// <summary>
    /// Generate bills using full MD-based pipeline (ResidentialBillLogic.md).
    /// Called from the M-Bill-MDFile button on GenerateBill view.
    /// </summary>
    [HttpPost("md-generate")]
    public async Task<IActionResult> MdGenerate([FromBody] MdGenerateRequest request, CancellationToken cancellationToken)
    {
        try
        {
            if (request?.CustomerUids == null || request.CustomerUids.Length == 0)
                return BadRequest(new { success = false, message = "No customers selected." });

            // Resolve current operator from request name (optional) or logged-in session — no hardcoded fallback
            string? userName = request.OperatorName;
            if (string.IsNullOrWhiteSpace(userName))
                userName = HttpContext.Session.GetString("UserName");

            var operatorId = HttpContext.Session.GetString("OperatorId");
            var op = !string.IsNullOrWhiteSpace(request.OperatorName)
                ? OperatorSetupResolver.Resolve(_dbContext, request.OperatorName, operatorId)
                : OperatorSetupResolver.Resolve(_dbContext, userName, operatorId);

            if (op == null)
                return BadRequest(new { success = false, message = "Operator Setup not found for your login. Add your name in Operator Setup." });

            if (string.IsNullOrEmpty(op.BillingMonth) || string.IsNullOrEmpty(op.BillingYear))
                return BadRequest(new { success = false, message = "Please add Billing Month and Billing Year in your Operator Setup." });

            if (!string.IsNullOrWhiteSpace(op.OperatorID))
                HttpContext.Session.SetString("OperatorId", op.OperatorID.Trim());

            DateOnly? issueDate = op.IssueDate.HasValue ? DateOnly.FromDateTime(op.IssueDate.Value) : null;
            DateOnly? dueDate   = op.DueDate.HasValue   ? DateOnly.FromDateTime(op.DueDate.Value)   : null;
            DateOnly? validDate = op.ValidDate.HasValue  ? DateOnly.FromDateTime(op.ValidDate.Value) : null;

            var updates = new List<object>();

            foreach (var uid in request.CustomerUids)
            {
                var result = await _mdBillingService.GenerateBillForCustomerAsync(
                    uid, op.BillingMonth, op.BillingYear,
                    issueDate, dueDate, validDate, cancellationToken);

                updates.Add(new { uid = result.CustomerUid, status = result.Status, generated = result.Generated, debug = result.DebugInfo });
            }

            int generated = updates.Count(u => ((dynamic)u).generated == true);
            return Ok(new
            {
                success = true,
                message = $"MD pipeline completed: {generated}/{request.CustomerUids.Length} bills generated for {op.BillingMonth} {op.BillingYear}.",
                updates
            });
        }
        catch (Exception ex)
        {
            var message = ex.InnerException != null ? ex.InnerException.Message : ex.Message;
            return StatusCode(500, new { success = false, message = $"Error in MD bill generation: {message}" });
        }
    }

    public class MdGenerateRequest
    {
        public int[] CustomerUids { get; set; } = Array.Empty<int>();
        public string? OperatorName { get; set; }
    }

    public class MaintenanceBulkGenerateRequest
    {
        public int[] CustomerUids { get; set; } = Array.Empty<int>();
        public string? SelectedProject { get; set; }
        public string? BtNoSearch { get; set; }
        public string? BillCategory { get; set; }
        /// <summary>When true, creates a bill even if one already exists for the billing period (testing).</summary>
        public bool AllowDuplicate { get; set; }
    }

    public class MaintenanceBtNoBulkRequest
    {
        /// <summary>Comma / newline / space separated BT numbers.</summary>
        public string? BtNos { get; set; }
        public bool AllowDuplicate { get; set; }
    }

    /// <summary>
    /// Helper to get a list of previous months and years.
    /// </summary>
    private List<(string month, string year)> GetPreviousMonths(string startMonth, string startYear, int count)
    {
        var result = new List<(string month, string year)>();
        var months = new[] { "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December" };
        
        int monthIdx = Array.IndexOf(months, startMonth);
        if (monthIdx == -1 || !int.TryParse(startYear, out int year)) return result;

        for (int i = 1; i <= count; i++)
        {
            int targetIdx = monthIdx - i;
            int targetYear = year;
            
            while (targetIdx < 0)
            {
                targetIdx += 12;
                targetYear -= 1;
            }
            
            result.Add((months[targetIdx], targetYear.ToString()));
        }
        
        return result;
    }

    private (string month, string year) GetPreviousMonthYear(string currentMonth, string currentYear)
    {
        var months = new[] { "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December" };
        int monthIdx = Array.IndexOf(months, currentMonth);

        if (monthIdx == -1) return (currentMonth, currentYear);
        if (!int.TryParse(currentYear, out int year)) return (currentMonth, currentYear);

        int prevMonthIdx = monthIdx == 0 ? 11 : monthIdx - 1;
        int prevYear = monthIdx == 0 ? year - 1 : year;

        return (months[prevMonthIdx], prevYear.ToString());
    }
}

