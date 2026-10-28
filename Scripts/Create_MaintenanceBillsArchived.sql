-- Archived cancelled maintenance bills (removed from live MaintenanceBills / MBill_Comparison).
-- App also creates this table automatically on startup / first cancel.

IF OBJECT_ID(N'[dbo].[MaintenanceBillsArchived]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[MaintenanceBillsArchived](
        [Uid] int IDENTITY(1,1) NOT NULL,
        [OriginalUid] int NULL,
        [SourceTable] nvarchar(40) NULL,
        [CancelledAt] datetime2 NOT NULL,
        [CancelledBy] nvarchar(100) NULL,
        [CancelReason] nvarchar(200) NULL,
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
