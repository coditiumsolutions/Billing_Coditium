namespace BMSBT.DTO
{
    public class BillViewModel
    {
        // Section 1 — find criteria
        public string? BillingMonth { get; set; }
        public string? BillingYear { get; set; }
        public string? Btno { get; set; }

        /// <summary>Scanned barcode payload, e.g. *BTL-30168 October 2026*.</summary>
        public string? BarCode { get; set; }

        /// <summary>PaymentForm or Barcode — keeps Pay Now on the same UI.</summary>
        public string? PaymentUi { get; set; }

        // Section 2 — from Find Bill (MBill_Comparison or MaintenanceBills)
        public int? BillUid { get; set; }
        /// <summary>Comparison or Maintenance — required because Uids are not shared across tables.</summary>
        public string? BillSource { get; set; }
        public string? ReferenceNumber { get; set; }
        public string? CustomerName { get; set; }
        public string? BillBillingMonth { get; set; }
        public string? BillBillingYear { get; set; }
        public string? BillPaymentStatus { get; set; }
        public int? BillAmountInDueDate { get; set; }
        public int? BillAmountAfterDueDate { get; set; }

        // Section 3 — payment entry
        public DateTime? PaidOn { get; set; }
        public string? PaymentMethod { get; set; }
        public string? PaymentType { get; set; }
        public string? BankBranch { get; set; }
        public int? PaidAmount { get; set; }

        public string? MeteringType { get; set; }
        public string? Name { get; set; }
    }
}
