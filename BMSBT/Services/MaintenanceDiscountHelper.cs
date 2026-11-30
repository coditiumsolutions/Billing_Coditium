using System.Globalization;
using BMSBT.Models;

namespace BMSBT.Services;

/// <summary>
/// Shared discount matching/application for maintenance bill generation
/// (MaintenanceNew GenerateBill and MaintenanceBillInsertService).
/// </summary>
public static class MaintenanceDiscountHelper
{
    public sealed class DiscountApplication
    {
        public decimal MaintCharges { get; init; }
        public decimal TaxAmount { get; init; }
        public decimal WaterCharges { get; init; }
        public decimal OtherCharges { get; init; }
        public decimal Arrears { get; init; }
        public decimal OverallDiscount { get; init; }
        public bool HasOverallBillDiscount { get; init; }
    }

    public static DiscountApplication Apply(
        IEnumerable<Adjustment> adjustments,
        string? billingMonth,
        string? billingYear,
        decimal maintCharges,
        decimal taxAmount,
        decimal waterCharges,
        decimal otherCharges,
        decimal arrears)
    {
        var applicable = adjustments
            .Where(a => AppliesToBillingPeriod(a, billingMonth, billingYear))
            .ToList();

        decimal overallDiscount = 0m;
        bool hasOverallBillDiscount = false;

        foreach (var adj in applicable)
        {
            var sign = GetAdjustmentSign(adj.DiscountName);
            if (sign == 0)
                continue;

            var title = (adj.DiscountTitle ?? string.Empty).Trim();
            if (title.Length == 0)
                continue;

            if (IsOverallBill(title))
            {
                // Bill total base (charges + tax + water + other + positive arrears).
                var baseTotal = maintCharges + taxAmount + waterCharges + otherCharges + Math.Max(arrears, 0m);
                var delta = ResolveAdjustmentDelta(adj, baseTotal);
                overallDiscount -= sign * delta;
                hasOverallBillDiscount = true;
                continue;
            }

            if (TitleMatches(title, "Maintenance Charges"))
            {
                var delta = ResolveAdjustmentDelta(adj, maintCharges);
                maintCharges = ClampNonNegative(maintCharges + (sign * delta));
            }
            else if (TitleMatches(title, "Water Charges"))
            {
                var delta = ResolveAdjustmentDelta(adj, waterCharges);
                waterCharges = ClampNonNegative(waterCharges + (sign * delta));
            }
            else if (TitleMatches(title, "Other Charges"))
            {
                var delta = ResolveAdjustmentDelta(adj, otherCharges);
                otherCharges = ClampNonNegative(otherCharges + (sign * delta));
            }
        }

        // Keep arrears unchanged; Overall Bill only reduces the bill total amount.
        return new DiscountApplication
        {
            MaintCharges = maintCharges,
            TaxAmount = taxAmount,
            WaterCharges = waterCharges,
            OtherCharges = otherCharges,
            Arrears = arrears,
            OverallDiscount = overallDiscount,
            HasOverallBillDiscount = hasOverallBillDiscount
        };
    }

    public static bool AppliesToBillingPeriod(Adjustment adj, string? billingMonth, string? billingYear)
    {
        if (!TryGetBillingPeriodStart(billingMonth, billingYear, out var billPeriod))
        {
            var freqMissing = string.IsNullOrWhiteSpace(adj.Frequency);
            return freqMissing && !adj.DiscountStartDate.HasValue && !adj.DiscountEndDate.HasValue;
        }

        var frequency = (adj.Frequency ?? string.Empty).Trim();
        bool isOneTime = frequency.Equals("One Time", StringComparison.OrdinalIgnoreCase);
        bool isMonthly = frequency.Equals("Monthly", StringComparison.OrdinalIgnoreCase);

        DateTime? rangeStart = adj.DiscountStartDate.HasValue
            ? new DateTime(adj.DiscountStartDate.Value.Year, adj.DiscountStartDate.Value.Month, 1)
            : null;
        DateTime? rangeEnd = adj.DiscountEndDate.HasValue
            ? new DateTime(adj.DiscountEndDate.Value.Year, adj.DiscountEndDate.Value.Month, 1)
            : null;

        if (isOneTime)
        {
            if (!rangeStart.HasValue)
                return false;

            var end = rangeEnd ?? rangeStart.Value;
            return billPeriod >= rangeStart.Value && billPeriod <= end;
        }

        if (isMonthly)
        {
            if (!rangeStart.HasValue)
                return false;

            if (billPeriod < rangeStart.Value)
                return false;

            if (rangeEnd.HasValue && billPeriod > rangeEnd.Value)
                return false;

            return true;
        }

        // Legacy rows without Frequency.
        if (!rangeStart.HasValue && !rangeEnd.HasValue)
            return true;

        if (rangeStart.HasValue && billPeriod < rangeStart.Value)
            return false;
        if (rangeEnd.HasValue && billPeriod > rangeEnd.Value)
            return false;

        return true;
    }

    public static bool TryGetBillingPeriodStart(string? billingMonth, string? billingYear, out DateTime billPeriod)
    {
        billPeriod = default;
        if (string.IsNullOrWhiteSpace(billingMonth) || string.IsNullOrWhiteSpace(billingYear))
            return false;

        if (!int.TryParse(billingYear.Trim(), out var year) || year < 2000 || year > 2100)
            return false;

        var monthRaw = billingMonth.Trim();
        int month;
        if (int.TryParse(monthRaw, out var monthNum) && monthNum is >= 1 and <= 12)
        {
            month = monthNum;
        }
        else if (DateTime.TryParseExact(
                     monthRaw,
                     "MMMM",
                     CultureInfo.InvariantCulture,
                     DateTimeStyles.AllowWhiteSpaces,
                     out var parsedMonth))
        {
            month = parsedMonth.Month;
        }
        else if (DateTime.TryParseExact(
                     monthRaw,
                     "MMM",
                     CultureInfo.InvariantCulture,
                     DateTimeStyles.AllowWhiteSpaces,
                     out var parsedAbbrev))
        {
            month = parsedAbbrev.Month;
        }
        else
        {
            return false;
        }

        billPeriod = new DateTime(year, month, 1);
        return true;
    }

    private static int GetAdjustmentSign(string? adjustmentName)
    {
        // New Discount form always stores DiscountName = "Discount".
        // Treat blank as Discount so amount still applies.
        if (string.IsNullOrWhiteSpace(adjustmentName))
            return -1;

        var name = adjustmentName.Trim();
        if (name.Equals("Discount", StringComparison.OrdinalIgnoreCase))
            return -1;
        if (name.Equals("Addition", StringComparison.OrdinalIgnoreCase))
            return 1;
        return 0;
    }

    private static bool IsOverallBill(string title) =>
        title.Equals("Overall Bill", StringComparison.OrdinalIgnoreCase)
        || title.Equals("Overallo Bill", StringComparison.OrdinalIgnoreCase)
        || title.Replace(" ", "", StringComparison.OrdinalIgnoreCase)
            .Equals("OverallBill", StringComparison.OrdinalIgnoreCase);

    private static bool TitleMatches(string title, string headName) =>
        string.Equals(title, headName, StringComparison.OrdinalIgnoreCase);

    private static decimal ResolveAdjustmentDelta(Adjustment adj, decimal currentHeadAmount)
    {
        var amount = adj.DiscountAmount.HasValue
            ? (decimal)adj.DiscountAmount.Value
            : (decimal)adj.DiscountTax;

        if (string.Equals(adj.DiscountType?.Trim(), "Percentage", StringComparison.OrdinalIgnoreCase))
            return currentHeadAmount * amount / 100m;
        return amount;
    }

    private static decimal ClampNonNegative(decimal value) => value < 0m ? 0m : value;
}
