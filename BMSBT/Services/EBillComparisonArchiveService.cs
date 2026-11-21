using BMSBT.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BMSBT.Services;

public class EBillComparisonArchiveService : IEBillComparisonArchiveService
{
    public const string TableName = "EBill_ComparisonArchived";
    public const string SourceComparison = "EBill_Comparison";

    private readonly BmsbtContext _db;
    private readonly string _connectionString;

    public EBillComparisonArchiveService(BmsbtContext db, IConfiguration configuration)
    {
        _db = db;
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
    }

    public async Task EnsureSchemaAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            IF OBJECT_ID(N'[dbo].[EBill_ComparisonArchived]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[EBill_ComparisonArchived](
                    [Uid] int IDENTITY(1,1) NOT NULL,
                    [OriginalUid] int NULL,
                    [SourceTable] nvarchar(40) NULL,
                    [CancelledAt] datetime2 NOT NULL,
                    [CancelledBy] nvarchar(100) NULL,
                    [CancelReason] nvarchar(500) NULL,
                    [InvoiceNo] nvarchar(100) NULL,
                    [CustomerNo] nvarchar(50) NULL,
                    [CustomerName] nvarchar(150) NULL,
                    [BTNo] nvarchar(50) NULL,
                    [BillingMonth] nvarchar(50) NULL,
                    [BillingYear] nvarchar(50) NULL,
                    [BillingDate] date NULL,
                    [DueDate] date NULL,
                    [IssueDate] date NULL,
                    [ValidDate] date NULL,
                    [ReadingDate] date NULL,
                    [MeterType] nvarchar(50) NULL,
                    [MeterNo] nvarchar(50) NULL,
                    [Block] nvarchar(100) NULL,
                    [Sector] nvarchar(100) NULL,
                    [PaymentStatus] nvarchar(50) NULL,
                    [PaymentDate] date NULL,
                    [AmountPaid] int NULL,
                    [AdvanceAmount] int NULL,
                    [PaymentMethod] nvarchar(100) NULL,
                    [BankDetail] nvarchar(200) NULL,
                    [BillAmount] decimal(18,2) NULL,
                    [CurrentBill] decimal(18,2) NULL,
                    [BillAmountInDueDate] int NULL,
                    [BillSurcharge] int NULL,
                    [BillAmountAfterDueDate] int NULL,
                    [EnergyCoast] int NULL,
                    [TotalUnit] decimal(18,2) NULL,
                    [UnitRate] decimal(18,4) NULL,
                    [OPC] decimal(18,2) NULL,
                    [GST] decimal(18,2) NULL,
                    [PTVFEE] decimal(18,2) NULL,
                    [FURTHERTAX] decimal(18,2) NULL,
                    [Arrears] decimal(18,2) NULL,
                    [FPACHARGES] decimal(18,2) NULL,
                    [MDIAmount] decimal(18,2) NULL,
                    [SalesTax] decimal(18,2) NULL,
                    [ExtraTax] decimal(18,2) NULL,
                    [IncomeTax] decimal(18,2) NULL,
                    [MF@] int NULL,
                    [PreviousReading1] int NULL,
                    [CurrentReading1] int NULL,
                    [Difference1] int NULL,
                    [PreviousReading2] int NULL,
                    [CurrentReading2] int NULL,
                    [Difference2] int NULL,
                    [PreviousSolarReading] int NULL,
                    [CurrentSolarReading] int NULL,
                    [DifferenceSolar] int NULL,
                    [History] nvarchar(max) NULL,
                    [CreatedBy] nvarchar(100) NULL,
                    [CreateOn] nvarchar(50) NULL,
                    [LastUpdated] nvarchar(100) NULL,
                    CONSTRAINT [PK_EBill_ComparisonArchived] PRIMARY KEY CLUSTERED ([Uid] ASC)
                );
                CREATE NONCLUSTERED INDEX [IX_EBill_ComparisonArchived_Btno_Period]
                    ON [dbo].[EBill_ComparisonArchived]([BTNo], [BillingMonth], [BillingYear]);
                CREATE NONCLUSTERED INDEX [IX_EBill_ComparisonArchived_CancelledAt]
                    ON [dbo].[EBill_ComparisonArchived]([CancelledAt] DESC);
            END
            """;

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<EBillComparisonArchived> ArchiveAndRemoveAsync(
        EBillComparison liveBill,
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
            reasonText = reasonText[..500];

        var historyLine = $"[{now:dd-MMM-yyyy HH:mm}] Archived (cancelled) by {user}"
                          + (reasonText == null ? "" : $" | Reason: {reasonText}");

        var originalUid = liveBill.Uid;
        var archived = FromLiveBill(liveBill, user, reasonText, now, historyLine);

        _db.ChangeTracker.Clear();

        _db.EBillComparisonArchived.Add(archived);
        await _db.SaveChangesAsync(cancellationToken);

        await _db.EBillComparisons
            .Where(b => b.Uid == originalUid)
            .ExecuteDeleteAsync(cancellationToken);

        return archived;
    }

    private static EBillComparisonArchived FromLiveBill(
        EBillComparison bill, string cancelledBy, string? reason, DateTime cancelledAt, string historyLine)
    {
        return new EBillComparisonArchived
        {
            OriginalUid = bill.Uid,
            SourceTable = SourceComparison,
            CancelledAt = cancelledAt,
            CancelledBy = cancelledBy,
            CancelReason = reason,
            InvoiceNo = bill.InvoiceNo,
            CustomerNo = bill.CustomerNo,
            CustomerName = bill.CustomerName,
            Btno = bill.Btno,
            BillingMonth = bill.BillingMonth,
            BillingYear = bill.BillingYear,
            BillingDate = bill.BillingDate,
            DueDate = bill.DueDate,
            IssueDate = bill.IssueDate,
            ValidDate = bill.ValidDate,
            ReadingDate = bill.ReadingDate,
            MeterType = bill.MeterType,
            MeterNo = bill.MeterNo,
            Block = bill.Block,
            Sector = bill.Sector,
            PaymentStatus = "Cancelled",
            PaymentDate = bill.PaymentDate,
            AmountPaid = bill.AmountPaid,
            AdvanceAmount = bill.AdvanceAmount,
            PaymentMethod = bill.PaymentMethod,
            BankDetail = bill.BankDetail,
            BillAmount = bill.BillAmount,
            CurrentBill = bill.CurrentBill,
            BillAmountInDueDate = bill.BillAmountInDueDate,
            BillSurcharge = bill.BillSurcharge,
            BillAmountAfterDueDate = bill.BillAmountAfterDueDate,
            EnergyCoast = bill.EnergyCoast,
            TotalUnit = bill.TotalUnit,
            UnitRate = bill.UnitRate,
            Opc = bill.Opc,
            Gst = bill.Gst,
            Ptvfee = bill.Ptvfee,
            Furthertax = bill.Furthertax,
            Arrears = bill.Arrears,
            FPACHARGES = bill.FPACHARGES,
            MDIAmount = bill.MDIAmount,
            SalesTax = bill.SalesTax,
            ExtraTax = bill.ExtraTax,
            IncomeTax = bill.IncomeTax,
            MfAt = bill.MfAt,
            PreviousReading1 = bill.PreviousReading1,
            CurrentReading1 = bill.CurrentReading1,
            Difference1 = bill.Difference1,
            PreviousReading2 = bill.PreviousReading2,
            CurrentReading2 = bill.CurrentReading2,
            Difference2 = bill.Difference2,
            PreviousSolarReading = bill.PreviousSolarReading,
            CurrentSolarReading = bill.CurrentSolarReading,
            DifferenceSolar = bill.DifferenceSolar,
            History = AppendHistory(bill.History, historyLine),
            CreatedBy = bill.CreatedBy,
            CreateOn = bill.CreateOn,
            LastUpdated = bill.LastUpdated
        };
    }

    private static string AppendHistory(string? existing, string line)
    {
        if (string.IsNullOrWhiteSpace(existing))
            return line;
        return existing.TrimEnd() + Environment.NewLine + line;
    }
}
