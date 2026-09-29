namespace BMSBT.Services;

/// <summary>
/// Applies previous-bill AdvanceAmount against a newly calculated maintenance bill.
/// </summary>
public static class MaintenanceAdvanceAmountApplier
{
    public readonly record struct Result(
        int AmountInDueDate,
        int Surcharge,
        int AmountAfterDueDate,
        int RemainingAdvance);

    /// <summary>
    /// If previousAdvance &gt;= amountInDueDate:
    /// remainingAdvance = previousAdvance - amountInDueDate; amounts become 0.
    /// If previousAdvance &lt; amountInDueDate:
    /// amountInDueDate is reduced by previousAdvance; surcharge stays (normal 10% of charges+tax);
    /// amountAfterDueDate = reducedInDue + surcharge; remainingAdvance = 0.
    /// </summary>
    public static Result Apply(int amountInDueDate, int surcharge, int amountAfterDueDate, int previousAdvance)
    {
        if (previousAdvance <= 0)
            return new Result(amountInDueDate, surcharge, amountAfterDueDate, 0);

        if (previousAdvance >= amountInDueDate)
        {
            return new Result(
                AmountInDueDate: 0,
                Surcharge: 0,
                AmountAfterDueDate: 0,
                RemainingAdvance: previousAdvance - amountInDueDate);
        }

        var reducedInDue = amountInDueDate - previousAdvance;
        return new Result(
            AmountInDueDate: reducedInDue,
            Surcharge: surcharge,
            AmountAfterDueDate: reducedInDue + surcharge,
            RemainingAdvance: 0);
    }
}
