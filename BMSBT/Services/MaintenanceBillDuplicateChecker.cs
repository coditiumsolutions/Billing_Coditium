using BMSBT.Models;
using Microsoft.EntityFrameworkCore;

namespace BMSBT.Services;

/// <summary>
/// Central duplicate policy: a maintenance bill is considered already generated when
/// a row exists in <c>MBill_Comparison</c> for the same BT number (including alternate
/// maintenance BT), billing month, and billing year — allowing common month/year format differences.
/// </summary>
public static class MaintenanceBillDuplicateChecker
{
    private static readonly string[] MonthNames =
    {
        "January", "February", "March", "April", "May", "June",
        "July", "August", "September", "October", "November", "December"
    };

    /// <summary>
    /// All BT numbers on the customer record that may appear on <see cref="MaintenanceBill.Btno"/>.
    /// </summary>
    public static IReadOnlyList<string> CollectCustomerBtKeys(CustomersMaintenance customer)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(customer.BTNo))
            set.Add(customer.BTNo.Trim());
        if (!string.IsNullOrWhiteSpace(customer.BTNoMaintenance))
            set.Add(customer.BTNoMaintenance.Trim());
        return set.ToList();
    }

    /// <summary>
    /// Month strings that should be treated as the same period (e.g. March, 3, 03).
    /// </summary>
    public static IReadOnlyList<string> MonthVariants(string? month)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(month))
            return set.ToList();

        var m = month.Trim();
        set.Add(m);

        if (int.TryParse(m, out int num) && num is >= 1 and <= 12)
        {
            set.Add(num.ToString());
            set.Add(num.ToString("D2"));
            set.Add(MonthNames[num - 1]);
            return set.ToList();
        }

        for (int i = 0; i < 12; i++)
        {
            if (MonthNames[i].Equals(m, StringComparison.OrdinalIgnoreCase))
            {
                set.Add(MonthNames[i]);
                set.Add((i + 1).ToString());
                set.Add((i + 1).ToString("D2"));
                break;
            }
        }

        return set.ToList();
    }

    public static IReadOnlyList<string> YearVariants(string? year)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(year))
            return set.ToList();

        var y = year.Trim();
        set.Add(y);
        if (int.TryParse(y, out int yi))
            set.Add(yi.ToString());
        return set.ToList();
    }

    /// <summary>
    /// Human-readable month for status text (e.g. March).
    /// </summary>
    public static string ToDisplayMonth(string? month)
    {
        if (string.IsNullOrWhiteSpace(month))
            return "";

        var m = month.Trim();
        if (int.TryParse(m, out int num) && num is >= 1 and <= 12)
            return MonthNames[num - 1];

        for (int i = 0; i < 12; i++)
        {
            if (MonthNames[i].Equals(m, StringComparison.OrdinalIgnoreCase))
                return MonthNames[i];
        }

        return m;
    }

    public static string BuildAlreadyGeneratedStatus(string? billingMonth, string? billingYear)
    {
        var displayMonth = ToDisplayMonth(billingMonth);
        var y = string.IsNullOrWhiteSpace(billingYear) ? "" : billingYear.Trim();
        return $"Bill Already Generated for {displayMonth} {y}".TrimEnd();
    }

    /// <summary>
    /// Shown in <see cref="Models.CustomersMaintenance.BillGenerationStatus"/> after a successful insert for the period.
    /// </summary>
    public static string BuildGeneratedSuccessStatus(string? billingMonth, string? billingYear)
    {
        var displayMonth = ToDisplayMonth(billingMonth);
        var y = string.IsNullOrWhiteSpace(billingYear) ? "" : billingYear.Trim();
        return $"Generated {displayMonth} {y}".Trim();
    }

    /// <summary>Gen status when a bill was created with Allow duplicate for an existing billing period.</summary>
    public const string DuplicateBillGenStatus = "Duplicate Bill";

    private const string BillGenStatusHistoryPrefix = "GenStatus=";

    public static string FormatBillGenStatusHistory(string genStatus) =>
        $"{BillGenStatusHistoryPrefix}{genStatus.Trim()}";

    /// <summary>Reads per-bill gen status from MaintenanceBills.History; otherwise null.</summary>
    public static string? TryGetGenStatusFromBillHistory(string? history)
    {
        if (string.IsNullOrWhiteSpace(history))
            return null;

        var t = history.Trim();
        if (!t.StartsWith(BillGenStatusHistoryPrefix, StringComparison.OrdinalIgnoreCase))
            return null;

        var value = t.Substring(BillGenStatusHistoryPrefix.Length).Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    /// <summary>
    /// Case-insensitive BT match after trim (cannot be expressed in a single EF-translatable predicate).
    /// </summary>
    private static bool BtnoMatchesAnyKey(string? dbBtno, IReadOnlyList<string> btKeys)
    {
        if (string.IsNullOrWhiteSpace(dbBtno))
            return false;

        var trimmed = dbBtno.Trim();
        foreach (var k in btKeys)
        {
            if (string.IsNullOrWhiteSpace(k))
                continue;
            if (string.Equals(trimmed, k.Trim(), StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>
    /// True when a row already exists in <c>MaintenanceBills</c> for the same BT number(s),
    /// billing month, and billing year (month/year format variants allowed).
    /// </summary>
    public static bool BillExists(
        BmsbtContext db,
        IReadOnlyList<string> btKeys,
        string billingMonth,
        string billingYear)
    {
        if (btKeys == null || btKeys.Count == 0)
            return false;

        var months = MonthVariants(billingMonth);
        var years = YearVariants(billingYear);
        if (months.Count == 0 || years.Count == 0)
            return false;

        var monthSet = months.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var yearArray = years.ToArray();

        // Filter by year in SQL (translates to IN). Month + BT matched in memory for format variants.
        // Cancelled bills do not count as duplicates so the period can be regenerated.
        var rows = db.MaintenanceBills.AsNoTracking()
            .Where(b => b.BillingYear != null && yearArray.Contains(b.BillingYear))
            .Select(b => new { b.Btno, b.BillingMonth, b.PaymentStatus })
            .ToList();

        return rows.Any(r =>
            !IsCancelledStatus(r.PaymentStatus) &&
            r.BillingMonth != null &&
            monthSet.Contains(r.BillingMonth) &&
            BtnoMatchesAnyKey(r.Btno, btKeys));
    }

    public static async Task<bool> BillExistsAsync(
        BmsbtContext db,
        IReadOnlyList<string> btKeys,
        string billingMonth,
        string billingYear,
        CancellationToken cancellationToken = default)
    {
        if (btKeys == null || btKeys.Count == 0)
            return false;

        var months = MonthVariants(billingMonth);
        var years = YearVariants(billingYear);
        if (months.Count == 0 || years.Count == 0)
            return false;

        var monthSet = months.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var yearArray = years.ToArray();

        var rows = await db.MaintenanceBills.AsNoTracking()
            .Where(b => b.BillingYear != null && yearArray.Contains(b.BillingYear))
            .Select(b => new { b.Btno, b.BillingMonth, b.PaymentStatus })
            .ToListAsync(cancellationToken);

        return rows.Any(r =>
            !IsCancelledStatus(r.PaymentStatus) &&
            r.BillingMonth != null &&
            monthSet.Contains(r.BillingMonth) &&
            BtnoMatchesAnyKey(r.Btno, btKeys));
    }

    /// <summary>Soft-cancelled bills are ignored for duplicate / arrears carry-forward.</summary>
    public static bool IsCancelledStatus(string? paymentStatus) =>
        string.Equals(paymentStatus?.Trim(), "Cancelled", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Builds an <see cref="MBillComparison"/> row from a newly created <see cref="MaintenanceBill"/>.
    /// </summary>
    public static MBillComparison ToComparisonRow(MaintenanceBill bill)
    {
        return new MBillComparison
        {
            InvoiceNo = bill.InvoiceNo,
            CustomerNo = bill.CustomerNo,
            CustomerName = bill.CustomerName,
            PlotStatus = bill.PlotStatus,
            MeterNo = bill.MeterNo,
            Btno = bill.Btno,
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
            LastUpdated = bill.LastUpdated,
            MaintCharges = bill.MaintCharges,
            BillAmountInDueDate = bill.BillAmountInDueDate,
            BillSurcharge = bill.BillSurcharge,
            BillAmountAfterDueDate = bill.BillAmountAfterDueDate,
            Arrears = bill.Arrears,
            History = bill.History,
            TaxAmount = bill.TaxAmount,
            Fine = bill.Fine,
            FineDept = bill.FineDept,
            OtherCharges = bill.OtherCharges,
            WaterCharges = bill.WaterCharges,
            PaidAmount = bill.PaidAmount,
            AdvanceAmount = bill.AdvanceAmount
        };
    }
}
