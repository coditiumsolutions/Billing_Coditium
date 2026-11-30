using BMSBT.Models;
using Microsoft.EntityFrameworkCore;

namespace BMSBT.Services;

public class MdBillResult
{
    public int CustomerUid { get; set; }
    public bool Generated { get; set; }
    public string Status { get; set; } = "";
    public string? DebugInfo { get; set; }
}

/// <summary>
/// Bill generation service that implements the full pipeline
/// documented in MaintenanceLogic/ResidentialBillLogic.md (ported from IBM Notes).
/// Phases: VerifyProcess → PreviousBill → GenerateBill → CalculateBill
/// </summary>
public interface IMdBillingService
{
    Task<MdBillResult> GenerateBillForCustomerAsync(
        int customerUid,
        string billingMonth, string billingYear,
        DateOnly? issueDate, DateOnly? dueDate, DateOnly? validDate,
        CancellationToken ct = default);
}

public class MdBillingService : IMdBillingService
{
    private readonly BmsbtContext _db;

    private static readonly string[] Months =
    {
        "January","February","March","April","May","June",
        "July","August","September","October","November","December"
    };

    public MdBillingService(BmsbtContext db) => _db = db;

    public async Task<MdBillResult> GenerateBillForCustomerAsync(
        int customerUid,
        string billingMonth, string billingYear,
        DateOnly? issueDate, DateOnly? dueDate, DateOnly? validDate,
        CancellationToken ct = default)
    {
        var customer = await _db.CustomersMaintenance.FindAsync(new object[] { customerUid }, ct);
        if (customer == null)
            return Skipped(customerUid, "Customer not found");

        if (MaintenanceCancellationListHelper.IsCancelled(_db, customer))
            return await UpdateAndSkip(customer, customerUid, "Skipped: BTNo is on Cancellation List", ct);

        string btNo = customer.BTNo ?? "";

        var additionalChargeBtKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(btNo))
            additionalChargeBtKeys.Add(btNo.Trim());
        if (!string.IsNullOrWhiteSpace(customer.BTNo))
            additionalChargeBtKeys.Add(customer.BTNo.Trim());
        if (!string.IsNullOrWhiteSpace(customer.BTNoMaintenance))
            additionalChargeBtKeys.Add(customer.BTNoMaintenance.Trim());
        var additionalChargeKeyList = additionalChargeBtKeys.ToList();

        // ═══════════════════════════════════════════════════════════════
        // PHASE 2 – VERIFY PROCESS  (ResidentialBillLogic.md §2)
        // ═══════════════════════════════════════════════════════════════

        // Step 2.1 – Duplicate Bill Check (BTNo / BTNoMaintenance × billing month/year variants)
        var duplicateBtKeys = MaintenanceBillDuplicateChecker.CollectCustomerBtKeys(customer);
        bool duplicate = await MaintenanceBillDuplicateChecker.BillExistsAsync(
            _db, duplicateBtKeys, billingMonth, billingYear, ct);
        if (duplicate)
        {
            var msg = MaintenanceBillDuplicateChecker.BuildAlreadyGeneratedStatus(billingMonth, billingYear);
            return await UpdateAndSkip(customer, customerUid, msg, ct);
        }

        // ═══════════════════════════════════════════════════════════════
        // PHASE 3 – PREVIOUS BILL LOOKUP  (§3)
        // ═══════════════════════════════════════════════════════════════

        var (prevMonth, prevYear) = GetPreviousMonthYear(billingMonth, billingYear);

        // Step 3.2 – Look up previous bill
        var previousBill = await _db.MaintenanceBills
            .Where(b => b.Btno == btNo && b.BillingMonth == prevMonth && b.BillingYear == prevYear)
            .OrderByDescending(b => b.Uid)
            .FirstOrDefaultAsync(ct);

        if (previousBill == null)
        {
            bool anyBillExists = await _db.MaintenanceBills.AnyAsync(b => b.Btno == btNo, ct);
            if (anyBillExists)
                return await UpdateAndSkip(customer, customerUid, "previous bill not exist", ct);
            // No bills at all → new customer, proceed
        }
        else
        {
            // Step 3.3 – Validate previous bill amounts
            if (previousBill.BillAmountInDueDate == null || previousBill.BillAmountAfterDueDate == null)
                return await UpdateAndSkip(customer, customerUid, "wrong previous bill amount", ct);
        }

        // ═══════════════════════════════════════════════════════════════
        // PHASE 4 – GENERATE BILL  (§4)
        // ═══════════════════════════════════════════════════════════════

        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(now);

        // --- Step 4.6 – Rate & Service Tax ---
        decimal maintCharges = 0m;
        decimal taxAmount = 0m;

        // Tariff ignores Block: Project+Category+Size, then fallback All+Category+Size
        var categoryKey = customer.Category ?? customer.PlotStatus;
        MaintenanceTarrif? tariff = null;
        if (!string.IsNullOrWhiteSpace(categoryKey) && !string.IsNullOrWhiteSpace(customer.Size))
        {
            var cat = categoryKey.Trim();
            var sz = customer.Size.Trim();
            var project = customer.Project?.Trim();

            if (!string.IsNullOrWhiteSpace(project))
            {
                tariff = await _db.MaintenanceTarrifs
                    .FirstOrDefaultAsync(t => t.Project == project
                                           && t.Category == cat
                                           && t.Size == sz, ct);
            }

            tariff ??= await _db.MaintenanceTarrifs
                .FirstOrDefaultAsync(t => t.Project == "All"
                                       && t.Category == cat
                                       && t.Size == sz, ct);
        }

        if (tariff == null)
        {
            var msg = $"Tariff not found for {customer.Project} {categoryKey} {customer.Size}";
            return await UpdateAndSkip(customer, customerUid, msg, ct);
        }

        maintCharges = (decimal)tariff.Charges;
        taxAmount = ParseTaxValue(tariff.Tax);

        // --- Step 4.7 – Fine ---
        decimal fine = 0m;
        decimal adjustment = 0m;
        string? fineDept = null;

        if (int.TryParse(billingYear, out int yearInt))
        {
            var fineRecords = await _db.Fine
                .Where(f => f.BTNo == btNo
                          && f.FineMonth == billingMonth
                          && f.FineYear == yearInt
                          && f.FineService == "Maintenance")
                .ToListAsync(ct);

            if (fineRecords.Count > 0)
            {
                var firstFine = fineRecords[0];
                fineDept = FormatFineDept(fineRecords.Select(f => f.Department));
                if (string.Equals(firstFine.FineType, "Adjustment", StringComparison.OrdinalIgnoreCase))
                {
                    adjustment = firstFine.AdjustmentAmount ?? 0m;
                    fine = 0m;
                }
                else
                {
                    fine = fineRecords.Sum(f => f.FineToCharge);
                    if (fine < 0) fine = 0m;
                }
            }
        }

        // --- Step 4.9 / 4.13 – Water & Other (sum all AdditionalCharges rows, Maintenance, matching any customer BT number)
        decimal waterCharges = 0m;
        decimal otherCharges = 0m;
        if (additionalChargeKeyList.Count > 0)
        {
            var additionalRows = await _db.AdditionalCharges
                .Where(a => a.BTNo != null && additionalChargeKeyList.Contains(a.BTNo))
                .ToListAsync(ct);
            var maintenanceRows = additionalRows
                .Where(a => string.Equals(a.ServiceType?.Trim(), "Maintenance", StringComparison.OrdinalIgnoreCase))
                .ToList();
            waterCharges = maintenanceRows
                .Where(a => string.Equals(a.ChargesName?.Trim(), "Water Charges", StringComparison.OrdinalIgnoreCase))
                .Sum(a => a.ChargesAmount ?? 0m);
            otherCharges = maintenanceRows
                .Where(a => string.Equals(a.ChargesName?.Trim(), "Other Charges", StringComparison.OrdinalIgnoreCase))
                .Sum(a => a.ChargesAmount ?? 0m);
        }

        // --- Step 4.12 – Arrears ---
        var (arrears, arrearsDebug) = GetArrears(previousBill);
        var openingArrears = PreviousArrearsHelper.GetApplicableAmount(customer, billingMonth, billingYear);
        arrears += openingArrears;

        // ═══════════════════════════════════════════════════════════════
        // PHASE 5 – CALCULATE BILL  (§5)
        // ═══════════════════════════════════════════════════════════════

        // Step 5.1 – CurrentBill = MaintCharges + Tax + Fine + Water + Other
        decimal currentBill = maintCharges + taxAmount + fine + waterCharges + otherCharges;

        // Step 5.2 – Round to nearest 10  (legacy: Round(currentBill, -1))
        currentBill = RoundToNearest10(currentBill);

        // Step 5.3 – Surcharge base (MaintCharges + Tax only)
        decimal amountSurcharge = maintCharges + taxAmount;

        // Step 5.4 – OverallBill (Amount In Due Date)
        decimal overallBill = Math.Round(currentBill + arrears, 0, MidpointRounding.AwayFromZero);
        overallBill -= adjustment;

        // Step 5.5 – Surcharge (10% of MaintCharges + Tax)
        decimal surcharge = 0m;
        if (amountSurcharge > 0 && overallBill >= 0)
            surcharge = Math.Round(amountSurcharge * 0.10m, 0, MidpointRounding.AwayFromZero);

        // Step 5.6 – LateBill (Amount After Due Date)
        decimal lateBill = overallBill + surcharge;

        var amountInDueInt = (int)Math.Round(overallBill, MidpointRounding.AwayFromZero);
        var surchargeInt = (int)Math.Round(surcharge, MidpointRounding.AwayFromZero);
        var afterDueInt = (int)Math.Round(lateBill, MidpointRounding.AwayFromZero);
        var previousAdvance = await GetPreviousAdvanceAmountAsync(btNo, prevMonth, prevYear, previousBill, ct);
        var afterAdvance = MaintenanceAdvanceAmountApplier.Apply(
            amountInDueInt, surchargeInt, afterDueInt, previousAdvance);

        // Step 4.10 – Invoice No
        string invoiceNo = GenerateInvoiceNo(now, customer.CustomerNo);

        var paymentStatus = afterAdvance.FullyCoveredByAdvance ? "Paid" : "unpaid";
        DateOnly? paymentDate = afterAdvance.FullyCoveredByAdvance ? today : null;
        int? paidAmount = afterAdvance.FullyCoveredByAdvance ? afterAdvance.AmountInDueDate : null;
        int? advanceOnBill = afterAdvance.FullyCoveredByAdvance
            ? afterAdvance.RemainingAdvance
            : (previousAdvance > 0 ? 0 : (int?)null);

        // ═══ Create MaintenanceBill record ═══
        var bill = new MaintenanceBill
        {
            CustomerNo    = customer.CustomerNo,
            CustomerName  = customer.CustomerName,
            Btno          = btNo,
            PlotStatus    = customer.PlotStatus,
            MeterNo       = customer.MeterNo,

            BillingMonth  = billingMonth,
            BillingYear   = billingYear,
            BillingDate   = today,
            IssueDate     = issueDate ?? today,
            DueDate       = dueDate ?? today,
            ValidDate     = validDate ?? today,

            PaymentStatus = paymentStatus,
            PaymentDate   = paymentDate,
            PaidAmount    = paidAmount,
            PaymentMethod = "NA",
            BankDetail    = "NA",
            LastUpdated   = now,

            MaintCharges           = (int)Math.Round(maintCharges, MidpointRounding.AwayFromZero),
            TaxAmount              = (int)Math.Round(taxAmount, MidpointRounding.AwayFromZero),
            Fine                   = (int)Math.Round(fine, MidpointRounding.AwayFromZero),
            FineDept               = fineDept,
            WaterCharges           = (int)Math.Round(waterCharges, MidpointRounding.AwayFromZero),
            OtherCharges           = (int)Math.Round(otherCharges, MidpointRounding.AwayFromZero),
            Arrears                = (int)Math.Round(arrears, MidpointRounding.AwayFromZero),
            BillAmountInDueDate    = afterAdvance.AmountInDueDate,
            BillSurcharge          = afterAdvance.Surcharge,
            BillAmountAfterDueDate = afterAdvance.AmountAfterDueDate,
            AdvanceAmount          = advanceOnBill,

            InvoiceNo = invoiceNo
        };

        // Generation writes to MaintenanceBills.
        _db.MaintenanceBills.Add(bill);

        if (previousAdvance > 0)
            await ClearPreviousAdvanceAmountAsync(btNo, prevMonth, prevYear, ct);

        customer.BillGenerationStatus = MaintenanceBillDuplicateChecker.BuildGeneratedSuccessStatus(billingMonth, billingYear);
        customer.BillStatusMaint = afterAdvance.FullyCoveredByAdvance ? "Paid" : "Unpaid";
        if (openingArrears > 0m)
            PreviousArrearsHelper.MarkApplied(customer);

        await _db.SaveChangesAsync(ct);

        return new MdBillResult
        {
            CustomerUid = customerUid,
            Generated = true,
            Status = customer.BillGenerationStatus,
            DebugInfo = arrearsDebug + (previousAdvance > 0
                ? $" | Advance applied={previousAdvance}, Remaining={afterAdvance.RemainingAdvance}, FullyCovered={afterAdvance.FullyCoveredByAdvance}"
                : "")
        };
    }

    // ───────── Helpers ─────────

    private async Task<int> GetPreviousAdvanceAmountAsync(
        string btNo,
        string prevMonth,
        string prevYear,
        MaintenanceBill? previousBill,
        CancellationToken ct)
    {
        // Prefer MaintenanceBills (payment source of truth); Comparison can stay unpaid after payment.
        if (previousBill != null)
        {
            return ResolveCarryForwardAdvance(
                previousBill.AdvanceAmount,
                previousBill.PaidAmount,
                previousBill.BillAmountInDueDate,
                previousBill.BillAmountAfterDueDate,
                previousBill.PaymentStatus);
        }

        var comparison = await _db.MBillComparisons
            .AsNoTracking()
            .Where(b => b.Btno == btNo && b.BillingMonth == prevMonth && b.BillingYear == prevYear)
            .OrderByDescending(b => b.Uid)
            .Select(b => new
            {
                b.AdvanceAmount,
                b.PaidAmount,
                b.BillAmountInDueDate,
                b.BillAmountAfterDueDate,
                b.PaymentStatus
            })
            .FirstOrDefaultAsync(ct);

        if (comparison == null)
            return 0;

        return ResolveCarryForwardAdvance(
            comparison.AdvanceAmount,
            comparison.PaidAmount,
            comparison.BillAmountInDueDate,
            comparison.BillAmountAfterDueDate,
            comparison.PaymentStatus);
    }

    /// <summary>
    /// Paid with Surcharge must not treat (Paid - InDue) as advance — that gap is the surcharge.
    /// Only true overpayment or an explicitly stored AdvanceAmount carries forward.
    /// </summary>
    private static int ResolveCarryForwardAdvance(
        int? advanceAmount,
        int? paidAmount,
        int? billAmountInDueDate,
        int? billAmountAfterDueDate,
        string? paymentStatus)
    {
        if (string.IsNullOrWhiteSpace(paymentStatus))
            return 0;

        var paid = paidAmount ?? 0;
        var inDue = billAmountInDueDate ?? 0;
        var afterDue = billAmountAfterDueDate ?? 0;
        var status = paymentStatus.Trim();
        var statusKey = new string(status
            .ToLowerInvariant()
            .Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '_')
            .ToArray());

        // Paid with Surcharge: customer paid the after-due bill. Surcharge is NOT advance.
        if (statusKey.Contains("paidwithsurcharge", StringComparison.Ordinal))
        {
            var owed = afterDue > 0 ? afterDue : inDue;
            return paid > owed ? paid - owed : 0;
        }

        if (advanceAmount.HasValue && advanceAmount.Value > 0)
            return advanceAmount.Value;

        if (inDue <= 0 || paid <= inDue)
            return 0;

        if (status.Equals("Paid", StringComparison.OrdinalIgnoreCase))
        {
            if (afterDue > inDue && paid <= afterDue)
                return 0;
            return paid - inDue;
        }

        var isPartial = status.Contains("Partial", StringComparison.OrdinalIgnoreCase)
            || status.Contains("Parital", StringComparison.OrdinalIgnoreCase);
        return isPartial ? paid - inDue : 0;
    }

    private async Task ClearPreviousAdvanceAmountAsync(
        string btNo, string prevMonth, string prevYear, CancellationToken ct)
    {
        var comparisonRows = await _db.MBillComparisons
            .Where(b => b.Btno == btNo && b.BillingMonth == prevMonth && b.BillingYear == prevYear)
            .Where(b => b.AdvanceAmount != null && b.AdvanceAmount > 0)
            .ToListAsync(ct);
        foreach (var row in comparisonRows)
            row.AdvanceAmount = 0;

        var maintRows = await _db.MaintenanceBills
            .Where(b => b.Btno == btNo && b.BillingMonth == prevMonth && b.BillingYear == prevYear)
            .Where(b => b.AdvanceAmount != null && b.AdvanceAmount > 0)
            .ToListAsync(ct);
        foreach (var row in maintRows)
            row.AdvanceAmount = 0;
    }

    private static (decimal arrears, string debugInfo) GetArrears(MaintenanceBill? previousBill)
    {
        if (previousBill == null)
            return (0m, "No previous bill → Arrears=0");

        string status = (previousBill.PaymentStatus ?? "").Trim();

        var statusKey = new string(status
            .ToLowerInvariant()
            .Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '_')
            .ToArray());
        var isPaid = statusKey == "paid"
            || statusKey == "paidwithsurcharge"
            || (statusKey.StartsWith("paidwith", StringComparison.Ordinal)
                && !statusKey.Contains("partial", StringComparison.Ordinal)
                && !statusKey.Contains("parital", StringComparison.Ordinal));
        if (isPaid)
            return (0m, $"PrevBill status='{status}' → Arrears=0");

        if (string.IsNullOrWhiteSpace(status)
            || status.Equals("unpaid", StringComparison.OrdinalIgnoreCase))
        {
            decimal amt = (decimal)(previousBill.BillAmountAfterDueDate ?? 0);
            return (amt, $"PrevBill status='{status}' → Arrears=BillAmountAfterDueDate={amt}");
        }

        if (status.Equals("partially paid", StringComparison.OrdinalIgnoreCase)
            || status.Equals("paritally paid", StringComparison.OrdinalIgnoreCase)
            || status.Replace(" ", "", StringComparison.OrdinalIgnoreCase)
                .Contains("partial", StringComparison.OrdinalIgnoreCase))
        {
            var billed    = previousBill.BillAmountInDueDate ?? 0;
            var paid      = previousBill.PaidAmount       ?? 0;
            var remaining = billed - paid;
            var arrears   = remaining < 0 ? 0m : (decimal)remaining;
            return (arrears,
                $"PrevBill status='{status}' | BillAmountInDueDate={billed} | PaidAmount={paid} | Remaining={remaining} → Arrears={arrears}");
        }

        return (0m, $"PrevBill status='{status}' (unrecognised) → Arrears=0");
    }

    private static decimal RoundToNearest10(decimal value)
    {
        return Math.Round(value / 10m, 0, MidpointRounding.AwayFromZero) * 10m;
    }

    private static (string month, string year) GetPreviousMonthYear(string currentMonth, string currentYear)
    {
        int idx = Array.IndexOf(Months, currentMonth);
        if (idx == -1 || !int.TryParse(currentYear, out int year))
            return (currentMonth, currentYear);

        int prevIdx  = idx == 0 ? 11 : idx - 1;
        int prevYear = idx == 0 ? year - 1 : year;
        return (Months[prevIdx], prevYear.ToString());
    }

    private static decimal ParseTaxValue(string? taxString)
    {
        if (string.IsNullOrWhiteSpace(taxString)) return 0m;
        string cleaned = taxString.Trim().TrimEnd('%').Trim();
        return decimal.TryParse(cleaned, out decimal val) ? val : 0m;
    }

    private static string GenerateInvoiceNo(DateTime now, string? customerNo)
    {
        string datePart = now.ToString("yyyyMM");
        string cust = string.IsNullOrWhiteSpace(customerNo) ? "00000" : customerNo.Trim();
        string lastFive = cust.Length >= 5 ? cust[^5..] : cust.PadLeft(5, '0');
        return $"{datePart}{lastFive}";
    }

    private static string? FormatFineDept(IEnumerable<string?> departments)
    {
        var names = departments
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Select(d => d!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (names.Count == 0)
            return null;

        var joined = string.Join(", ", names);
        return joined.Length <= 100 ? joined : joined[..100];
    }

    private async Task<MdBillResult> UpdateAndSkip(
        CustomersMaintenance customer, int uid, string status, CancellationToken ct)
    {
        customer.BillGenerationStatus = status;
        await _db.SaveChangesAsync(ct);
        return Skipped(uid, status);
    }

    private static MdBillResult Skipped(int uid, string status) =>
        new() { CustomerUid = uid, Generated = false, Status = status };
}
