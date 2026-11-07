using BMSBT.Models;

namespace BMSBT.Services;

public interface IMaintenanceCancellationListService
{
    Task EnsureSchemaAsync(CancellationToken cancellationToken = default);

    Task<HashSet<string>> GetActiveBtNoSetAsync(CancellationToken cancellationToken = default);

    Task<bool> IsCancelledAsync(IEnumerable<string?> btKeys, CancellationToken cancellationToken = default);

    Task<bool> IsCancelledAsync(CustomersMaintenance customer, CancellationToken cancellationToken = default);

    Task<(bool Ok, string Message, MaintenanceCancellationList? Entry)> AddAsync(
        CustomersMaintenance customer,
        string cancelledBy,
        string? reason = null,
        CancellationToken cancellationToken = default);

    Task<(bool Ok, string Message)> AddByBtNoAsync(
        string btNo,
        string cancelledBy,
        string? reason = null,
        CancellationToken cancellationToken = default);

    Task<(bool Ok, string Message)> ReactivateAsync(
        int uid,
        string reactivatedBy,
        CancellationToken cancellationToken = default);

    IQueryable<MaintenanceCancellationList> ActiveEntries();
}
