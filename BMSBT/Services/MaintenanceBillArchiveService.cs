using BMSBT.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BMSBT.Services;

public class MaintenanceBillArchiveService : IMaintenanceBillArchiveService
{
    public const string TableName = "MaintenanceBillsArchived";
    public const string SourceMaintenanceBills = "MaintenanceBills";
    public const string SourceComparison = "MBill_Comparison";

    private readonly BmsbtContext _db;
    private readonly string _connectionString;

    public MaintenanceBillArchiveService(BmsbtContext db, IConfiguration configuration)
    {
        _db = db;
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
    }

    public async Task EnsureSchemaAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            IF OBJECT_ID(N'[dbo].[MaintenanceBillsArchived]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[MaintenanceBillsArchived](
                    [Uid] int IDENTITY(1,1) NOT NULL,
                    [OriginalUid] int NULL,
                    [SourceTable] nvarchar(40) NULL,
                    [CancelledAt] datetime2 NOT NULL,
                    [CancelledBy] nvarchar(100) NULL,
                    [CancelReason] nvarchar(500) NULL,
                    [InvoiceNo] nvarchar(100) NULL,
                    [CustomerNo] nvarchar(50) NULL,
                    [CustomerName] nvarchar(150) NULL,
                    [PlotStatus] nvarchar(50) NULL,
                    [MeterNo] nvarchar(50) NULL,
                    [Btno] nvarchar(50) NULL,
                    [BillingMonth] nvarchar(50) NULL,
                    [BillingYear] nvarchar(50) NULL,
                    [BillingDate] date NULL,
                    [DueDate] date NULL,
                    [IssueDate] date NULL,
                    [ValidDate] date NULL,
                    [PaymentStatus] nvarchar(50) NULL,
                    [PaymentDate] date NULL,
                    [PaidAmount] int NULL,
                    [AdvanceAmount] int NULL,
                    [PaymentMethod] nvarchar(100) NULL,
                    [BankDetail] nvarchar(200) NULL,
                    [LastUpdated] datetime2 NULL,
                    [TaxAmount] int NULL,
                    [BillAmountInDueDate] int NULL,
                    [BillSurcharge] int NULL,
                    [BillAmountAfterDueDate] int NULL,
                    [Arrears] decimal(18,1) NULL,
                    [MaintCharges] decimal(18,0) NULL,
                    [Fine] int NULL,
                    [FineDept] varchar(100) NULL,
                    [OtherCharges] int NULL,
                    [WaterCharges] int NULL,
                    [History] nvarchar(max) NULL,
                    CONSTRAINT [PK_MaintenanceBillsArchived] PRIMARY KEY CLUSTERED ([Uid] ASC)
                );
                CREATE NONCLUSTERED INDEX [IX_MaintenanceBillsArchived_Btno_Period]
                    ON [dbo].[MaintenanceBillsArchived]([Btno], [BillingMonth], [BillingYear]);
                CREATE NONCLUSTERED INDEX [IX_MaintenanceBillsArchived_CancelledAt]
                    ON [dbo].[MaintenanceBillsArchived]([CancelledAt] DESC);
            END

            IF COL_LENGTH(N'dbo.MaintenanceBillsArchived', N'CancelReason') IS NULL
            BEGIN
                ALTER TABLE [dbo].[MaintenanceBillsArchived]
                    ADD [CancelReason] nvarchar(500) NULL;
            END
            ELSE IF EXISTS (
                SELECT 1
                FROM sys.columns
                WHERE object_id = OBJECT_ID(N'dbo.MaintenanceBillsArchived')
                  AND name = N'CancelReason'
                  AND max_length < 1000
            )
            BEGIN
                ALTER TABLE [dbo].[MaintenanceBillsArchived]
                    ALTER COLUMN [CancelReason] nvarchar(500) NULL;
            END
            """;

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<MaintenanceBillArchived> ArchiveAndRemoveAsync(
        MaintenanceBill liveBill,
        string cancelledBy,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(liveBill);

        await EnsureSchemaAsync(cancellationToken);

        var user = string.IsNullOrWhiteSpace(cancelledBy) ? "System" : cancelledBy.Trim();
        var now = DateTime.Now;
        var reasonText = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (reasonText != null && reasonText.Length > 500)
        {
            reasonText = reasonText[..500];
        }

        var historyLine = $"[{now:dd-MMM-yyyy HH:mm}] Archived (cancelled) by {user}"
                          + (reasonText == null ? "" : $" | Reason: {reasonText}");

        // Snapshot before clearing tracker / deleting
        var originalUid = liveBill.Uid;
        var btno = liveBill.Btno;
        var billingMonth = liveBill.BillingMonth;
        var billingYear = liveBill.BillingYear;
        var archived = FromLiveBill(liveBill, user, reasonText, now, historyLine);

        // Avoid concurrency errors from tracked Remove() on already-loaded year-wide queries
        _db.ChangeTracker.Clear();

        _db.MaintenanceBillsArchived.Add(archived);
        await _db.SaveChangesAsync(cancellationToken);

        // Bulk delete bypasses change-tracker concurrency checks
        await _db.MaintenanceBills
            .Where(b => b.Uid == originalUid)
            .ExecuteDeleteAsync(cancellationToken);

        await ExecuteDeleteComparisonsForPeriodAsync(btno, billingMonth, billingYear, cancellationToken);

        return archived;
    }

    public async Task<MaintenanceBillArchived> ArchiveComparisonAndRemoveAsync(
        MBillComparison comparisonBill,
        string cancelledBy,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(comparisonBill);

        await EnsureSchemaAsync(cancellationToken);

        var user = string.IsNullOrWhiteSpace(cancelledBy) ? "System" : cancelledBy.Trim();
        var now = DateTime.Now;
        var reasonText = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (reasonText != null && reasonText.Length > 500)
        {
            reasonText = reasonText[..500];
        }

        var historyLine = $"[{now:dd-MMM-yyyy HH:mm}] Archived (cancelled) by {user}"
                          + (reasonText == null ? "" : $" | Reason: {reasonText}");

        var originalUid = comparisonBill.Uid;
        var btno = comparisonBill.Btno;
        var billingMonth = comparisonBill.BillingMonth;
        var billingYear = comparisonBill.BillingYear;
        var archived = FromComparison(comparisonBill, user, reasonText, now, historyLine);

        _db.ChangeTracker.Clear();

        _db.MaintenanceBillsArchived.Add(archived);
        await _db.SaveChangesAsync(cancellationToken);

        await _db.MBillComparisons
            .Where(b => b.Uid == originalUid)
            .ExecuteDeleteAsync(cancellationToken);

        await ExecuteDeleteLiveBillsForPeriodAsync(btno, billingMonth, billingYear, cancellationToken);

        return archived;
    }

    public async Task<int> MigrateExistingCancelledAsync(CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken);

        var count = 0;

        while (true)
        {
            var bill = await _db.MaintenanceBills.AsNoTracking()
                .Where(b => b.PaymentStatus != null && b.PaymentStatus.ToLower() == "cancelled")
                .OrderBy(b => b.Uid)
                .FirstOrDefaultAsync(cancellationToken);

            if (bill == null)
                break;

            // Attach a stub only for FromLiveBill field copy — Archive clears tracker
            await ArchiveAndRemoveAsync(bill, "System", "Migrated existing Cancelled status", cancellationToken);
            count++;
        }

        while (true)
        {
            var comparison = await _db.MBillComparisons.AsNoTracking()
                .Where(b => b.PaymentStatus != null && b.PaymentStatus.ToLower() == "cancelled")
                .OrderBy(b => b.Uid)
                .FirstOrDefaultAsync(cancellationToken);

            if (comparison == null)
                break;

            await ArchiveComparisonAndRemoveAsync(comparison, "System", "Migrated existing Cancelled status", cancellationToken);
            count++;
        }

        return count;
    }

    private async Task ExecuteDeleteComparisonsForPeriodAsync(
        string? btno, string? billingMonth, string? billingYear, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(btno) || string.IsNullOrWhiteSpace(billingMonth) || string.IsNullOrWhiteSpace(billingYear))
            return;

        var months = MaintenanceBillDuplicateChecker.MonthVariants(billingMonth).ToList();
        var years = MaintenanceBillDuplicateChecker.YearVariants(billingYear).ToList();
        if (months.Count == 0 || years.Count == 0)
            return;

        var bt = btno.Trim();

        // Load keys then delete by Uid — avoids Trim() translation issues and tracker conflicts
        var uids = await _db.MBillComparisons.AsNoTracking()
            .Where(e => e.BillingYear != null && years.Contains(e.BillingYear)
                        && e.BillingMonth != null && months.Contains(e.BillingMonth)
                        && e.Btno != null)
            .Select(e => new { e.Uid, e.Btno })
            .ToListAsync(cancellationToken);

        var matchUids = uids
            .Where(e => string.Equals(e.Btno!.Trim(), bt, StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Uid)
            .ToList();

        if (matchUids.Count == 0)
            return;

        await _db.MBillComparisons
            .Where(e => matchUids.Contains(e.Uid))
            .ExecuteDeleteAsync(cancellationToken);
    }

    private async Task ExecuteDeleteLiveBillsForPeriodAsync(
        string? btno, string? billingMonth, string? billingYear, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(btno) || string.IsNullOrWhiteSpace(billingMonth) || string.IsNullOrWhiteSpace(billingYear))
            return;

        var months = MaintenanceBillDuplicateChecker.MonthVariants(billingMonth).ToList();
        var years = MaintenanceBillDuplicateChecker.YearVariants(billingYear).ToList();
        if (months.Count == 0 || years.Count == 0)
            return;

        var bt = btno.Trim();

        var uids = await _db.MaintenanceBills.AsNoTracking()
            .Where(e => e.BillingYear != null && years.Contains(e.BillingYear)
                        && e.BillingMonth != null && months.Contains(e.BillingMonth)
                        && e.Btno != null)
            .Select(e => new { e.Uid, e.Btno })
            .ToListAsync(cancellationToken);

        var matchUids = uids
            .Where(e => string.Equals(e.Btno!.Trim(), bt, StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Uid)
            .ToList();

        if (matchUids.Count == 0)
            return;

        await _db.MaintenanceBills
            .Where(e => matchUids.Contains(e.Uid))
            .ExecuteDeleteAsync(cancellationToken);
    }

    private static MaintenanceBillArchived FromLiveBill(
        MaintenanceBill bill, string cancelledBy, string? reason, DateTime cancelledAt, string historyLine)
    {
        return new MaintenanceBillArchived
        {
            OriginalUid = bill.Uid,
            SourceTable = SourceMaintenanceBills,
            CancelledAt = cancelledAt,
            CancelledBy = cancelledBy,
            CancelReason = reason,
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
            PaymentStatus = "Cancelled",
            PaymentDate = bill.PaymentDate,
            PaidAmount = bill.PaidAmount,
            AdvanceAmount = bill.AdvanceAmount,
            PaymentMethod = bill.PaymentMethod,
            BankDetail = bill.BankDetail,
            LastUpdated = cancelledAt,
            TaxAmount = bill.TaxAmount,
            BillAmountInDueDate = bill.BillAmountInDueDate,
            BillSurcharge = bill.BillSurcharge,
            BillAmountAfterDueDate = bill.BillAmountAfterDueDate,
            Arrears = bill.Arrears,
            MaintCharges = bill.MaintCharges,
            Fine = bill.Fine,
            FineDept = bill.FineDept,
            OtherCharges = bill.OtherCharges,
            WaterCharges = bill.WaterCharges,
            History = AppendHistory(bill.History, historyLine)
        };
    }

    private static MaintenanceBillArchived FromComparison(
        MBillComparison bill, string cancelledBy, string? reason, DateTime cancelledAt, string historyLine)
    {
        return new MaintenanceBillArchived
        {
            OriginalUid = bill.Uid,
            SourceTable = SourceComparison,
            CancelledAt = cancelledAt,
            CancelledBy = cancelledBy,
            CancelReason = reason,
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
            PaymentStatus = "Cancelled",
            PaymentDate = bill.PaymentDate,
            PaidAmount = bill.PaidAmount,
            AdvanceAmount = bill.AdvanceAmount,
            PaymentMethod = bill.PaymentMethod,
            BankDetail = bill.BankDetail,
            LastUpdated = cancelledAt,
            TaxAmount = bill.TaxAmount,
            BillAmountInDueDate = bill.BillAmountInDueDate,
            BillSurcharge = bill.BillSurcharge,
            BillAmountAfterDueDate = bill.BillAmountAfterDueDate,
            Arrears = bill.Arrears.HasValue ? (int)Math.Round(bill.Arrears.Value, MidpointRounding.AwayFromZero) : null,
            MaintCharges = bill.MaintCharges.HasValue ? (int)Math.Round(bill.MaintCharges.Value, MidpointRounding.AwayFromZero) : null,
            Fine = bill.Fine,
            FineDept = bill.FineDept,
            OtherCharges = bill.OtherCharges,
            WaterCharges = bill.WaterCharges,
            History = AppendHistory(bill.History, historyLine)
        };
    }

    private static string AppendHistory(string? existing, string line)
    {
        if (string.IsNullOrWhiteSpace(existing))
            return line;
        return existing.TrimEnd() + Environment.NewLine + line;
    }
}
