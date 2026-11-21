using BMSBT.Models;

namespace BMSBT.Services;

public interface IEBillComparisonArchiveService
{
    Task EnsureSchemaAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Copy comparison bill to EBill_ComparisonArchived, then delete from EBill_Comparison.
    /// Does not modify ElectricityBills.
    /// </summary>
    Task<EBillComparisonArchived> ArchiveAndRemoveAsync(
        EBillComparison liveBill,
        string cancelledBy,
        string? reason = null,
        CancellationToken cancellationToken = default);
}
