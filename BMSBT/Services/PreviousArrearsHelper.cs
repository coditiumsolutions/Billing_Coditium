using BMSBT.Models;

namespace BMSBT.Services;

/// <summary>
/// One-time customer opening arrears applied only for a matching billing month/year.
/// </summary>
public static class PreviousArrearsHelper
{
    /// <summary>
    /// Returns PreviousArrears when not yet applied and month/year match the bill period; otherwise 0.
    /// </summary>
    public static decimal GetApplicableAmount(
        CustomersMaintenance customer,
        string? billingMonth,
        string? billingYear)
    {
        if (customer.PreviousArrearsApplied)
            return 0m;

        if (!customer.PreviousArrears.HasValue || customer.PreviousArrears.Value <= 0m)
            return 0m;

        if (string.IsNullOrWhiteSpace(customer.PreviousArrearsMonth)
            || string.IsNullOrWhiteSpace(customer.PreviousArrearsYear)
            || string.IsNullOrWhiteSpace(billingMonth)
            || string.IsNullOrWhiteSpace(billingYear))
        {
            return 0m;
        }

        var monthOk = MaintenanceBillDuplicateChecker.MonthVariants(billingMonth)
            .Any(m => string.Equals(m, customer.PreviousArrearsMonth.Trim(), StringComparison.OrdinalIgnoreCase));

        var yearOk = MaintenanceBillDuplicateChecker.YearVariants(billingYear)
            .Any(y => string.Equals(y, customer.PreviousArrearsYear.Trim(), StringComparison.OrdinalIgnoreCase));

        return monthOk && yearOk ? customer.PreviousArrears.Value : 0m;
    }

    /// <summary>
    /// Marks opening arrears consumed so they are not added again on later months / regenerates.
    /// </summary>
    public static void MarkApplied(CustomersMaintenance customer)
    {
        customer.PreviousArrearsApplied = true;
    }

    /// <summary>
    /// When operator edits amount/month/year, clear Applied so the new values can be used once.
    /// </summary>
    public static void ResetAppliedIfProfileChanged(
        CustomersMaintenance entity,
        decimal? newAmount,
        string? newMonth,
        string? newYear)
    {
        var amountChanged = (entity.PreviousArrears ?? 0m) != (newAmount ?? 0m);
        var monthChanged = !string.Equals(
            entity.PreviousArrearsMonth?.Trim(),
            newMonth?.Trim(),
            StringComparison.OrdinalIgnoreCase);
        var yearChanged = !string.Equals(
            entity.PreviousArrearsYear?.Trim(),
            newYear?.Trim(),
            StringComparison.OrdinalIgnoreCase);

        if (amountChanged || monthChanged || yearChanged)
            entity.PreviousArrearsApplied = false;
    }
}
