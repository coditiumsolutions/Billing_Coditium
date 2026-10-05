namespace BMSBT.Services;

/// <summary>
/// Applies previous-bill AdvanceAmount against a newly calculated maintenance bill.
/// Field: AdvanceAmount (Advance Payment).
/// </summary>
public static class MaintenanceAdvanceAmountApplier
{
    public readonly record struct Result(
        int AmountInDueDate,
        int Surcharge,
        int AmountAfterDueDate,
        int RemainingAdvance,
        bool FullyCoveredByAdvance);

    /// <summary>
    /// If previousAdvance &gt;= amountInDueDate:
    /// remainingAdvance = previousAdvance - amountInDueDate;
    /// keep AmountInDueDate; surcharge = 0; afterDue = AmountInDueDate; FullyCoveredByAdvance = true (caller sets Paid).
    /// If previousAdvance &lt; amountInDueDate:
    /// amountInDueDate is reduced by previousAdvance; surcharge stays (normal 10% of charges+tax);
    /// amountAfterDueDate = reducedInDue + surcharge; remainingAdvance = 0; FullyCoveredByAdvance = false (Unpaid).
    /// </summary>
    public static Result Apply(int amountInDueDate, int surcharge, int amountAfterDueDate, int previousAdvance)
    {
        if (previousAdvance <= 0)
            return new Result(amountInDueDate, surcharge, amountAfterDueDate, 0, false);

        if (previousAdvance >= amountInDueDate)
        {
            return new Result(
                AmountInDueDate: amountInDueDate,
                Surcharge: 0,
                AmountAfterDueDate: amountInDueDate,
                RemainingAdvance: previousAdvance - amountInDueDate,
                FullyCoveredByAdvance: true);
        }

        var reducedInDue = amountInDueDate - previousAdvance;
        return new Result(
            AmountInDueDate: reducedInDue,
            Surcharge: surcharge,
            AmountAfterDueDate: reducedInDue + surcharge,
            RemainingAdvance: 0,
            FullyCoveredByAdvance: false);
    }
}
