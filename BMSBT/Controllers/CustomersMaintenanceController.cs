using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using BMSBT.Models;
using BMSBT.Services;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Text.Json;

namespace BMSBT.Controllers
{
    public class CustomersMaintenanceController : Controller
    {
        private readonly BmsbtContext _context;
        private readonly ICurrentOperatorService _operatorService;
        private readonly IAuditLogService _auditLogService;
        private readonly IMaintenanceBillArchiveService _archiveService;

        public CustomersMaintenanceController(
            BmsbtContext context,
            ICurrentOperatorService operatorService,
            IAuditLogService auditLogService,
            IMaintenanceBillArchiveService archiveService)
        {
            _context = context;
            _operatorService = operatorService;
            _auditLogService = auditLogService;
            _archiveService = archiveService;
        }

        // GET: CustomersMaintenance
        public async Task<IActionResult> Index()
        {
            var customers = await _context.CustomersMaintenance.ToListAsync();
            return View(customers);
        }

        // GET: CustomersMaintenance/SearchCustomers
        public async Task<IActionResult> SearchCustomers()
        {
            var customers = await _context.CustomersMaintenance.ToListAsync();
            return View(customers);
        }


        // GET: CustomersMaintenance/GetCustomersPSPS
        public async Task<IActionResult> GetCustomersPSPS(string project, string subproject, string sectorname)
        {
            var query = _context.CustomersMaintenance.AsQueryable();

            if (!string.IsNullOrEmpty(project))
            {
                query = query.Where(c => c.Project == project);
            }

            if (!string.IsNullOrEmpty(subproject))
            {
                query = query.Where(c => c.SubProject == subproject);
            }

            if (!string.IsNullOrEmpty(sectorname))
            {
                query = query.Where(c => c.Sector == sectorname);
            }

            var customers = await query.ToListAsync();

            // Return HTML string for table rows
            var htmlContent = new System.Text.StringBuilder();

            foreach (var item in customers)
            {
                htmlContent.AppendLine("<tr data-customer-id='" + item.Uid + "'>");
                htmlContent.AppendLine("<td>" + (string.IsNullOrEmpty(item.CustomerName) ? "" : System.Net.WebUtility.HtmlEncode(item.CustomerName)) + "</td>");
                htmlContent.AppendLine("<td>" + (string.IsNullOrEmpty(item.BTNo) ? "" : System.Net.WebUtility.HtmlEncode(item.BTNo)) + "</td>");
                htmlContent.AppendLine("<td>" + (string.IsNullOrEmpty(item.CNICNo) ? "" : System.Net.WebUtility.HtmlEncode(item.CNICNo)) + "</td>");
                htmlContent.AppendLine("<td>" + (string.IsNullOrEmpty(item.FatherName) ? "" : System.Net.WebUtility.HtmlEncode(item.FatherName)) + "</td>");
                htmlContent.AppendLine("<td>" + (string.IsNullOrEmpty(item.MobileNo) ? "" : System.Net.WebUtility.HtmlEncode(item.MobileNo)) + "</td>");
                htmlContent.AppendLine("<td>" + (string.IsNullOrEmpty(item.Project) ? "" : System.Net.WebUtility.HtmlEncode(item.Project)) + "</td>");
                htmlContent.AppendLine("<td>" + (string.IsNullOrEmpty(item.SubProject) ? "" : System.Net.WebUtility.HtmlEncode(item.SubProject)) + "</td>");
                htmlContent.AppendLine("<td>" + (string.IsNullOrEmpty(item.Sector) ? "" : System.Net.WebUtility.HtmlEncode(item.Sector)) + "</td>");
                htmlContent.AppendLine("<td>" + (string.IsNullOrEmpty(item.TariffName) ? "" : System.Net.WebUtility.HtmlEncode(item.TariffName)) + "</td>");
                htmlContent.AppendLine("<td>" + (string.IsNullOrEmpty(item.BTNoMaintenance) ? "" : System.Net.WebUtility.HtmlEncode(item.BTNoMaintenance)) + "</td>");
                htmlContent.AppendLine("<td><span class='badge " + GetStatusBadgeClass(item.BillStatusMaint) + "'>" + (string.IsNullOrEmpty(item.BillStatusMaint) ? "" : System.Net.WebUtility.HtmlEncode(item.BillStatusMaint)) + "</span></td>");
                htmlContent.AppendLine("<td>");
                htmlContent.AppendLine("<div class='btn-group btn-group-sm'>");
                htmlContent.AppendLine("<a href='/CustomersMaintenance/Edit/" + item.Uid + "' class='btn btn-outline-primary' title='Edit'><i class='fas fa-edit'></i></a>");
                htmlContent.AppendLine("<a href='/CustomersMaintenance/Details/" + item.Uid + "' class='btn btn-outline-info' title='Details'><i class='fas fa-info-circle'></i></a>");
                htmlContent.AppendLine("<a href='/CustomersMaintenance/Delete/" + item.Uid + "' class='btn btn-outline-danger' title='Delete'><i class='fas fa-trash'></i></a>");
                htmlContent.AppendLine("</div>");
                htmlContent.AppendLine("</td>");
                htmlContent.AppendLine("</tr>");
            }

            if (!customers.Any())
            {
                htmlContent.AppendLine("<tr><td colspan='12' class='text-center'>No maintenance customers found for the selected criteria</td></tr>");
            }

            return Content(htmlContent.ToString(), "text/html");
        }

        private string GetStatusBadgeClass(string status)
        {
            if (string.IsNullOrEmpty(status)) return "badge-secondary";

            return status.ToLower() switch
            {
                "paid" => "badge-paid",
                "pending" => "badge-pending",
                "overdue" => "badge-overdue",
                _ => "badge-secondary"
            };
        }



        // GET: CustomersMaintenance/Details/5
        public async Task<IActionResult> Details(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var customer = await _context.CustomersMaintenance
                .FirstOrDefaultAsync(m => m.Uid == id);
            if (customer == null)
            {
                return NotFound();
            }

            await PopulateCancelBillViewBagAsync(customer);
            return View(customer);
        }

        /// <summary>
        /// Cancels an unpaid maintenance bill: archives to MaintenanceBillsArchived and deletes from live tables.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CancelBill(int id, string? reason)
        {
            var customer = await _context.CustomersMaintenance.FindAsync(id);
            if (customer == null)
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

            var btKeys = MaintenanceBillDuplicateChecker.CollectCustomerBtKeys(customer);
            if (btKeys.Count == 0)
            {
                TempData["ErrorMessage"] = "Customer has no BT number. Cannot cancel bill.";
                return RedirectToAction(nameof(Details), new { id });
            }

            // AsNoTracking: archive service deletes via ExecuteDelete (avoids concurrency on tracked Remove)
            var target = await ResolveCancelBillTargetAsync(btKeys, asNoTracking: true);
            if (target == null)
            {
                TempData["ErrorMessage"] = "No unpaid bill found to cancel.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var (liveBill, comparisonBill, billingMonth, billingYear) = target.Value;

            var statusToCheck = liveBill?.PaymentStatus ?? comparisonBill?.PaymentStatus;
            if (IsCancelledStatus(statusToCheck))
            {
                TempData["ErrorMessage"] = "Bill is already cancelled.";
                return RedirectToAction(nameof(Details), new { id });
            }

            if (!IsCancellablePaymentStatus(statusToCheck))
            {
                TempData["ErrorMessage"] =
                    $"Only unpaid bills can be cancelled. Current status: {statusToCheck ?? "(empty)"}.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var user = HttpContext.Session.GetString("UserName")
                       ?? HttpContext.Session.GetString("Username")
                       ?? "System";
            var timestamp = DateTime.Now.ToString("dd-MMM-yyyy HH:mm");
            var historyLine = $"[{timestamp}] Cancelled & archived by {user} | Reason: {cancelReason}";
            var displayMonth = MaintenanceBillDuplicateChecker.ToDisplayMonth(billingMonth);
            var oldStatus = statusToCheck;
            var oldCustomerStatus = customer.BillStatusMaint;
            var liveUid = liveBill?.Uid;
            var comparisonUid = comparisonBill?.Uid;
            var recordId = liveBill?.Btno
                           ?? comparisonBill?.Btno
                           ?? CustomerAuditHelper.GetMaintenanceRecordId(customer);

            MaintenanceBillArchived archived;
            if (liveBill != null)
            {
                archived = await _archiveService.ArchiveAndRemoveAsync(liveBill, user, cancelReason);
            }
            else
            {
                archived = await _archiveService.ArchiveComparisonAndRemoveAsync(
                    comparisonBill!, user, cancelReason);
            }

            // Archive clears the change tracker — reload customer before updating
            customer = await _context.CustomersMaintenance.FindAsync(id);
            if (customer == null)
            {
                return NotFound();
            }

            customer.BillStatusMaint = null;
            customer.BillGenerationStatus = null;
            customer.History = AppendHistory(customer.History, historyLine);
            await _context.SaveChangesAsync();

            await _auditLogService.LogAsync(
                "MaintenanceBillsArchived",
                "CANCEL_ARCHIVE",
                recordId,
                new Dictionary<string, object?>
                {
                    ["PaymentStatus"] = oldStatus,
                    ["BillingMonth"] = billingMonth,
                    ["BillingYear"] = billingYear,
                    ["CustomerBillStatusMaint"] = oldCustomerStatus,
                    ["MaintenanceBillUid"] = liveUid,
                    ["ComparisonBillUid"] = comparisonUid
                },
                new Dictionary<string, object?>
                {
                    ["ArchivedUid"] = archived.Uid,
                    ["PaymentStatus"] = "Cancelled",
                    ["BillingMonth"] = billingMonth,
                    ["BillingYear"] = billingYear,
                    ["CustomerBillStatusMaint"] = null
                },
                "M-Customer Management");

            TempData["SuccessMessage"] =
                $"Bill for {displayMonth} {billingYear} cancelled and moved to Archived Bills.";
            return RedirectToAction(nameof(Details), new { id });
        }

        // GET: CustomersMaintenance/Create
        public IActionResult Create()
        {
            return View();
        }

        // POST: CustomersMaintenance/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(CustomersMaintenance customer)
        {
            if (ModelState.IsValid)
            {
                _context.Add(customer);
                await _context.SaveChangesAsync();
                return RedirectToAction(nameof(Index));
            }
            return View(customer);
        }

        // GET: CustomersMaintenance/Edit/5
        public async Task<IActionResult> Edit(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var customer = await _context.CustomersMaintenance.FindAsync(id);
            if (customer == null)
            {
                return NotFound();
            }

            LoadSizeOptions(customer.Size);
            return View(customer);
        }

        // POST: CustomersMaintenance/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, CustomersMaintenance customer)
        {
            if (id != customer.Uid)
            {
                return NotFound();
            }

            var entity = await _context.CustomersMaintenance.FindAsync(id);
            if (entity == null)
            {
                return NotFound();
            }

            // Copy editable fields onto the tracked entity so unposted columns (e.g. BillGenerationStatus)
            // are not overwritten with nulls, which happened with Update(customer) + incomplete binding.
            entity.CustomerName = customer.CustomerName;
            entity.FatherName = customer.FatherName;
            entity.CNICNo = customer.CNICNo;
            entity.MobileNo = customer.MobileNo;
            entity.Project = customer.Project;
            entity.SubProject = customer.SubProject;
            entity.Block = customer.Block;
            entity.Sector = customer.Sector;
            entity.PloNo = customer.PloNo;
            entity.PlotStatus = customer.PlotStatus;
            entity.Category = customer.Category;
            entity.Size = customer.Size;
            entity.TariffName = customer.TariffName;
            entity.MeterNo = customer.MeterNo;
            entity.City = customer.City;
            entity.InstalledOn = customer.InstalledOn;
            entity.BTNoMaintenance = customer.BTNoMaintenance ?? entity.BTNoMaintenance;
            entity.BillStatusMaint = customer.BillStatusMaint;

            PreviousArrearsHelper.ResetAppliedIfProfileChanged(
                entity,
                customer.PreviousArrears,
                customer.PreviousArrearsMonth,
                customer.PreviousArrearsYear);
            entity.PreviousArrears = customer.PreviousArrears;
            entity.PreviousArrearsMonth = string.IsNullOrWhiteSpace(customer.PreviousArrearsMonth)
                ? null
                : customer.PreviousArrearsMonth.Trim();
            entity.PreviousArrearsYear = string.IsNullOrWhiteSpace(customer.PreviousArrearsYear)
                ? null
                : customer.PreviousArrearsYear.Trim();

            ModelState.Clear();
            if (!TryValidateModel(entity))
            {
                LoadSizeOptions(entity.Size);
                return View(entity);
            }

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!CustomerExists(entity.Uid))
                {
                    return NotFound();
                }

                throw;
            }

            TempData["SuccessMessage"] = "The record has been saved successfully.";
            return RedirectToAction(nameof(Details), new { id = entity.Uid });
        }

        /// <summary>
        /// Saves one-time Previous Arrears (amount + month + year) from the Details page.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SavePreviousArrears(
            int id,
            decimal? previousArrears,
            string? previousArrearsMonth,
            string? previousArrearsYear)
        {
            var entity = await _context.CustomersMaintenance.FindAsync(id);
            if (entity == null)
            {
                return NotFound();
            }

            if (previousArrears.HasValue && previousArrears.Value < 0)
            {
                TempData["ErrorMessage"] = "Previous Arrears cannot be negative.";
                return RedirectToAction(nameof(Details), new { id });
            }

            if (previousArrears.HasValue && previousArrears.Value > 0
                && (string.IsNullOrWhiteSpace(previousArrearsMonth) || string.IsNullOrWhiteSpace(previousArrearsYear)))
            {
                TempData["ErrorMessage"] = "Select Arrears Month and Year when Previous Arrears has an amount.";
                return RedirectToAction(nameof(Details), new { id });
            }

            PreviousArrearsHelper.ResetAppliedIfProfileChanged(
                entity,
                previousArrears,
                previousArrearsMonth,
                previousArrearsYear);

            entity.PreviousArrears = previousArrears.HasValue && previousArrears.Value > 0
                ? previousArrears
                : null;
            entity.PreviousArrearsMonth = string.IsNullOrWhiteSpace(previousArrearsMonth)
                ? null
                : previousArrearsMonth.Trim();
            entity.PreviousArrearsYear = string.IsNullOrWhiteSpace(previousArrearsYear)
                ? null
                : previousArrearsYear.Trim();

            if (!entity.PreviousArrears.HasValue)
            {
                entity.PreviousArrearsMonth = null;
                entity.PreviousArrearsYear = null;
                entity.PreviousArrearsApplied = false;
            }

            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = "Previous Arrears saved. It will be added only when generating the bill for that month/year.";
            return RedirectToAction(nameof(Details), new { id });
        }

        // GET: CustomersMaintenance/Delete/5
        public async Task<IActionResult> Delete(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var customer = await _context.CustomersMaintenance
                .FirstOrDefaultAsync(m => m.Uid == id);
            if (customer == null)
            {
                return NotFound();
            }

            return View(customer);
        }

        // POST: CustomersMaintenance/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var customer = await _context.CustomersMaintenance.FindAsync(id);
            if (customer != null)
            {
                _context.CustomersMaintenance.Remove(customer);
            }

            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Index));
        }

        // POST: CustomersMaintenance/ProcessCustomers
        [HttpPost]
        public async Task<IActionResult> ProcessCustomers([FromBody] List<CustomerSelectionModel> selectedCustomers)
        {
            try
            {
                // Your processing logic here
                foreach (var customer in selectedCustomers)
                {
                    var cust = await _context.CustomersMaintenance.FindAsync(customer.Uid);
                    if (cust != null)
                    {
                        cust.BillGenerationStatus = "Processed";
                        // Add other processing logic
                    }
                }

                await _context.SaveChangesAsync();

                return Json(new { success = true, message = "Customers processed successfully!" });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = "Error processing customers: " + ex.Message });
            }
        }

        private bool CustomerExists(int id)
        {
            return _context.CustomersMaintenance.Any(e => e.Uid == id);
        }

        private async Task PopulateCancelBillViewBagAsync(CustomersMaintenance customer)
        {
            ViewBag.CanCancelBill = false;
            ViewBag.CancelBillDisabledReason = (string?)null;
            ViewBag.CancelBillSummary = (string?)null;

            var btKeys = MaintenanceBillDuplicateChecker.CollectCustomerBtKeys(customer);
            if (btKeys.Count == 0)
            {
                ViewBag.CancelBillDisabledReason = "No BT number on customer.";
                return;
            }

            var target = await ResolveCancelBillTargetAsync(btKeys, asNoTracking: true);
            if (target == null)
            {
                ViewBag.CancelBillDisabledReason = "No unpaid bill found to cancel.";
                return;
            }

            var (liveBill, comparisonBill, billingMonth, billingYear) = target.Value;
            var status = liveBill?.PaymentStatus ?? comparisonBill?.PaymentStatus;
            var amount = liveBill?.BillAmountInDueDate ?? comparisonBill?.BillAmountInDueDate;
            var btno = liveBill?.Btno ?? comparisonBill?.Btno;
            var displayMonth = MaintenanceBillDuplicateChecker.ToDisplayMonth(billingMonth);
            ViewBag.CancelBillSummary =
                $"BT {btno} · {displayMonth} {billingYear} · Amount {amount?.ToString("N0") ?? "—"} · Status {status ?? "—"}";

            if (IsCancelledStatus(status))
            {
                ViewBag.CancelBillDisabledReason = "Bill is already cancelled.";
                return;
            }

            if (!IsCancellablePaymentStatus(status))
            {
                ViewBag.CancelBillDisabledReason = $"Only unpaid bills can be cancelled (status: {status}).";
                return;
            }

            ViewBag.CanCancelBill = true;
        }

        /// <summary>
        /// Prefer operator billing period; if unavailable or no bill there, use latest unpaid bill for the BT.
        /// </summary>
        private async Task<(MaintenanceBill? Live, MBillComparison? Comparison, string Month, string Year)?> ResolveCancelBillTargetAsync(
            IReadOnlyList<string> btKeys,
            bool asNoTracking)
        {
            var period = await TryGetOperatorBillingPeriodAsync();
            if (period != null)
            {
                var (billingMonth, billingYear) = period.Value;
                var liveBill = await FindPeriodMaintenanceBillAsync(btKeys, billingMonth, billingYear, asNoTracking);
                var comparisonBill = await FindPeriodComparisonBillAsync(btKeys, billingMonth, billingYear, asNoTracking);
                if (liveBill != null || comparisonBill != null)
                {
                    var status = liveBill?.PaymentStatus ?? comparisonBill?.PaymentStatus;
                    if (IsCancellablePaymentStatus(status) || IsCancelledStatus(status))
                        return (liveBill, comparisonBill, billingMonth, billingYear);
                }
            }

            // Fallback: latest unpaid maintenance bill for this customer (any period).
            var latestUnpaid = await FindLatestUnpaidMaintenanceBillAsync(btKeys, asNoTracking);
            if (latestUnpaid == null
                || string.IsNullOrWhiteSpace(latestUnpaid.BillingMonth)
                || string.IsNullOrWhiteSpace(latestUnpaid.BillingYear))
            {
                return null;
            }

            var month = latestUnpaid.BillingMonth.Trim();
            var year = latestUnpaid.BillingYear.Trim();
            var comparison = await FindPeriodComparisonBillAsync(btKeys, month, year, asNoTracking);
            return (latestUnpaid, comparison, month, year);
        }

        private async Task<(string Month, string Year)?> TryGetOperatorBillingPeriodAsync()
        {
            // 1) Cached operator context (after login InitializeAsync)
            try
            {
                var operatorId = await ResolveOperatorIdFromSessionAsync();
                if (!string.IsNullOrWhiteSpace(operatorId))
                {
                    await _operatorService.InitializeAsync(operatorId);
                    var current = _operatorService.GetCurrentOperator();
                    if (!string.IsNullOrWhiteSpace(current.BillingMonth) && !string.IsNullOrWhiteSpace(current.BillingYear))
                        return (current.BillingMonth.Trim(), current.BillingYear.Trim());
                }
            }
            catch
            {
                // fall through to DB lookup
            }

            // 2) Direct OperatorsSetups lookup (works even when operator service cache is cold)
            var setup = await ResolveOperatorSetupAsync();
            if (setup != null
                && !string.IsNullOrWhiteSpace(setup.BillingMonth)
                && !string.IsNullOrWhiteSpace(setup.BillingYear))
            {
                return (setup.BillingMonth.Trim(), setup.BillingYear.Trim());
            }

            return null;
        }

        private async Task<OperatorsSetup?> ResolveOperatorSetupAsync()
        {
            var operatorId = await ResolveOperatorIdFromSessionAsync();
            if (!string.IsNullOrWhiteSpace(operatorId))
            {
                var byId = await _context.OperatorsSetups
                    .AsNoTracking()
                    .FirstOrDefaultAsync(o => o.OperatorID == operatorId);
                if (byId != null)
                    return byId;
            }

            var userName = HttpContext.Session.GetString("UserName")
                           ?? HttpContext.Session.GetString("Username");
            if (!string.IsNullOrWhiteSpace(userName))
            {
                var byName = await _context.OperatorsSetups
                    .AsNoTracking()
                    .FirstOrDefaultAsync(o => o.OperatorName == userName);
                if (byName != null)
                    return byName;
            }

            // Last resort: any setup that has a billing period configured
            return await _context.OperatorsSetups
                .AsNoTracking()
                .Where(o => o.BillingMonth != null && o.BillingMonth != ""
                            && o.BillingYear != null && o.BillingYear != "")
                .OrderByDescending(o => o.Uid)
                .FirstOrDefaultAsync();
        }

        private async Task<string?> ResolveOperatorIdFromSessionAsync()
        {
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

            var userName = HttpContext.Session.GetString("UserName")
                           ?? HttpContext.Session.GetString("Username");
            if (!string.IsNullOrWhiteSpace(userName))
            {
                var setup = await _context.OperatorsSetups
                    .AsNoTracking()
                    .FirstOrDefaultAsync(o => o.OperatorName == userName);
                if (setup != null && !string.IsNullOrWhiteSpace(setup.OperatorID))
                    return setup.OperatorID;
            }

            return null;
        }

        private async Task<MaintenanceBill?> FindLatestUnpaidMaintenanceBillAsync(
            IReadOnlyList<string> btKeys,
            bool asNoTracking)
        {
            if (btKeys.Count == 0)
                return null;

            var keySet = btKeys.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var btArray = btKeys.ToArray();
            var query = asNoTracking
                ? _context.MaintenanceBills.AsNoTracking()
                : _context.MaintenanceBills.AsQueryable();

            // Load recent bills for these BT keys, then match unpaid in memory (trim/case-safe).
            var rows = await query
                .Where(e => e.Btno != null && btArray.Contains(e.Btno))
                .OrderByDescending(e => e.Uid)
                .Take(100)
                .ToListAsync();

            var match = rows.FirstOrDefault(e =>
                e.Btno != null &&
                keySet.Contains(e.Btno.Trim()) &&
                IsCancellablePaymentStatus(e.PaymentStatus));

            if (match != null)
                return match;

            // Fallback if DB BT casing/spacing differs from customer keys
            var loose = await query
                .OrderByDescending(e => e.Uid)
                .Take(2000)
                .ToListAsync();

            return loose.FirstOrDefault(e =>
                e.Btno != null &&
                keySet.Contains(e.Btno.Trim()) &&
                IsCancellablePaymentStatus(e.PaymentStatus));
        }

        private async Task<MaintenanceBill?> FindPeriodMaintenanceBillAsync(
            IReadOnlyList<string> btKeys,
            string billingMonth,
            string billingYear,
            bool asNoTracking)
        {
            var months = MaintenanceBillDuplicateChecker.MonthVariants(billingMonth);
            var years = MaintenanceBillDuplicateChecker.YearVariants(billingYear);
            if (months.Count == 0 || years.Count == 0 || btKeys.Count == 0)
                return null;

            var monthSet = months.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var yearArray = years.ToArray();
            var keySet = btKeys.ToHashSet(StringComparer.OrdinalIgnoreCase);

            var query = asNoTracking
                ? _context.MaintenanceBills.AsNoTracking()
                : _context.MaintenanceBills.AsQueryable();

            var rows = await query
                .Where(e => e.BillingYear != null && yearArray.Contains(e.BillingYear))
                .OrderByDescending(e => e.Uid)
                .ToListAsync();

            return rows.FirstOrDefault(e =>
                e.Btno != null &&
                keySet.Contains(e.Btno.Trim()) &&
                e.BillingMonth != null &&
                monthSet.Contains(e.BillingMonth));
        }

        private async Task<MBillComparison?> FindPeriodComparisonBillAsync(
            IReadOnlyList<string> btKeys,
            string billingMonth,
            string billingYear,
            bool asNoTracking)
        {
            var months = MaintenanceBillDuplicateChecker.MonthVariants(billingMonth);
            var years = MaintenanceBillDuplicateChecker.YearVariants(billingYear);
            if (months.Count == 0 || years.Count == 0 || btKeys.Count == 0)
                return null;

            var monthSet = months.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var yearArray = years.ToArray();
            var keySet = btKeys.ToHashSet(StringComparer.OrdinalIgnoreCase);

            var query = asNoTracking
                ? _context.MBillComparisons.AsNoTracking()
                : _context.MBillComparisons.AsQueryable();

            var rows = await query
                .Where(e => e.BillingYear != null && yearArray.Contains(e.BillingYear))
                .OrderByDescending(e => e.Uid)
                .ToListAsync();

            return rows.FirstOrDefault(e =>
                e.Btno != null &&
                keySet.Contains(e.Btno.Trim()) &&
                e.BillingMonth != null &&
                monthSet.Contains(e.BillingMonth));
        }

        private static bool IsCancelledStatus(string? paymentStatus) =>
            string.Equals(paymentStatus?.Trim(), "Cancelled", StringComparison.OrdinalIgnoreCase);

        internal static bool IsCancellablePaymentStatus(string? paymentStatus)
        {
            if (string.IsNullOrWhiteSpace(paymentStatus))
                return true;

            var normalized = new string(paymentStatus
                .Trim()
                .ToLowerInvariant()
                .Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '_')
                .ToArray());

            // Exact unpaid only — not partially paid / paid / cancelled
            return normalized == "unpaid";
        }

        private static string AppendHistory(string? existing, string line)
        {
            if (string.IsNullOrWhiteSpace(existing))
                return line;
            return existing.TrimEnd() + Environment.NewLine + line;
        }

        private void LoadSizeOptions(string? selectedValue = null)
        {
            var sizes = SplitConfigValues("Sizes");

            // Keep current Size selectable even if it is no longer in Configurations.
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
    }

    // Model for selected customers
    public class CustomerSelectionModel
    {
        public int Uid { get; set; }
        public string Btno { get; set; }
        public string CustomerName { get; set; }
        public string TariffName { get; set; }
    }
}