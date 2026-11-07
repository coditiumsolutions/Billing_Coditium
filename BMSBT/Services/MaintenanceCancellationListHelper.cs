using BMSBT.Models;
using Microsoft.EntityFrameworkCore;

namespace BMSBT.Services;

/// <summary>
/// Shared exclusion helpers for bill generation and report queries.
/// Prefer injecting <see cref="IMaintenanceCancellationListService"/> in DI-aware code.
/// Call EnsureSchema at startup so these queries succeed.
/// </summary>
public static class MaintenanceCancellationListHelper
{
    public static HashSet<string> GetActiveBtNoSet(BmsbtContext db)
    {
        var rows = db.MaintenanceCancellationLists.AsNoTracking()
            .Where(x => x.IsActive)
            .Select(x => new { x.BTNo, x.BTNoMaintenance })
            .ToList();

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            if (!string.IsNullOrWhiteSpace(row.BTNo))
                set.Add(row.BTNo.Trim());
            if (!string.IsNullOrWhiteSpace(row.BTNoMaintenance))
                set.Add(row.BTNoMaintenance.Trim());
        }

        return set;
    }

    public static bool IsCancelled(BmsbtContext db, CustomersMaintenance customer)
    {
        var keys = MaintenanceBillDuplicateChecker.CollectCustomerBtKeys(customer);
        if (keys.Count == 0)
            return false;

        var cancelled = GetActiveBtNoSet(db);
        return keys.Any(k => cancelled.Contains(k));
    }

    public static bool IsCancelled(BmsbtContext db, string? btNo)
    {
        if (string.IsNullOrWhiteSpace(btNo))
            return false;

        var key = btNo.Trim();
        return db.MaintenanceCancellationLists.AsNoTracking()
            .Any(x => x.IsActive &&
                      (x.BTNo == key || (x.BTNoMaintenance != null && x.BTNoMaintenance == key)));
    }

    /// <summary>
    /// Exclude customers whose BTNo / BTNoMaintenance is on the active cancellation list.
    /// </summary>
    public static IQueryable<CustomersMaintenance> WhereNotOnCancellationList(
        this IQueryable<CustomersMaintenance> query,
        BmsbtContext db)
    {
        var cancelled = db.MaintenanceCancellationLists.AsNoTracking()
            .Where(x => x.IsActive)
            .Select(x => x.BTNo);

        var cancelledAlt = db.MaintenanceCancellationLists.AsNoTracking()
            .Where(x => x.IsActive && x.BTNoMaintenance != null && x.BTNoMaintenance != "")
            .Select(x => x.BTNoMaintenance!);

        return query.Where(c =>
            (c.BTNo == null || !cancelled.Contains(c.BTNo)) &&
            (c.BTNoMaintenance == null || !cancelled.Contains(c.BTNoMaintenance)) &&
            (c.BTNo == null || !cancelledAlt.Contains(c.BTNo)) &&
            (c.BTNoMaintenance == null || !cancelledAlt.Contains(c.BTNoMaintenance)));
    }

    /// <summary>
    /// Exclude live maintenance bills whose Btno is on the active cancellation list (for reports).
    /// </summary>
    public static IQueryable<MaintenanceBill> WhereBtNotOnCancellationList(
        this IQueryable<MaintenanceBill> query,
        BmsbtContext db)
    {
        var cancelled = db.MaintenanceCancellationLists.AsNoTracking()
            .Where(x => x.IsActive)
            .Select(x => x.BTNo);

        var cancelledAlt = db.MaintenanceCancellationLists.AsNoTracking()
            .Where(x => x.IsActive && x.BTNoMaintenance != null && x.BTNoMaintenance != "")
            .Select(x => x.BTNoMaintenance!);

        return query.Where(b =>
            b.Btno == null ||
            (!cancelled.Contains(b.Btno) && !cancelledAlt.Contains(b.Btno)));
    }
}
