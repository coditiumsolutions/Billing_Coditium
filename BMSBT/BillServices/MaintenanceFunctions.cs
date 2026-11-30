using BMSBT.Models;
using BMSBT.Models.MyObjects;
using BMSBT.Services;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace BMSBT.BillServices
{
    public class MaintenanceFunctions
    {
        private readonly BmsbtContext _dbContext; // Replace with your DbContext class name
        private readonly OperatorDetailsService _operatorDetailsService;

        public MaintenanceFunctions(BmsbtContext dbContext)
        {
            _dbContext = dbContext;
        }










        public string GenerateBillForCustomer(int customerId, string currentBillingMonth, string currentBillingYear, string previousMonth, string previousYear, DateOnly? IssueDate, DateOnly? DueDate)
        {
            // Fetch customer details
            var customer = GetCustomerById(customerId);
            if (customer == null)
                return $"Customer with ID {customerId} not found.";

            if (MaintenanceCancellationListHelper.IsCancelled(_dbContext, customer))
            {
                var bt = customer.BTNo ?? customer.BTNoMaintenance ?? customerId.ToString();
                PersistCustomerGenerationStatus(customer, "Skipped: BTNo is on Cancellation List");
                return $"Bill generation skipped for {bt}: customer is on the Cancellation List.";
            }

            // Check if the bill has already been generated (same BT + billing month/year as generation period)
            if (IsBillAlreadyGenerated(customer, currentBillingMonth, currentBillingYear))
            {
                var duplicateMsg = MaintenanceBillDuplicateChecker.BuildAlreadyGeneratedStatus(
                    currentBillingMonth, currentBillingYear);
                PersistCustomerGenerationStatus(customer, duplicateMsg);
                return $"Bill already generated for customer {customer.CustomerName}.";
            }

            // Retrieve tariff details for the current billing period
            var tariff = GetTarrifDetails(customer, currentBillingMonth, currentBillingYear);
            if (tariff == null)
            {
                PersistCustomerGenerationStatus(customer, $"Tariff not found for {customer.Project} {customer.Category ?? customer.PlotStatus} {customer.Size}");
                return $"Tariff not found for customer {customer.CustomerName}.";
            }

            // Check previous bill and determine arrears for the new bill
            decimal? arrearsAmount = 0;

            var previousBill = GetPreviousBill(customer, previousMonth, previousYear);

            if (previousBill == null)
            {
                if (!IsNewCustomer(customer))
                {
                    PersistCustomerGenerationStatus(customer, $"Previous bill not found. Previous Month: {previousMonth}");
                    return $"Previous bill not found for customer {customer.BTNo}.";
                }
            }
            else
            {
                // Paid → 0; Unpaid → after-due amount; Partially Paid → BillAmountInDueDate - PaidAmount
                arrearsAmount = GetArrearsFromPreviousBill(previousBill);
            }

            // One-time opening arrears from customer profile (matching month/year only).
            var openingArrears = PreviousArrearsHelper.GetApplicableAmount(
                customer, currentBillingMonth, currentBillingYear);
            arrearsAmount = (arrearsAmount ?? 0m) + openingArrears;

            var previousAdvance = GetPreviousAdvanceAmount(customer, previousMonth, previousYear, previousBill);

            // Generate a new bill with arrears
            var newBill = CreateNewBill(customer, currentBillingMonth, currentBillingYear,
                                        Convert.ToDecimal(tariff.Charges), Convert.ToDecimal(tariff.Tax),
                                        IssueDate, DueDate, arrearsAmount, previousAdvance);

            if (previousAdvance > 0)
                ClearPreviousAdvanceAmount(customer, previousMonth, previousYear);

            // Assign an invoice number and update the status
            AssignInvoiceNo(newBill);

            customer.BillGenerationStatus = MaintenanceBillDuplicateChecker.BuildGeneratedSuccessStatus(
                currentBillingMonth, currentBillingYear);
            customer.BillStatusMaint = "Unpaid";
            if (openingArrears > 0m)
                PreviousArrearsHelper.MarkApplied(customer);
            _dbContext.Update(customer);
            _dbContext.SaveChanges();

            return $"Bill created successfully for customer {customer.CustomerName}.";
        }






        private CustomersMaintenance GetCustomerById(int customerId)
        {
            return _dbContext.CustomersMaintenance.FirstOrDefault(c => c.Uid == customerId);
        }




        public void GetPreviousBillingPeriod(string currentBillingMonth, string currentBillingYear)
        {
            // Map month numbers to their respective names
            var monthMap = new Dictionary<int, string>
                {
                  { 1, "January" }, { 2, "February" }, { 3, "March" },
                  { 4, "April" }, { 5, "May" }, { 6, "June" },
                  { 7, "July" }, { 8, "August" }, { 9, "September" },
                  { 10, "October" }, { 11, "November" }, { 12, "December" }
                };

            // Parse current month
            int currentMonth;
            if (!int.TryParse(currentBillingMonth, out currentMonth))
            {
                currentMonth = monthMap.FirstOrDefault(x => x.Value.Equals(currentBillingMonth, StringComparison.OrdinalIgnoreCase)).Key;
                if (currentMonth == 0)
                {
                    throw new ArgumentException($"Invalid month value: {currentBillingMonth}. Must be a valid integer or month name.");
                }
            }


            int currentYear;
            if (!int.TryParse(currentBillingYear, out currentYear))
            {
                throw new ArgumentException($"Invalid year value: {currentBillingYear}. Must be a valid integer.");
            }


            int previousMonth = currentMonth == 1 ? 12 : currentMonth - 1;
            int previousYear = currentMonth == 1 ? currentYear - 1 : currentYear;

            BillCreationState.PreviousMonth = monthMap[previousMonth];
            BillCreationState.PreviousYear = previousYear.ToString();

        }



        /// <summary>
        /// Tariff by Project + Category + Size; fallback Project = "All".
        /// Block is not used for tariff matching.
        /// </summary>
        private MaintenanceTarrif? GetTarrifDetails(CustomersMaintenance customer, string month, string year)
            {
                // Fetch the customer details based on the BTNo
                var customerDetail = _dbContext.CustomersMaintenance.FirstOrDefault(c => c.BTNo == customer.BTNo);
                if (customerDetail == null)
                    return null;

                var categoryKey = customerDetail.Category ?? customerDetail.PlotStatus;
                if (string.IsNullOrWhiteSpace(categoryKey) || string.IsNullOrWhiteSpace(customerDetail.Size))
                    return null;

                var cat = categoryKey.Trim();
                var sz = customerDetail.Size.Trim();
                var project = customerDetail.Project?.Trim();

                if (!string.IsNullOrWhiteSpace(project))
                {
                    var byProject = _dbContext.MaintenanceTarrifs
                        .FirstOrDefault(t => t.Project == project
                                             && t.Category == cat
                                             && t.Size == sz);
                    if (byProject != null)
                        return byProject;
                }

                return _dbContext.MaintenanceTarrifs
                    .FirstOrDefault(t => t.Project == "All"
                                         && t.Category == cat
                                         && t.Size == sz);
            }


        private MaintenanceBill? GetPreviousBill(CustomersMaintenance customer, string month, string year)
        {
            var btKeys = MaintenanceBillDuplicateChecker.CollectCustomerBtKeys(customer).ToList();
            var monthVariants = MaintenanceBillDuplicateChecker.MonthVariants(month).ToList();
            var yearVariants = MaintenanceBillDuplicateChecker.YearVariants(year).ToList();

            if (btKeys.Count == 0 || monthVariants.Count == 0 || yearVariants.Count == 0)
                return null;

            return _dbContext.MaintenanceBills
                .Where(b => b.Btno != null && btKeys.Contains(b.Btno))
                .Where(b => b.BillingMonth != null && monthVariants.Contains(b.BillingMonth))
                .Where(b => b.BillingYear != null && yearVariants.Contains(b.BillingYear))
                .OrderByDescending(b => b.Uid)
                .FirstOrDefault();
        }

        /// <summary>
        /// AdvanceAmount from previous period: prefers MaintenanceBills (payment source of truth),
        /// then MBill_Comparison. Comparison can remain unpaid after payment and must not drive carry-forward.
        /// </summary>
        private int GetPreviousAdvanceAmount(
            CustomersMaintenance customer,
            string previousMonth,
            string previousYear,
            MaintenanceBill? previousMaintenanceBill)
        {
            if (previousMaintenanceBill != null)
            {
                return ResolveCarryForwardAdvance(
                    previousMaintenanceBill.AdvanceAmount,
                    previousMaintenanceBill.PaidAmount,
                    previousMaintenanceBill.BillAmountInDueDate,
                    previousMaintenanceBill.BillAmountAfterDueDate,
                    previousMaintenanceBill.PaymentStatus);
            }

            var btKeys = MaintenanceBillDuplicateChecker.CollectCustomerBtKeys(customer).ToList();
            var monthVariants = MaintenanceBillDuplicateChecker.MonthVariants(previousMonth).ToList();
            var yearVariants = MaintenanceBillDuplicateChecker.YearVariants(previousYear).ToList();

            if (btKeys.Count == 0 || monthVariants.Count == 0 || yearVariants.Count == 0)
                return 0;

            var comparison = _dbContext.MBillComparisons
                .AsNoTracking()
                .Where(b => b.Btno != null && btKeys.Contains(b.Btno))
                .Where(b => b.BillingMonth != null && monthVariants.Contains(b.BillingMonth))
                .Where(b => b.BillingYear != null && yearVariants.Contains(b.BillingYear))
                .OrderByDescending(b => b.Uid)
                .Select(b => new
                {
                    b.AdvanceAmount,
                    b.PaidAmount,
                    b.BillAmountInDueDate,
                    b.BillAmountAfterDueDate,
                    b.PaymentStatus
                })
                .FirstOrDefault();

            if (comparison == null)
                return 0;

            return ResolveCarryForwardAdvance(
                comparison.AdvanceAmount,
                comparison.PaidAmount,
                comparison.BillAmountInDueDate,
                comparison.BillAmountAfterDueDate,
                comparison.PaymentStatus);
        }

        /// <summary>
        /// Paid with Surcharge must not treat (Paid - InDue) as advance — that is the surcharge.
        /// Only true overpayment or an explicitly stored AdvanceAmount carries forward.
        /// </summary>
        private static int ResolveCarryForwardAdvance(
            int? advanceAmount,
            int? paidAmount,
            int? billAmountInDueDate,
            int? billAmountAfterDueDate,
            string? paymentStatus)
        {
            if (string.IsNullOrWhiteSpace(paymentStatus))
                return 0;

            var paid = paidAmount ?? 0;
            var inDue = billAmountInDueDate ?? 0;
            var afterDue = billAmountAfterDueDate ?? 0;
            var status = paymentStatus.Trim();
            var statusKey = new string(status
                .ToLowerInvariant()
                .Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '_')
                .ToArray());

            // Paid with Surcharge: customer paid the after-due bill. Surcharge is NOT advance.
            if (statusKey.Contains("paidwithsurcharge", StringComparison.Ordinal))
            {
                var owed = afterDue > 0 ? afterDue : inDue;
                return paid > owed ? paid - owed : 0;
            }

            if (advanceAmount.HasValue && advanceAmount.Value > 0)
                return advanceAmount.Value;

            if (inDue <= 0 || paid <= inDue)
                return 0;

            if (status.Equals("Paid", StringComparison.OrdinalIgnoreCase))
            {
                if (afterDue > inDue && paid <= afterDue)
                    return 0;
                return paid - inDue;
            }

            var isPartial = status.Contains("Partial", StringComparison.OrdinalIgnoreCase)
                || status.Contains("Parital", StringComparison.OrdinalIgnoreCase);
            return isPartial ? paid - inDue : 0;
        }

        /// <summary>
        /// Previous advance is consumed into the new bill; clear it on both previous-period tables.
        /// </summary>
        private void ClearPreviousAdvanceAmount(CustomersMaintenance customer, string previousMonth, string previousYear)
        {
            var btKeys = MaintenanceBillDuplicateChecker.CollectCustomerBtKeys(customer).ToList();
            var monthVariants = MaintenanceBillDuplicateChecker.MonthVariants(previousMonth).ToList();
            var yearVariants = MaintenanceBillDuplicateChecker.YearVariants(previousYear).ToList();
            if (btKeys.Count == 0 || monthVariants.Count == 0 || yearVariants.Count == 0)
                return;

            var comparisonRows = _dbContext.MBillComparisons
                .Where(b => b.Btno != null && btKeys.Contains(b.Btno))
                .Where(b => b.BillingMonth != null && monthVariants.Contains(b.BillingMonth))
                .Where(b => b.BillingYear != null && yearVariants.Contains(b.BillingYear))
                .Where(b => b.AdvanceAmount != null && b.AdvanceAmount > 0)
                .ToList();
            foreach (var row in comparisonRows)
                row.AdvanceAmount = 0;

            var maintRows = _dbContext.MaintenanceBills
                .Where(b => b.Btno != null && btKeys.Contains(b.Btno))
                .Where(b => b.BillingMonth != null && monthVariants.Contains(b.BillingMonth))
                .Where(b => b.BillingYear != null && yearVariants.Contains(b.BillingYear))
                .Where(b => b.AdvanceAmount != null && b.AdvanceAmount > 0)
                .ToList();
            foreach (var row in maintRows)
                row.AdvanceAmount = 0;

            if (comparisonRows.Count > 0 || maintRows.Count > 0)
                _dbContext.SaveChanges();
        }


        public bool IsNewCustomer(CustomersMaintenance customer)
            {
                // Check if any maintenance bill exists for the given Btno
                bool billExists = _dbContext.MaintenanceBills.Any(b => b.Btno == customer.BTNo);

                // Return false if a bill exists, otherwise true
                return !billExists;
            }

        




        private bool IsBillAlreadyGenerated(CustomersMaintenance customer, string month, string year)
        {
            var keys = MaintenanceBillDuplicateChecker.CollectCustomerBtKeys(customer);
            return MaintenanceBillDuplicateChecker.BillExists(_dbContext, keys, month, year);
        }

        private static bool IsPaidStatus(string? paymentStatus)
        {
            if (string.IsNullOrWhiteSpace(paymentStatus))
                return false;

            var status = new string(paymentStatus
                .Trim()
                .ToLowerInvariant()
                .Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '_')
                .ToArray());

            if (status.Contains("partial", StringComparison.Ordinal)
                || status.Contains("parital", StringComparison.Ordinal)
                || status == "unpaid")
                return false;

            return status == "paid"
                || status == "paidwithsurcharge"
                || status.StartsWith("paidwith", StringComparison.Ordinal);
        }

        private static bool IsPartiallyPaidStatus(string? paymentStatus)
        {
            if (string.IsNullOrWhiteSpace(paymentStatus))
            {
                return false;
            }

            // Normalize: collapse spaces / hyphens so "Partially Paid", "partially-paid", "paritally paid" all match
            var status = new string(paymentStatus
                .Trim()
                .ToLowerInvariant()
                .Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '_')
                .ToArray());

            return status.Contains("partial", StringComparison.Ordinal)
                || status.Contains("parital", StringComparison.Ordinal); // legacy typo "paritally"
        }

        /// <summary>
        /// Arrears carried into the next bill from the previous month's payment status:
        /// Paid / Paid with Surcharge → 0;
        /// Unpaid / empty → BillAmountAfterDueDate;
        /// Partially Paid → max(BillAmountInDueDate - PaidAmount, 0).
        /// </summary>
        private static decimal GetArrearsFromPreviousBill(MaintenanceBill previousBill)
        {
            var status = (previousBill.PaymentStatus ?? string.Empty).Trim();

            if (IsPaidStatus(status))
            {
                return 0m;
            }

            if (IsPartiallyPaidStatus(status))
            {
                // Arrears < 0 credit path is handled elsewhere; here Arrears >= 0 (or missing).
                if ((previousBill.Arrears ?? 0) < 0)
                    return 0m;

                var paid = previousBill.PaidAmount ?? 0;
                var inDue = previousBill.BillAmountInDueDate ?? 0;
                var paidAfterDue = previousBill.PaymentDate.HasValue
                    && previousBill.DueDate.HasValue
                    && previousBill.PaymentDate.Value > previousBill.DueDate.Value;

                // After due → AmountAfterDueDate - PaidAmount; on/before due → AmountInDueDate - PaidAmount
                var billed = paidAfterDue
                    ? (previousBill.BillAmountAfterDueDate ?? inDue)
                    : inDue;
                var remaining = billed - paid;
                return remaining < 0 ? 0m : remaining;
            }

            if (string.IsNullOrWhiteSpace(status)
                || status.Equals("unpaid", StringComparison.OrdinalIgnoreCase))
            {
                return previousBill.BillAmountAfterDueDate ?? 0;
            }

            return 0m;
        }

        /// <summary>
        /// Sums FineToCharge from Fine for Maintenance bills matching BTNo + billing month/year.
        /// Uses the same BT / month / year variants as duplicate and arrears checks.
        /// Also returns FineDept from Fine.Department when present (blank otherwise).
        /// </summary>
        private (decimal FineTotal, string? FineDept) GetMaintenanceFineInfo(
            CustomersMaintenance customer, string billingMonth, string billingYear)
        {
            var btKeys = MaintenanceBillDuplicateChecker.CollectCustomerBtKeys(customer).ToList();
            var monthVariants = MaintenanceBillDuplicateChecker.MonthVariants(billingMonth).ToList();
            var yearInts = MaintenanceBillDuplicateChecker.YearVariants(billingYear)
                .Select(y => int.TryParse(y, out var yi) ? (int?)yi : null)
                .Where(y => y.HasValue)
                .Select(y => y!.Value)
                .Distinct()
                .ToList();

            if (btKeys.Count == 0 || monthVariants.Count == 0 || yearInts.Count == 0)
            {
                return (0m, null);
            }

            var btKeyArray = btKeys.ToArray();
            var monthSet = monthVariants.ToHashSet(StringComparer.OrdinalIgnoreCase);

            // BTNo + year + FineService in SQL; month matched in memory for March/3/03 variants.
            var candidates = _dbContext.Fine
                .AsNoTracking()
                .Where(f =>
                    f.BTNo != null
                    && btKeyArray.Contains(f.BTNo)
                    && yearInts.Contains(f.FineYear)
                    && f.FineService != null
                    && f.FineService.ToLower() == "maintenance")
                .Select(f => new { f.FineMonth, f.FineToCharge, f.Department })
                .ToList();

            var matched = candidates
                .Where(f =>
                    !string.IsNullOrWhiteSpace(f.FineMonth)
                    && monthSet.Contains(f.FineMonth.Trim()))
                .ToList();

            var fineTotal = matched.Sum(f => (decimal)f.FineToCharge);
            var fineDept = FormatFineDept(matched.Select(f => f.Department));
            return (fineTotal, fineDept);
        }

        private static string? FormatFineDept(IEnumerable<string?> departments)
        {
            var names = departments
                .Where(d => !string.IsNullOrWhiteSpace(d))
                .Select(d => d!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (names.Count == 0)
                return null;

            var joined = string.Join(", ", names);
            return joined.Length <= 100 ? joined : joined[..100];
        }







        private MaintenanceBill CreateNewBill(
    CustomersMaintenance customer,
    string month,
    string year,
    decimal amount,
    decimal tax,
    DateOnly? IssueDate,
    DateOnly? DueDate,
    decimal? ArrearAmount,
    int previousAdvanceAmount = 0)
        {
            // Convert inputs to decimal
            decimal amountDec = amount;
            decimal taxDec = tax;
            decimal actualArrearDec = ArrearAmount ?? 0m;

            // Sum FineToCharge + FineDept (Department) from Fine for BTNo + BillingMonth + BillingYear
            var (fineTotalDec, fineDept) = GetMaintenanceFineInfo(customer, month, year);

            // --- New: Fetch Additional Charges (Water & Other) from AdditionalCharges table ---
            decimal waterCharges = _dbContext.AdditionalCharges
                .Where(a => a.BTNo == customer.BTNo &&
                           a.ServiceType == "Maintenance" &&
                           a.ChargesName == "Water Charges")
                .Select(a => a.ChargesAmountInt)
                .FirstOrDefault() ?? 0m;

            decimal otherCharges = _dbContext.AdditionalCharges
                .Where(a => a.BTNo == customer.BTNo &&
                           a.ServiceType == "Maintenance" &&
                           a.ChargesName == "Other Charges")
                .Select(a => a.ChargesAmountInt)
                .FirstOrDefault() ?? 0m;

            // Apply Discount by BTNo + Billing Month/Year + Frequency (One Time / Monthly).
            var discountResult = ApplyMaintenanceDiscounts(
                customer, month, year, amountDec, taxDec, waterCharges, otherCharges, actualArrearDec);
            amountDec = discountResult.MaintCharges;
            taxDec = discountResult.TaxAmount;
            waterCharges = discountResult.WaterCharges;
            otherCharges = discountResult.OtherCharges;
            actualArrearDec = discountResult.Arrears;
            var overallDiscount = discountResult.OverallDiscount;

            // 1) Bill due on-time = charges + tax + arrears + fine + water + other - Overall Bill discount
            decimal billInDueDate = Math.Round(
                Math.Max(0m, amountDec + taxDec + actualArrearDec + fineTotalDec + waterCharges + otherCharges - overallDiscount),
                0);

            // 2) 10% surcharge on (Charges + Tax)
            decimal baseChargesAndTax = amountDec + taxDec;
            decimal surcharge = Math.Round(baseChargesAndTax * 0.10m, 0);

            // 3) Bill after due date: BillAmountAfterDueDate = BillAmountInDueDate + BillSurcharge
            decimal billAfterDue = Math.Round(billInDueDate + surcharge, 0);

            // Apply previous AdvanceAmount against Amount In Due Date
            var afterAdvance = MaintenanceAdvanceAmountApplier.Apply(
                (int)billInDueDate,
                (int)surcharge,
                (int)billAfterDue,
                previousAdvanceAmount);

            // 4) Tax and arrears as whole numbers (rounded)
            decimal taxAmount = Math.Round(taxDec, 0);
            decimal arrearsAmt = Math.Round(actualArrearDec, 0);

            var fullyCovered = afterAdvance.FullyCoveredByAdvance;
            var newBill = new MaintenanceBill
            {
                CustomerNo = customer.CustomerNo,
                CustomerName = customer.CustomerName,
                Btno = customer.BTNo,
                BillingMonth = month,
                BillingYear = year,

                // Assign the rounded values - cast to int to match database column types
                BillAmountInDueDate = afterAdvance.AmountInDueDate,
                BillSurcharge = afterAdvance.Surcharge,
                BillAmountAfterDueDate = afterAdvance.AmountAfterDueDate,
                AdvanceAmount = fullyCovered
                    ? afterAdvance.RemainingAdvance
                    : (previousAdvanceAmount > 0 ? 0 : null),
                TaxAmount = (int)taxAmount,
                Arrears = (int)arrearsAmt,
                MaintCharges = (int)amount,
                // Store Fine (sum of FineToCharge) and FineDept (Department name if any)
                Fine = (int)fineTotalDec,
                FineDept = fineDept,
                WaterCharges = (int)waterCharges,
                OtherCharges = (int)otherCharges,
                IssueDate = IssueDate,
                DueDate = DueDate,

                PaymentStatus = fullyCovered ? "Paid" : "unpaid",
                PaymentDate = fullyCovered ? DateOnly.FromDateTime(DateTime.Now) : null,
                PaidAmount = fullyCovered ? afterAdvance.AmountInDueDate : null,
                LastUpdated = DateTime.Now,
                BillingDate = DateOnly.FromDateTime(DateTime.Now),
                MeterNo = customer.MeterNo,
                PaymentMethod = "NA",
                BankDetail = "NA",
                ValidDate = DateOnly.FromDateTime(DateTime.Now.AddMonths(1)),
                InvoiceNo = null // Will be assigned later
            };

            _dbContext.MaintenanceBills.Add(newBill);
            _dbContext.SaveChanges();

            return newBill;
        }







        /// <summary>
        /// Loads Maintenance discounts for the customer BT keys and applies them for the bill month/year.
        /// </summary>
        private MaintenanceDiscountHelper.DiscountApplication ApplyMaintenanceDiscounts(
            CustomersMaintenance customer,
            string billingMonth,
            string billingYear,
            decimal maintCharges,
            decimal taxAmount,
            decimal waterCharges,
            decimal otherCharges,
            decimal arrears)
        {
            var keys = MaintenanceBillDuplicateChecker.CollectCustomerBtKeys(customer)
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .Select(k => k.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (keys.Count == 0)
            {
                return new MaintenanceDiscountHelper.DiscountApplication
                {
                    MaintCharges = maintCharges,
                    TaxAmount = taxAmount,
                    WaterCharges = waterCharges,
                    OtherCharges = otherCharges,
                    Arrears = arrears,
                    OverallDiscount = 0m
                };
            }

            var adjustments = _dbContext.Adjustments
                .AsNoTracking()
                .Where(a => a.BTNo != null
                            && keys.Contains(a.BTNo)
                            && a.BillingType != null
                            && a.BillingType.Trim().ToLower() == "maintenance")
                .ToList();

            return MaintenanceDiscountHelper.Apply(
                adjustments,
                billingMonth,
                billingYear,
                maintCharges,
                taxAmount,
                waterCharges,
                otherCharges,
                arrears);
        }

        private void AssignInvoiceNo(MaintenanceBill newBill)
        {
            // Per Requirement: YYYYMM + Last 5 digits of CUSTOMERNO
            // Example: 202601 + 22306 = 20260122306
            var now = DateTime.Now;
            var datePart = now.ToString("yyyyMM");
            var cust = string.IsNullOrWhiteSpace(newBill.CustomerNo) ? "00000" : newBill.CustomerNo.Trim();
            
            // Get last 5 digits of customerNo
            var lastFive = cust.Length >= 5 ? cust[^5..] : cust.PadLeft(5, '0');
            
            newBill.InvoiceNo = $"{datePart}{lastFive}";
            _dbContext.Update(newBill);
            _dbContext.SaveChanges();
        }





        /// <summary>
        /// Writes generation / pipeline messages to BillGenerationStatus only (not BillStatusMaint).
        /// </summary>
        private void PersistCustomerGenerationStatus(CustomersMaintenance customer, string generationMessage)
        {
            customer.BillGenerationStatus = generationMessage;
            _dbContext.Update(customer);
            _dbContext.SaveChanges();
        }





      

       


     
    }
}
