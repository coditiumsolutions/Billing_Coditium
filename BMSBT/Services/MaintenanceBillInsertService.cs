using BMSBT.DTO;
using BMSBT.Models;
using Microsoft.EntityFrameworkCore;

namespace BMSBT.Services;

/// <summary>
/// Isolated service for generating maintenance bills into dbo.MaintenanceBills.
/// Does not depend on MaintenanceNew controllers or views.
/// </summary>
public interface IMaintenanceBillInsertService
{
    Task<MaintenanceBill> CreateAsync(MaintenanceBillCreateDto dto, CancellationToken cancellationToken = default);
}

public class MaintenanceBillInsertService : IMaintenanceBillInsertService
{
    private readonly BmsbtContext _dbContext;

    // Constants for billing calculations
    private const decimal SURCHARGE_PERCENTAGE = 0.10m; // 10% surcharge

    /// <summary>Written to CustomersMaintenance.BillGenerationStatus when no tariff match is found.</summary>
    public const string SizeNotDefinedStatus = "Size not defined";

    public MaintenanceBillInsertService(BmsbtContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<MaintenanceBill> CreateAsync(MaintenanceBillCreateDto dto, CancellationToken cancellationToken = default)
    {
        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(now);

        var btKeys = new List<string?> { dto.BTNo };
        if (dto.BtNosForAdditionalChargeLookup != null)
            btKeys.AddRange(dto.BtNosForAdditionalChargeLookup);
        if (MaintenanceCancellationListHelper.IsCancelled(_dbContext, dto.BTNo)
            || btKeys.Any(k => MaintenanceCancellationListHelper.IsCancelled(_dbContext, k)))
        {
            throw new InvalidOperationException(
                $"BTNo '{dto.BTNo}' is on the Cancellation List and cannot be billed.");
        }

        var categoryKey = dto.Category ?? dto.PlotStatus ?? dto.PlotType;
        decimal maintCharges;
        decimal taxAmount;
        var usedDiscountOverrideRates = false;

        // Discount supersedes tariff when BTNo has positive BillAmount/Taxamount override rates.
        var discountOverride = await LookupDiscountOverrideRatesAsync(
            dto.BTNo,
            dto.BtNosForAdditionalChargeLookup,
            dto.BillingMonth,
            dto.BillingYear,
            cancellationToken);

        if (discountOverride != null)
        {
            maintCharges = discountOverride.Value.MaintCharges;
            taxAmount = discountOverride.Value.TaxAmount;
            usedDiscountOverrideRates = true;
        }
        else if (IsNoSize(dto.Size))
        {
            // NoSize without Discount BillAmount/Taxamount cannot use tariff.
            throw new InvalidOperationException(SizeNotDefinedStatus);
        }
        else
        {
            // Tariff lookup ignores Block: Project+Category+Size, then fallback All+Category+Size
            MaintenanceTarrif? tariff = LookupTariff(dto.Project, categoryKey, dto.Size);

            if (tariff == null)
                throw new InvalidOperationException(SizeNotDefinedStatus);

            maintCharges = (decimal)tariff.Charges;
            taxAmount = ParseTaxValue(tariff.Tax);
        }

        // Carry forward arrears / negative previous AmountInDueDate credit
        decimal arrears = 0;
        decimal fineToChargeSum = 0;
        string? fineDept = null;
        decimal waterCharges = 0;
        decimal otherCharges = 0;
        PreviousBillSnapshot? previousBill = null;

        if (!string.IsNullOrEmpty(dto.BillingMonth) && !string.IsNullOrEmpty(dto.BillingYear) && !string.IsNullOrEmpty(dto.BTNo))
        {
            var (prevMonth, prevYear) = GetPreviousMonthYear(dto.BillingMonth, dto.BillingYear);
            previousBill = await GetPreviousBillSnapshotAsync(dto.BTNo, prevMonth, prevYear, cancellationToken);

            // Fine = FineAmount - WaivedAmount (per Fine row), then sum remaining onto the bill
            // FineDept = Fine.Department when present
            if (int.TryParse(dto.BillingYear, out int currentYearInt))
            {
                var fineRows = await _dbContext.Fine
                    .AsNoTracking()
                    .Where(f => f.BTNo == dto.BTNo &&
                               f.FineMonth == dto.BillingMonth &&
                               f.FineYear == currentYearInt &&
                               f.FineService == "Maintenance")
                    .Select(f => new
                    {
                        FineAmount = f.FineAmount ?? 0,
                        WaivedAmount = f.WaivedAmount ?? 0,
                        f.Department
                    })
                    .ToListAsync(cancellationToken);

                fineToChargeSum = fineRows.Sum(f =>
                {
                    var remaining = (decimal)f.FineAmount - f.WaivedAmount;
                    return remaining > 0m ? remaining : 0m;
                });

                fineDept = FormatFineDept(fineRows.Select(f => f.Department));
            }
        }

        // AdditionalCharges: sum all rows for Maintenance service, matched by BTNo (and optional alternate BT numbers)
        var chargeBtKeys = BuildAdditionalChargeBtNoKeys(dto);
        if (chargeBtKeys.Count > 0)
        {
            var additionalRows = await _dbContext.AdditionalCharges
                .Where(a => a.BTNo != null && chargeBtKeys.Contains(a.BTNo))
                .ToListAsync(cancellationToken);

            var maintenanceRows = additionalRows
                .Where(a => string.Equals(a.ServiceType?.Trim(), "Maintenance", StringComparison.OrdinalIgnoreCase))
                .ToList();

            waterCharges = maintenanceRows
                .Where(a => ChargeNameEquals(a.ChargesName, "Water Charges"))
                .Sum(a => (decimal)(a.ChargesAmountInt ?? 0));
            otherCharges = maintenanceRows
                .Where(a => ChargeNameEquals(a.ChargesName, "Other Charges"))
                .Sum(a => (decimal)(a.ChargesAmountInt ?? 0));
        }

        // Apply Adjustments (Discount / Addition) for matching BTNo + Month/Year + Frequency.
        // Skipped when Discount BillAmount/Taxamount already superseded tariff rates.
        // Arrears are finalized later; Overall Bill zeros arrears then and reduces bill total.
        decimal overallDiscount = 0m;
        if (!usedDiscountOverrideRates)
        {
            var discountResult = await ApplyBtAdjustmentsAsync(
                dto.BTNo,
                dto.BtNosForAdditionalChargeLookup,
                dto.BillingMonth,
                dto.BillingYear,
                maintCharges,
                taxAmount,
                waterCharges,
                otherCharges,
                cancellationToken);
            maintCharges = discountResult.MaintCharges;
            taxAmount = discountResult.TaxAmount;
            waterCharges = discountResult.WaterCharges;
            otherCharges = discountResult.OtherCharges;
            overallDiscount = discountResult.OverallDiscount;
        }

        int billAmountInDueDate;
        int billSurcharge;
        int billAmountAfterDueDate;
        int? billAdvanceAmount = null;
        string paymentStatus = "unpaid";
        DateOnly? paymentDate = null;
        int? paidAmount = null;
        int arrearsInt;

        // Scenario: previous month Partially Paid with Arrears < 0 (credit) and PaidAmount > 0
        // CustomerPreviouslyPaid = (-Arrears) + PaidAmount
        // CustomerPreviousRemaining = CustomerPreviouslyPaid - PrevMaintCharges - PrevTaxAmount
        // Note: Arrears >= 0 Partially Paid uses due-date based remaining (see CalculateArrearsFromPreviousBill).
        if (previousBill != null
            && IsPartiallyPaidStatus(previousBill.PaymentStatus)
            && previousBill.Arrears < 0m
            && (previousBill.PaidAmount ?? 0) > 0)
        {
            decimal customerPreviouslyPaid =
                (-1m * previousBill.Arrears) + (previousBill.PaidAmount ?? 0);
            decimal customerPreviousRemaining =
                customerPreviouslyPaid - previousBill.MaintCharges - previousBill.TaxAmount;

            decimal currentTotalBill = maintCharges + taxAmount;

            if (customerPreviousRemaining > 0m)
            {
                if (customerPreviousRemaining >= currentTotalBill)
                {
                    // Remaining covers this month Maint+Tax; leftover becomes AdvanceAmount.
                    decimal leftoverAdvance = customerPreviousRemaining - currentTotalBill;
                    var currentTotalInt = (int)Math.Round(currentTotalBill, MidpointRounding.AwayFromZero);
                    billAmountInDueDate = currentTotalInt;
                    billSurcharge = 0;
                    billAmountAfterDueDate = currentTotalInt;
                    billAdvanceAmount = (int)Math.Round(leftoverAdvance, MidpointRounding.AwayFromZero);
                    paymentStatus = "Paid";
                    paymentDate = dto.BillingDate ?? today;
                    paidAmount = currentTotalInt;
                    arrearsInt = 0;
                }
                else
                {
                    // Remaining > 0 but less than Maint+Tax: reduce AmountInDue by the credit.
                    // Overall Bill: arrears forced to 0; discount reduces overall amount only.
                    decimal inDueDecimal =
                        currentTotalBill - customerPreviousRemaining
                        + fineToChargeSum + waterCharges + otherCharges
                        - overallDiscount;
                    billAmountInDueDate = (int)Math.Round(ClampNonNegative(inDueDecimal), MidpointRounding.AwayFromZero);

                    decimal surchargeDecimal = currentTotalBill * SURCHARGE_PERCENTAGE;
                    billSurcharge = (int)Math.Round(surchargeDecimal, MidpointRounding.AwayFromZero);
                    billAmountAfterDueDate = billAmountInDueDate + billSurcharge;
                    billAdvanceAmount = 0;
                    arrearsInt = 0;
                    paymentStatus = "unpaid";
                }
            }
            else if (customerPreviousRemaining < 0m)
            {
                // Remaining shortfall becomes Arrears; Overall Bill only reduces bill total.
                arrearsInt = (int)Math.Round(customerPreviousRemaining, MidpointRounding.AwayFromZero);
                decimal inDueDecimal =
                    currentTotalBill + customerPreviousRemaining
                    + fineToChargeSum + waterCharges + otherCharges
                    - overallDiscount;
                billAmountInDueDate = (int)Math.Round(ClampNonNegative(inDueDecimal), MidpointRounding.AwayFromZero);

                decimal surchargeDecimal = currentTotalBill * SURCHARGE_PERCENTAGE;
                billSurcharge = (int)Math.Round(surchargeDecimal, MidpointRounding.AwayFromZero);
                billAmountAfterDueDate = billAmountInDueDate + billSurcharge;
                paymentStatus = "unpaid";
            }
            else
            {
                // Remaining exactly 0 — generate a normal current bill with no carried arrears/advance.
                var billingCalculations = CalculateBillingAmounts(
                    maintCharges, taxAmount, 0m, fineToChargeSum, waterCharges, otherCharges, overallDiscount);
                billAmountInDueDate = billingCalculations.BillAmountInDueDate;
                billSurcharge = billingCalculations.BillSurcharge;
                billAmountAfterDueDate = billingCalculations.BillAmountAfterDueDate;
                arrearsInt = 0;
                paymentStatus = "unpaid";
            }
        }
        // Special case: last month AmountInDueDate is negative AND PaymentStatus is Unpaid only.
        else if (previousBill != null
            && previousBill.BillAmountInDueDate < 0
            && IsUnpaidStatus(previousBill.PaymentStatus))
        {
            // CurrentTotalBill = MaintenanceCharges + TaxAmount
            decimal currentTotalBill = maintCharges + taxAmount;
            // Arrears = (lastMonth.AmountInDueDate * -1) - CurrentTotalBill
            decimal arrearsBalance = (previousBill.BillAmountInDueDate * -1m) - currentTotalBill;

            if (arrearsBalance >= 0)
            {
                // Credit covers this month: AdvanceAmount = remaining credit, mark Paid.
                var currentTotalInt = (int)Math.Round(currentTotalBill, MidpointRounding.AwayFromZero);
                billAmountInDueDate = currentTotalInt;
                billSurcharge = 0;
                billAmountAfterDueDate = currentTotalInt;
                billAdvanceAmount = (int)Math.Round(arrearsBalance, MidpointRounding.AwayFromZero);
                paymentStatus = "Paid";
                paymentDate = dto.BillingDate ?? today;
                paidAmount = currentTotalInt;
                arrearsInt = previousBill.BillAmountInDueDate; // preserve previous negative amount for audit
            }
            else
            {
                decimal remainingDue = -arrearsBalance;

                // In-due = remaining + fine + water + other (credit already netted into remaining)
                decimal inDueDecimal = remainingDue + fineToChargeSum + waterCharges + otherCharges - overallDiscount;
                billAmountInDueDate = (int)Math.Round(ClampNonNegative(inDueDecimal), MidpointRounding.AwayFromZero);

                // Normal surcharge = 10% of (Maint + Tax)
                decimal surchargeDecimal = (maintCharges + taxAmount) * SURCHARGE_PERCENTAGE;
                billSurcharge = (int)Math.Round(surchargeDecimal, MidpointRounding.AwayFromZero);
                billAmountAfterDueDate = billAmountInDueDate + billSurcharge;
                arrearsInt = previousBill.BillAmountInDueDate;
                paymentStatus = "unpaid";
            }
        }
        else
        {
            if (previousBill != null)
            {
                arrears = CalculateArrearsFromPreviousBill(
                    previousBill.PaymentStatus,
                    previousBill.BillAmountInDueDate,
                    previousBill.PaidAmount,
                    previousBill.BillAmountAfterDueDate,
                    previousBill.Arrears,
                    previousBill.PaymentDate,
                    previousBill.DueDate);
            }

            // Overall Bill discount reduces bill total only; arrears stay as calculated.
            var billingCalculations = CalculateBillingAmounts(
                maintCharges, taxAmount, arrears, fineToChargeSum, waterCharges, otherCharges, overallDiscount);

            var previousAdvance = 0;
            if (!string.IsNullOrEmpty(dto.BillingMonth) && !string.IsNullOrEmpty(dto.BillingYear) && !string.IsNullOrEmpty(dto.BTNo))
            {
                var (prevMonth, prevYear) = GetPreviousMonthYear(dto.BillingMonth, dto.BillingYear);
                previousAdvance = await GetPreviousAdvanceAmountAsync(dto.BTNo, prevMonth, prevYear, cancellationToken);
            }

            var afterAdvance = MaintenanceAdvanceAmountApplier.Apply(
                billingCalculations.BillAmountInDueDate,
                billingCalculations.BillSurcharge,
                billingCalculations.BillAmountAfterDueDate,
                previousAdvance);

            billAmountInDueDate = afterAdvance.AmountInDueDate;
            billSurcharge = afterAdvance.Surcharge;
            billAmountAfterDueDate = afterAdvance.AmountAfterDueDate;
            arrearsInt = (int)Math.Round(arrears, MidpointRounding.AwayFromZero);

            if (afterAdvance.FullyCoveredByAdvance)
            {
                // AdvancePayment >= AmountInDueDate → remaining advance on next bill, status Paid
                billAdvanceAmount = afterAdvance.RemainingAdvance > 0 ? afterAdvance.RemainingAdvance : 0;
                paymentStatus = "Paid";
                paymentDate = dto.BillingDate ?? today;
                paidAmount = billAmountInDueDate;
            }
            else
            {
                // AdvancePayment < AmountInDueDate (or none) → remaining unpaid bill, AdvanceAmount = 0
                billAdvanceAmount = previousAdvance > 0 ? 0 : null;
                paymentStatus = "unpaid";
            }

            if (previousAdvance > 0 && !string.IsNullOrEmpty(dto.BTNo) && !string.IsNullOrEmpty(dto.BillingMonth) && !string.IsNullOrEmpty(dto.BillingYear))
            {
                var (prevMonth, prevYear) = GetPreviousMonthYear(dto.BillingMonth, dto.BillingYear);
                await ClearPreviousAdvanceAmountAsync(dto.BTNo, prevMonth, prevYear, cancellationToken);
            }
        }

        // One-time customer Previous Arrears for matching billing month/year.
        var openingArrears = await ApplyOpeningPreviousArrearsAsync(
            dto.BTNo,
            dto.BtNosForAdditionalChargeLookup,
            dto.BillingMonth,
            dto.BillingYear,
            cancellationToken);
        if (openingArrears > 0m)
        {
            var openingInt = (int)Math.Round(openingArrears, MidpointRounding.AwayFromZero);
            arrearsInt += openingInt;
            billAmountInDueDate += openingInt;
            billAmountAfterDueDate += openingInt;
        }

        var bill = new MaintenanceBill
        {
            // Customer mapping
            CustomerNo = dto.CustomerNo,
            CustomerName = dto.CustomerName,
            Btno = dto.BTNo,
            PlotStatus = dto.PlotStatus,
            MeterNo = dto.MeterNo,

            // Billing period (optional, can be null if caller doesn't provide)
            BillingMonth = dto.BillingMonth,
            BillingYear = dto.BillingYear,

            // Tariff-based values (dynamically calculated from MaintenanceTarrif table)
            // Cast decimal to int to match database column types
            MaintCharges = (int)Math.Round(maintCharges, MidpointRounding.AwayFromZero),
            TaxAmount = (int)Math.Round(taxAmount, MidpointRounding.AwayFromZero),

            // Billing calculations
            BillAmountInDueDate = billAmountInDueDate,
            BillSurcharge = billSurcharge,
            BillAmountAfterDueDate = billAmountAfterDueDate,
            AdvanceAmount = billAdvanceAmount,
            Arrears = arrearsInt,
            Fine = (int)Math.Round(fineToChargeSum, MidpointRounding.AwayFromZero),
            FineDept = fineDept,
            OtherCharges = (int)Math.Round(otherCharges, MidpointRounding.AwayFromZero),
            WaterCharges = (int)Math.Round(waterCharges, MidpointRounding.AwayFromZero),

            // Dates
            BillingDate = dto.BillingDate ?? today,
            IssueDate = dto.IssueDate ?? today,
            DueDate = dto.DueDate ?? today,
            ValidDate = dto.ValidDate ?? today,

            PaymentStatus = paymentStatus,
            PaymentDate = paymentDate,
            PaidAmount = paidAmount,
            PaymentMethod = "NA",
            BankDetail = "NA",

            LastUpdated = now,

            InvoiceNo = GenerateInvoiceNo(now, dto.CustomerNo),

            History = !string.IsNullOrWhiteSpace(dto.GenStatus)
                ? MaintenanceBillDuplicateChecker.FormatBillGenStatusHistory(dto.GenStatus)
                : null
        };

        // Generation writes to MaintenanceBills.
        _dbContext.MaintenanceBills.Add(bill);

        await _dbContext.SaveChangesAsync(cancellationToken);

        return bill;
    }

    /// <summary>
    /// Looks up MaintenanceTarrif by Project + Category + Size.
    /// If not found, retries with Project = "All" + Category + Size.
    /// Block is not used for tariff matching.
    /// </summary>
    private MaintenanceTarrif? LookupTariff(string? project, string? category, string? size)
    {
        if (string.IsNullOrWhiteSpace(category) || string.IsNullOrWhiteSpace(size))
            return null;

        var cat = category.Trim();
        var sz = size.Trim();

        if (!string.IsNullOrWhiteSpace(project))
        {
            var p = project.Trim();
            var byProject = _dbContext.MaintenanceTarrifs
                .FirstOrDefault(t =>
                    t.Project == p &&
                    t.Category == cat &&
                    t.Size == sz);
            if (byProject != null)
                return byProject;
        }

        return _dbContext.MaintenanceTarrifs
            .FirstOrDefault(t =>
                t.Project == "All" &&
                t.Category == cat &&
                t.Size == sz);
    }

    /// <summary>
    /// Calculates billing amounts based on maintenance charges, tax amount, arrears, fine, and additional charges.
    /// Per Requirement:
    /// BillAmountInDueDate = Charges + Tax + Arrears + Fine + Water + Other
    /// BillSurcharge = (Charges + Tax) * 10 / 100
    /// BillAmountAfterDueDate = BillAmountInDueDate + BillSurcharge
    /// </summary>
    private static BillingCalculations CalculateBillingAmounts(
        decimal maintCharges,
        decimal taxAmount,
        decimal arrears = 0,
        decimal fine = 0,
        decimal water = 0,
        decimal other = 0,
        decimal overallDiscount = 0)
    {
        // Step 1: Calculate BillAmountInDueDate = Charges + Tax + Arrears + Fine + Water + Other - Overall Discount
        decimal inDueDateDecimal = maintCharges + taxAmount + arrears + fine + water + other - overallDiscount;
        int billAmountInDueDate = (int)Math.Round(ClampNonNegative(inDueDateDecimal), MidpointRounding.AwayFromZero);

        // Step 2: Calculate Bill Surcharge = 10% of (Charges + Tax) -- Surcharge is usually on the base charges+tax
        decimal baseChargesAndTax = maintCharges + taxAmount;
        decimal surchargeDecimal = baseChargesAndTax * SURCHARGE_PERCENTAGE;
        int billSurcharge = (int)Math.Round(surchargeDecimal, MidpointRounding.AwayFromZero);

        // Step 3: Calculate BillAmountAfterDueDate = BillAmountInDueDate + BillSurcharge
        int billAmountAfterDueDate = billAmountInDueDate + billSurcharge;

        return new BillingCalculations
        {
            BillAmountInDueDate = billAmountInDueDate,
            BillSurcharge = billSurcharge,
            BillAmountAfterDueDate = billAmountAfterDueDate
        };
    }

    private sealed class PreviousBillSnapshot
    {
        public int BillAmountInDueDate { get; init; }
        public int? BillAmountAfterDueDate { get; init; }
        public int? PaidAmount { get; init; }
        public string? PaymentStatus { get; init; }
        public decimal Arrears { get; init; }
        public decimal MaintCharges { get; init; }
        public decimal TaxAmount { get; init; }
        public DateOnly? PaymentDate { get; init; }
        public DateOnly? DueDate { get; init; }
    }

    private async Task<PreviousBillSnapshot?> GetPreviousBillSnapshotAsync(
        string btNo, string prevMonth, string prevYear, CancellationToken cancellationToken)
    {
        // Prefer MaintenanceBills (where payments are saved). MBill_Comparison often stays
        // unpaid after payment → wrongly carried BillAmountAfterDueDate as next-month arrears
        // (e.g. BTLC-17527 Sep Paid on live, unpaid on Comparison → Oct Arrears=5775).
        var prevMaint = await _dbContext.MaintenanceBills
            .AsNoTracking()
            .Where(b => b.Btno == btNo && b.BillingMonth == prevMonth && b.BillingYear == prevYear)
            .OrderByDescending(b => b.Uid)
            .Select(b => new PreviousBillSnapshot
            {
                BillAmountInDueDate = b.BillAmountInDueDate ?? 0,
                BillAmountAfterDueDate = b.BillAmountAfterDueDate,
                PaidAmount = b.PaidAmount,
                PaymentStatus = b.PaymentStatus,
                Arrears = b.Arrears ?? 0,
                MaintCharges = b.MaintCharges ?? 0,
                TaxAmount = b.TaxAmount ?? 0,
                PaymentDate = b.PaymentDate,
                DueDate = b.DueDate
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (prevMaint != null)
            return prevMaint;

        return await _dbContext.MBillComparisons
            .AsNoTracking()
            .Where(b => b.Btno == btNo && b.BillingMonth == prevMonth && b.BillingYear == prevYear)
            .OrderByDescending(b => b.Uid)
            .Select(b => new PreviousBillSnapshot
            {
                BillAmountInDueDate = b.BillAmountInDueDate ?? 0,
                BillAmountAfterDueDate = b.BillAmountAfterDueDate,
                PaidAmount = b.PaidAmount,
                PaymentStatus = b.PaymentStatus,
                Arrears = b.Arrears ?? 0m,
                MaintCharges = b.MaintCharges ?? 0m,
                TaxAmount = b.TaxAmount ?? 0,
                PaymentDate = b.PaymentDate,
                DueDate = b.DueDate
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static bool IsUnpaidStatus(string? paymentStatus)
    {
        if (string.IsNullOrWhiteSpace(paymentStatus))
            return true; // treat empty like unpaid

        return paymentStatus.Trim().Equals("unpaid", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Fetches arrears from the previous month's bill.
    /// Prefers MBill_Comparison, then MaintenanceBills.
    /// Paid / Paid with Surcharge → 0;
    /// Unpaid / empty → BillAmountAfterDueDate (only when AmountInDueDate &gt;= 0);
    /// Partially Paid (Arrears &gt;= 0):
    ///   PaymentDate &gt; DueDate → max(AmountAfterDueDate - PaidAmount, 0);
    ///   else (paid on/before due, or dates missing) → max(AmountInDueDate - PaidAmount, 0).
    /// Negative AmountInDueDate / negative Arrears credit paths are handled separately in CreateAsync.
    /// </summary>
    private async Task<decimal> GetArrearsAmountAsync(string btNo, string prevMonth, string prevYear, CancellationToken cancellationToken)
    {
        var prev = await GetPreviousBillSnapshotAsync(btNo, prevMonth, prevYear, cancellationToken);
        if (prev == null)
            return 0m;

        return CalculateArrearsFromPreviousBill(
            prev.PaymentStatus,
            prev.BillAmountInDueDate,
            prev.PaidAmount,
            prev.BillAmountAfterDueDate,
            prev.Arrears,
            prev.PaymentDate,
            prev.DueDate);
    }

    /// <summary>
    /// Carry-forward arrears from previous bill payment status.
    /// </summary>
    private static decimal CalculateArrearsFromPreviousBill(
        string? paymentStatus,
        int? billAmountInDueDate,
        int? paidAmount,
        int? billAmountAfterDueDate,
        decimal previousArrears = 0m,
        DateOnly? paymentDate = null,
        DateOnly? dueDate = null)
    {
        var status = (paymentStatus ?? string.Empty).Trim();
        var inDue = billAmountInDueDate ?? 0;

        // Negative previous AmountInDueDate is handled by the special credit path in CreateAsync.
        if (inDue < 0)
            return 0m;

        if (IsPaidStatus(status))
            return 0m;

        // Soft-cancelled prior bills must not create arrears on the next bill.
        if (MaintenanceBillDuplicateChecker.IsCancelledStatus(status))
            return 0m;

        if (IsPartiallyPaidStatus(status))
        {
            // Credit / negative-arrears path is handled separately in CreateAsync.
            if (previousArrears < 0m)
                return 0m;

            var paid = paidAmount ?? 0;
            var paidAfterDue = paymentDate.HasValue
                && dueDate.HasValue
                && paymentDate.Value > dueDate.Value;

            // After due date → remaining of after-due amount; on/before due → remaining of in-due amount.
            var billed = paidAfterDue
                ? (billAmountAfterDueDate ?? inDue)
                : inDue;
            var remaining = billed - paid;
            return remaining < 0 ? 0m : remaining;
        }

        if (string.IsNullOrWhiteSpace(status)
            || status.Equals("unpaid", StringComparison.OrdinalIgnoreCase))
        {
            return billAmountAfterDueDate ?? 0m;
        }

        return 0m;
    }

    private static bool IsPartiallyPaidStatus(string? paymentStatus)
    {
        if (string.IsNullOrWhiteSpace(paymentStatus))
            return false;

        // Normalize: collapse spaces / hyphens so "Partially Paid", "partially-paid", "paritally paid" all match
        var status = new string(paymentStatus
            .Trim()
            .ToLowerInvariant()
            .Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '_')
            .ToArray());

        return status.Contains("partial", StringComparison.Ordinal)
            || status.Contains("parital", StringComparison.Ordinal); // legacy typo "paritally"
    }

    private async Task<int> GetPreviousAdvanceAmountAsync(string btNo, string prevMonth, string prevYear, CancellationToken cancellationToken)
    {
        // Prefer MaintenanceBills (payment source of truth), then MBill_Comparison.
        // Stored AdvanceAmount or true overpayment only — never surcharge (Paid - InDue when Paid with Surcharge).
        var maint = await _dbContext.MaintenanceBills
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
            .FirstOrDefaultAsync(cancellationToken);

        if (maint != null)
        {
            return ResolveCarryForwardAdvance(
                maint.AdvanceAmount,
                maint.PaidAmount,
                maint.BillAmountInDueDate,
                maint.BillAmountAfterDueDate,
                maint.PaymentStatus);
        }

        var comparison = await _dbContext.MBillComparisons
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
            .FirstOrDefaultAsync(cancellationToken);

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
    /// Carry-forward advance for next month.
    /// Paid / Paid with Surcharge must NOT treat (PaidAmount - AmountInDueDate) as advance —
    /// that gap is the surcharge when paid after due, not customer credit.
    /// Only true overpayment (or an explicitly stored AdvanceAmount from Advance Paid) carries forward.
    /// </summary>
    private static int ResolveCarryForwardAdvance(
        int? advanceAmount,
        int? paidAmount,
        int? billAmountInDueDate,
        int? billAmountAfterDueDate,
        string? paymentStatus)
    {
        var paid = paidAmount ?? 0;
        var inDue = billAmountInDueDate ?? 0;
        var afterDue = billAmountAfterDueDate ?? 0;

        // Paid with Surcharge: customer paid the after-due bill. Surcharge is NOT advance.
        if (IsPaidWithSurchargeStatus(paymentStatus))
        {
            var owed = afterDue > 0 ? afterDue : inDue;
            return paid > owed ? paid - owed : 0;
        }

        // Explicit Advance Paid leftover (status usually saved as Paid with AdvanceAmount set).
        if (advanceAmount.HasValue && advanceAmount.Value > 0)
            return advanceAmount.Value;

        if (inDue <= 0 || paid <= inDue)
            return 0;

        // Plain Paid: do not treat payment of the surcharge band as advance.
        // Only amount above after-due (or above in-due when there is no surcharge) is credit.
        if (IsExactPaidStatus(paymentStatus))
        {
            if (afterDue > inDue && paid <= afterDue)
                return 0;
            return paid - inDue;
        }

        if (IsPartiallyPaidStatus(paymentStatus))
            return paid - inDue;

        return 0;
    }

    private static bool IsPaidWithSurchargeStatus(string? paymentStatus)
    {
        if (string.IsNullOrWhiteSpace(paymentStatus))
            return false;

        var status = new string(paymentStatus
            .Trim()
            .ToLowerInvariant()
            .Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '_')
            .ToArray());

        return status.Contains("paidwithsurcharge", StringComparison.Ordinal)
               || status == "paidwithsurcharge";
    }

    private static bool IsExactPaidStatus(string? paymentStatus)
    {
        if (string.IsNullOrWhiteSpace(paymentStatus))
            return false;

        return paymentStatus.Trim().Equals("paid", StringComparison.OrdinalIgnoreCase);
    }

    private async Task ClearPreviousAdvanceAmountAsync(string btNo, string prevMonth, string prevYear, CancellationToken cancellationToken)
    {
        var comparisonRows = await _dbContext.MBillComparisons
            .Where(b => b.Btno == btNo && b.BillingMonth == prevMonth && b.BillingYear == prevYear)
            .Where(b => b.AdvanceAmount != null && b.AdvanceAmount > 0)
            .ToListAsync(cancellationToken);
        foreach (var row in comparisonRows)
            row.AdvanceAmount = 0;

        var maintRows = await _dbContext.MaintenanceBills
            .Where(b => b.Btno == btNo && b.BillingMonth == prevMonth && b.BillingYear == prevYear)
            .Where(b => b.AdvanceAmount != null && b.AdvanceAmount > 0)
            .ToListAsync(cancellationToken);
        foreach (var row in maintRows)
            row.AdvanceAmount = 0;
    }

    private static List<string> BuildAdditionalChargeBtNoKeys(MaintenanceBillCreateDto dto)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(dto.BTNo))
            keys.Add(dto.BTNo.Trim());
        if (dto.BtNosForAdditionalChargeLookup != null)
        {
            foreach (var s in dto.BtNosForAdditionalChargeLookup)
            {
                if (!string.IsNullOrWhiteSpace(s))
                    keys.Add(s.Trim());
            }
        }

        return keys.ToList();
    }

    private static bool ChargeNameEquals(string? chargesName, string expected) =>
        string.Equals(chargesName?.Trim(), expected, StringComparison.OrdinalIgnoreCase);

    private static bool IsNoSize(string? size) =>
        !string.IsNullOrWhiteSpace(size)
        && size.Contains("NoSize", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// When Discount has positive BillAmount and Taxamount for the BTNo (and period matches),
    /// those values supersede tariff MaintCharges/Tax (prefer BillingType = Maintenance; latest id).
    /// BillAmount=0 and Taxamount=0 are ignored so normal DiscountAmount rules can apply.
    /// </summary>
    private async Task<(decimal MaintCharges, decimal TaxAmount)?> LookupDiscountOverrideRatesAsync(
        string? btNo,
        IEnumerable<string>? alternateBtNos,
        string? billingMonth,
        string? billingYear,
        CancellationToken cancellationToken)
    {
        var keys = BuildAdjustmentBtKeys(btNo, alternateBtNos);
        if (keys.Count == 0)
            return null;

        var rows = await _dbContext.Adjustments
            .AsNoTracking()
            .Where(a => a.BTNo != null
                        && keys.Contains(a.BTNo)
                        && a.BillAmount != null
                        && a.Taxamount != null
                        && (a.BillAmount > 0 || a.Taxamount > 0))
            .OrderByDescending(a => a.AdjustmentId)
            .ToListAsync(cancellationToken);

        rows = rows
            .Where(a => MaintenanceDiscountHelper.AppliesToBillingPeriod(a, billingMonth, billingYear))
            .ToList();

        if (rows.Count == 0)
            return null;

        var row = rows.FirstOrDefault(a =>
                       string.Equals(a.BillingType?.Trim(), "Maintenance", StringComparison.OrdinalIgnoreCase))
                   ?? rows[0];

        return (
            MaintCharges: row.BillAmount!.Value,
            TaxAmount: row.Taxamount!.Value);
    }

    /// <summary>
    /// Loads Adjustments for BTNo + BillingType Maintenance that apply to the bill Month/Year.
    /// </summary>
    private async Task<MaintenanceDiscountHelper.DiscountApplication> ApplyBtAdjustmentsAsync(
        string? btNo,
        IEnumerable<string>? alternateBtNos,
        string? billingMonth,
        string? billingYear,
        decimal maintCharges,
        decimal taxAmount,
        decimal waterCharges,
        decimal otherCharges,
        CancellationToken cancellationToken)
    {
        var keys = BuildAdjustmentBtKeys(btNo, alternateBtNos);
        if (keys.Count == 0)
        {
            return new MaintenanceDiscountHelper.DiscountApplication
            {
                MaintCharges = maintCharges,
                TaxAmount = taxAmount,
                WaterCharges = waterCharges,
                OtherCharges = otherCharges,
                Arrears = 0m,
                OverallDiscount = 0m
            };
        }

        var adjustments = await _dbContext.Adjustments
            .AsNoTracking()
            .Where(a => keys.Contains(a.BTNo)
                        && a.BillingType != null
                        && a.BillingType.Trim().ToLower() == "maintenance")
            .ToListAsync(cancellationToken);

        return MaintenanceDiscountHelper.Apply(
            adjustments,
            billingMonth,
            billingYear,
            maintCharges,
            taxAmount,
            waterCharges,
            otherCharges,
            arrears: 0m);
    }

    private static HashSet<string> BuildAdjustmentBtKeys(string? btNo, IEnumerable<string>? alternateBtNos)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(btNo))
            keys.Add(btNo.Trim());
        if (alternateBtNos != null)
        {
            foreach (var s in alternateBtNos)
            {
                if (!string.IsNullOrWhiteSpace(s))
                    keys.Add(s.Trim());
            }
        }

        return keys;
    }

    private async Task<decimal> ApplyOpeningPreviousArrearsAsync(
        string? btNo,
        IEnumerable<string>? alternateBtNos,
        string? billingMonth,
        string? billingYear,
        CancellationToken cancellationToken)
    {
        var keys = BuildAdjustmentBtKeys(btNo, alternateBtNos);
        if (keys.Count == 0)
            return 0m;

        var customer = await _dbContext.CustomersMaintenance
            .FirstOrDefaultAsync(c =>
                    (c.BTNo != null && keys.Contains(c.BTNo))
                    || (c.BTNoMaintenance != null && keys.Contains(c.BTNoMaintenance)),
                cancellationToken);

        if (customer == null)
            return 0m;

        var opening = PreviousArrearsHelper.GetApplicableAmount(customer, billingMonth, billingYear);
        if (opening <= 0m)
            return 0m;

        PreviousArrearsHelper.MarkApplied(customer);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return opening;
    }

    private static decimal ClampNonNegative(decimal value) => value < 0m ? 0m : value;

    private static bool IsPaidStatus(string? paymentStatus)
    {
        if (string.IsNullOrWhiteSpace(paymentStatus))
            return false;

        // Normalize so "Paid", "Paid with Surcharge", "Paid With Surcharge" all match.
        var status = new string(paymentStatus
            .Trim()
            .ToLowerInvariant()
            .Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '_')
            .ToArray());

        if (status.Contains("partial", StringComparison.Ordinal)
            || status.Contains("parital", StringComparison.Ordinal)
            || status == "unpaid")
            return false;

        return status == "paid"
            || status == "paidwithsurcharge"
            || status.StartsWith("paidwith", StringComparison.Ordinal);
    }

    /// <summary>
    /// Helper to calculate the previous month and year.
    /// </summary>
    private (string month, string year) GetPreviousMonthYear(string currentMonth, string currentYear)
    {
        var months = new[] { "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December" };
        int monthIdx = Array.IndexOf(months, currentMonth);
        
        // If month not found in standard list, return current as fallback
        if (monthIdx == -1) return (currentMonth, currentYear);

        if (!int.TryParse(currentYear, out int year)) return (currentMonth, currentYear);

        int prevMonthIdx = monthIdx == 0 ? 11 : monthIdx - 1;
        int prevYear = monthIdx == 0 ? year - 1 : year;

        return (months[prevMonthIdx], prevYear.ToString());
    }

    /// <summary>
    /// Helper class to hold billing calculation results.
    /// </summary>
    private class BillingCalculations
    {
        public int BillAmountInDueDate { get; set; }
        public int BillSurcharge { get; set; }
        public int BillAmountAfterDueDate { get; set; }
    }

    /// <summary>
    /// Parses Tax string value to decimal.
    /// Handles percentage strings (e.g., "15%" -> 15) or numeric strings.
    /// Returns default value of 0 if parsing fails.
    /// </summary>
    private static decimal ParseTaxValue(string? taxString)
    {
        if (string.IsNullOrWhiteSpace(taxString))
        {
            return 0m; // Safe default
        }

        // Remove percentage sign if present
        var cleaned = taxString.Trim().TrimEnd('%').Trim();

        // Try parsing as decimal
        if (decimal.TryParse(cleaned, out decimal taxDecimal))
        {
            return taxDecimal;
        }

        // If all parsing fails, return safe default
        return 0m;
    }

    private static string GenerateInvoiceNo(DateTime now, string? customerNo)
    {
        // Per Requirement: YYYYMM + Last 5 digits of CUSTOMERNO
        // Example: 202601 + 22306 = 20260122306
        var datePart = now.ToString("yyyyMM");
        var cust = string.IsNullOrWhiteSpace(customerNo) ? "00000" : customerNo.Trim();
        
        // Get last 5 digits of customerNo
        var lastFive = cust.Length >= 5 ? cust[^5..] : cust.PadLeft(5, '0');
        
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
}

