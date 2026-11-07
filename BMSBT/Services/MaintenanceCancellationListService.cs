using BMSBT.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BMSBT.Services;

public class MaintenanceCancellationListService : IMaintenanceCancellationListService
{
    public const string TableName = "MaintenanceCancellationList";

    private readonly BmsbtContext _db;
    private readonly string _connectionString;

    public MaintenanceCancellationListService(BmsbtContext db, IConfiguration configuration)
    {
        _db = db;
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
    }

    public async Task EnsureSchemaAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            IF OBJECT_ID(N'[dbo].[MaintenanceCancellationList]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[MaintenanceCancellationList](
                    [Uid] int IDENTITY(1,1) NOT NULL,
                    [BTNo] nvarchar(50) NOT NULL,
                    [BTNoMaintenance] nvarchar(50) NULL,
                    [CustomerNo] nvarchar(50) NULL,
                    [CustomerName] nvarchar(150) NULL,
                    [Project] nvarchar(50) NULL,
                    [Block] nvarchar(100) NULL,
                    [Sector] nvarchar(100) NULL,
                    [PloNo] nvarchar(100) NULL,
                    [Reason] nvarchar(200) NULL,
                    [CancelledAt] datetime2 NOT NULL,
                    [CancelledBy] nvarchar(100) NULL,
                    [IsActive] bit NOT NULL CONSTRAINT [DF_MaintenanceCancellationList_IsActive] DEFAULT (1),
                    [ReactivatedAt] datetime2 NULL,
                    [ReactivatedBy] nvarchar(100) NULL,
                    [History] nvarchar(max) NULL,
                    CONSTRAINT [PK_MaintenanceCancellationList] PRIMARY KEY CLUSTERED ([Uid] ASC)
                );
                CREATE UNIQUE NONCLUSTERED INDEX [UX_MaintenanceCancellationList_Active_BTNo]
                    ON [dbo].[MaintenanceCancellationList]([BTNo])
                    WHERE [IsActive] = 1;
                CREATE NONCLUSTERED INDEX [IX_MaintenanceCancellationList_IsActive_CancelledAt]
                    ON [dbo].[MaintenanceCancellationList]([IsActive], [CancelledAt] DESC);
            END
            """;

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public IQueryable<MaintenanceCancellationList> ActiveEntries() =>
        _db.MaintenanceCancellationLists.AsNoTracking().Where(x => x.IsActive);

    public async Task<HashSet<string>> GetActiveBtNoSetAsync(CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken);

        var rows = await ActiveEntries()
            .Select(x => new { x.BTNo, x.BTNoMaintenance })
            .ToListAsync(cancellationToken);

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

    public async Task<bool> IsCancelledAsync(IEnumerable<string?> btKeys, CancellationToken cancellationToken = default)
    {
        var keys = btKeys
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Select(k => k!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (keys.Length == 0)
            return false;

        await EnsureSchemaAsync(cancellationToken);

        return await ActiveEntries().AnyAsync(x =>
            keys.Contains(x.BTNo) ||
            (x.BTNoMaintenance != null && keys.Contains(x.BTNoMaintenance)),
            cancellationToken);
    }

    public Task<bool> IsCancelledAsync(CustomersMaintenance customer, CancellationToken cancellationToken = default) =>
        IsCancelledAsync(MaintenanceBillDuplicateChecker.CollectCustomerBtKeys(customer), cancellationToken);

    public async Task<(bool Ok, string Message, MaintenanceCancellationList? Entry)> AddAsync(
        CustomersMaintenance customer,
        string cancelledBy,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(customer);

        var btNo = FirstBt(customer.BTNo, customer.BTNoMaintenance);
        if (string.IsNullOrWhiteSpace(btNo))
            return (false, "Customer has no BT No to cancel.", null);

        await EnsureSchemaAsync(cancellationToken);

        if (await IsCancelledAsync(customer, cancellationToken))
            return (false, $"BTNo '{btNo}' is already on the Cancellation List.", null);

        var user = string.IsNullOrWhiteSpace(cancelledBy) ? "System" : cancelledBy.Trim();
        var now = DateTime.Now;
        var reasonText = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        var history = $"[{now:dd-MMM-yyyy HH:mm}] Added to Cancellation List by {user}"
                      + (reasonText == null ? "" : $" | Reason: {reasonText}");

        var entry = new MaintenanceCancellationList
        {
            BTNo = btNo,
            BTNoMaintenance = NullIfEmpty(customer.BTNoMaintenance),
            CustomerNo = NullIfEmpty(customer.CustomerNo),
            CustomerName = NullIfEmpty(customer.CustomerName),
            Project = NullIfEmpty(customer.Project),
            Block = NullIfEmpty(customer.Block),
            Sector = NullIfEmpty(customer.Sector),
            PloNo = NullIfEmpty(customer.PloNo),
            Reason = reasonText,
            CancelledAt = now,
            CancelledBy = user,
            IsActive = true,
            History = history
        };

        _db.MaintenanceCancellationLists.Add(entry);

        var customerHistoryLine = $"[{now:dd-MMM-yyyy HH:mm}] Added to Cancellation List by {user}";
        customer.History = string.IsNullOrWhiteSpace(customer.History)
            ? customerHistoryLine
            : customer.History + Environment.NewLine + customerHistoryLine;
        _db.CustomersMaintenance.Update(customer);

        await _db.SaveChangesAsync(cancellationToken);
        return (true, $"BTNo '{btNo}' added to Cancellation List.", entry);
    }

    public async Task<(bool Ok, string Message)> AddByBtNoAsync(
        string btNo,
        string cancelledBy,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(btNo))
            return (false, "BT No is required.");

        var key = btNo.Trim();
        var customer = await _db.CustomersMaintenance
            .FirstOrDefaultAsync(c =>
                (c.BTNo != null && c.BTNo == key) ||
                (c.BTNoMaintenance != null && c.BTNoMaintenance == key),
                cancellationToken);

        if (customer == null)
            return (false, $"No maintenance customer found for BTNo '{key}'.");

        var result = await AddAsync(customer, cancelledBy, reason, cancellationToken);
        return (result.Ok, result.Message);
    }

    public async Task<(bool Ok, string Message)> ReactivateAsync(
        int uid,
        string reactivatedBy,
        CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken);

        var entry = await _db.MaintenanceCancellationLists.FirstOrDefaultAsync(x => x.Uid == uid, cancellationToken);
        if (entry == null)
            return (false, "Cancellation list entry not found.");

        if (!entry.IsActive)
            return (false, "Entry is already inactive.");

        var user = string.IsNullOrWhiteSpace(reactivatedBy) ? "System" : reactivatedBy.Trim();
        var now = DateTime.Now;
        entry.IsActive = false;
        entry.ReactivatedAt = now;
        entry.ReactivatedBy = user;
        entry.History = (entry.History ?? "") + Environment.NewLine
                        + $"[{now:dd-MMM-yyyy HH:mm}] Removed from Cancellation List by {user}";

        await _db.SaveChangesAsync(cancellationToken);
        return (true, $"BTNo '{entry.BTNo}' removed from Cancellation List (billing restored).");
    }

    private static string? FirstBt(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
