using BMSBT.Models;

namespace BMSBT.Services;

public interface IMaintenanceBillArchiveService
{
    Task EnsureSchemaAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Copies the live bill into MaintenanceBillsArchived, removes matching live
    /// MaintenanceBills + MBill_Comparison rows for that BT/period.
    /// </summary>
    Task<MaintenanceBillArchived> ArchiveAndRemoveAsync(
        MaintenanceBill liveBill,
        string cancelledBy,
        string? reason = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// When only a comparison row exists (no live MaintenanceBills row).
    /// </summary>
    Task<MaintenanceBillArchived> ArchiveComparisonAndRemoveAsync(
        MBillComparison comparisonBill,
        string cancelledBy,
        string? reason = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// One-time style cleanup: move any live rows already marked Cancelled into the archive.
    /// </summary>
    Task<int> MigrateExistingCancelledAsync(CancellationToken cancellationToken = default);
}
