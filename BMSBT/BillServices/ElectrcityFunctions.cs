using BMSBT.Models.MyObjects;
using BMSBT.Models;
using System.Data.Entity;
using Microsoft.VisualBasic;
using DevExpress.XtraRichEdit.Commands;
using DevExpress.Xpo;

namespace BMSBT.BillServices
{
    public class ElectrcityFunctions
    {

        private readonly BmsbtContext dbContext;


        public ElectrcityFunctions(BmsbtContext _dbContext)
        {
            dbContext = _dbContext;
        }





        public string GenerateEBillForCustomer(int customerId, string currentBillingMonth, string currentBillingYear, string PreviousMonth, string previousYear, DateOnly? IssueDate, DateOnly? DueDate, DateOnly? ValidDate, string UserName)
        {
            double? arrears = 0;
            var customer = dbContext.CustomersDetails.FirstOrDefault(c => c.Uid == customerId);
            if (customer == null)
            {

                return $"Customer with ID {customerId} not found.";
            }




            bool isNetMeter = string.Equals(
                (customer.TariffType ?? string.Empty).Trim(),
                "Net Meter",
                StringComparison.OrdinalIgnoreCase);

            // Duplication check: Net Meter → ElectricityBillsNetMeter; else → EBill_Comparison
            bool billAlreadyExists = isNetMeter
                ? dbContext.ElectricityBillsNetMeters.Any(b =>
                    b.Btno == customer.Btno &&
                    b.BillingMonth == currentBillingMonth &&
                    b.BillingYear == currentBillingYear)
                : dbContext.EBillComparisons.Any(b =>
                    b.Btno == customer.Btno &&
                    b.BillingMonth == currentBillingMonth &&
                    b.BillingYear == currentBillingYear);

            if (billAlreadyExists)
            {
                return SetGenerationFailure(customer,
                    $"Bill Already Generated for {currentBillingMonth} {currentBillingYear}",
                    $"Bill already generated for customer {customer.CustomerName}.");
            }



            // Arrear Calcukation Here 
            if (isNetMeter)
            {
                int nmBillsCount = dbContext.ElectricityBillsNetMeters.Count(b => b.Btno == customer.Btno);
                if (nmBillsCount > 0)
                {
                    var previousNmBill = dbContext.ElectricityBillsNetMeters.FirstOrDefault(b =>
                        b.Btno == customer.Btno &&
                        b.BillingMonth == PreviousMonth &&
                        b.BillingYear == previousYear);

                    if (previousNmBill != null)
                    {
                        var billStatus = previousNmBill.PaymentStatus;
                        if (billStatus == "Partially Paid" || billStatus == "partially paid")
                        {
                            arrears = Convert.ToDouble(previousNmBill.BillAmountInDueDate) - Convert.ToDouble(previousNmBill.AmountPaid);
                        }
                        else if (billStatus == "UnPaid" || billStatus == "unpaid")
                        {
                            arrears = Convert.ToDouble(previousNmBill.BillAmountAfterDueDate);
                        }
                        else
                        {
                            arrears = 0;
                        }
                    }
                    else
                    {
                        return SetGenerationFailure(customer,
                            $"No bill found for {PreviousMonth} {previousYear}.",
                            $"No previous bill found for {PreviousMonth} {previousYear} for customer {customer.CustomerName}.");
                    }
                }
            }
            else
            {
                int billsCount = dbContext.ElectricityBills.Count(b => b.Btno == customer.Btno);
                if (billsCount > 0)
                {
                    var previousBill = dbContext.ElectricityBills.FirstOrDefault(b =>
                        b.Btno == customer.Btno &&
                        b.BillingMonth == PreviousMonth &&
                        b.BillingYear == previousYear);

                    if (previousBill != null)
                    {
                        var billStatus = previousBill.PaymentStatus;
                        if (billStatus == "Partially Paid" || billStatus == "partially paid")
                        {
                            arrears = Convert.ToDouble(previousBill.BillAmountInDueDate) - Convert.ToDouble(previousBill.AmountPaid);
                        }

                        else if (billStatus == "UnPaid" || billStatus == "unpaid")
                        {
                            arrears = Convert.ToDouble(previousBill.BillAmountAfterDueDate);
                        }
                        else
                        {
                            arrears = 0;
                        }
                    }
                    else
                    {
                        return SetGenerationFailure(customer,
                            $"No bill found for {PreviousMonth} {previousYear}.",
                            $"No previous bill found for {PreviousMonth} {previousYear} for customer {customer.CustomerName}.");
                    }
                }
            }




            //Reading Fetch from Db (trim-safe BTNo + Month + Year)
            var btno = (customer.Btno ?? string.Empty).Trim();
            var month = (currentBillingMonth ?? string.Empty).Trim();
            var year = (currentBillingYear ?? string.Empty).Trim();

            var reading = dbContext.ReadingSheets.FirstOrDefault(r =>
                r.Btno != null && r.Btno.Trim() == btno &&
                r.Month != null && r.Month.Trim() == month &&
                r.Year != null && r.Year.Trim() == year);

            if (reading == null)
            {
                return SetGenerationFailure(customer,
                    $"Reading sheet not found for {month} {year}",
                    $"Reading sheet not found for customer {customer.CustomerName}.");
            }

            //Units Diffrence calculation by reading subtraction Here 
            int unitDifference1 =Convert.ToInt32(reading.Present1) - Convert.ToInt32(reading.Previous1);
            decimal ? TotalUNits  = unitDifference1;

            if (reading.Previous1 < 0 || reading.Present1 < 0)
            {
                return SetGenerationFailure(customer,
                    $"Previous Or Present Reading cannot be Negative for {month} {year}",
                    $"Wrong Reading for customer {customer.CustomerName}.");
            }



            if (unitDifference1 < 0)
            {
                return SetGenerationFailure(customer,
                    $"Previous Reading cannot be Less Than Current Reading for {month} {year}",
                    $"Wrong Reading for customer {customer.CustomerName}.");
            }



            //Tarrif rate multiply units  to calculate Bill Amount 

            var tariff = dbContext.Tarrifs.AsNoTracking()
                        .FirstOrDefault(t => t.TarrifType == customer.Category);

            if (tariff == null)
            {
                return SetGenerationFailure(customer,
                    $"Tariff Not Found for {month} {year}",
                    $"Tariff not found for customer {customer.CustomerName}.");
            }


            // amount1 = Round(units × Rate1)  // GST-inclusive gross (use full Rate1, e.g. 60.00)
            int amount1 = (int)Math.Round(
                Convert.ToDouble(unitDifference1) * Convert.ToDouble(tariff.Rate1 ?? 0),
                0,
                MidpointRounding.AwayFromZero);

            // Minimum GST-inclusive amount before Energy/GST split
            // Residential: floor 250; Commercial: if < 350 then 600
            if (string.Equals(customer.TariffName?.Trim(), "Residential", StringComparison.OrdinalIgnoreCase)
                && amount1 < 250)
            {
                amount1 = 250;
            }
            else if (string.Equals(customer.TariffName?.Trim(), "Commercial", StringComparison.OrdinalIgnoreCase)
                && amount1 < 350)
            {
                amount1 = 600;
            }

            // FPA LOGIC: active FpaCharges → val1..val4 per period, sum into TotalFPA
            // Only when bill.TotalUnit > 50; otherwise FPA for that period = 0
            // val1 = Round(TotalUnits * FPARate, 0)
            // val2 = Round(val1 * 1.5 / 100, 0)
            // val3 = Round((val1 + val2) * 18 / 100, 0)
            // val4 (FPA) = val1 + val2 + val3
            double TotalFPACHAR = 0;
            var activeFpaCharges = dbContext.FpaCharges
                .Where(f => f.Status == true
                            && f.FpaMonth != null
                            && f.FpaMonth != ""
                            && f.FpaYear != null
                            && f.FpaYear != ""
                            && f.FpaRate != null)
                .Select(f => new { f.FpaMonth, f.FpaYear, f.FpaRate })
                .ToList();

            // Load this BTNo's bills once (SQL-filtered), then match FPA months in memory
            var fpaBillUnitsByPeriod = LoadBillUnitsByPeriodForFpa(customer.Btno, isNetMeter);

            foreach (var fpaSetup in activeFpaCharges)
            {
                var fpaMonth = fpaSetup.FpaMonth!.Trim();
                var fpaYear = fpaSetup.FpaYear!.Trim();
                var fpaRate = Convert.ToDouble(fpaSetup.FpaRate);
                var periodKey = $"{fpaMonth}|{fpaYear}";

                if (!fpaBillUnitsByPeriod.TryGetValue(periodKey, out var fpaBillUnits))
                {
                    return SetGenerationFailure(customer,
                        $"Bill for FPA not found for: {fpaMonth} {fpaYear}",
                        $"Bill for FPA not found for: {fpaMonth} {fpaYear} (BT No {customer.Btno}).");
                }

                double totalUnits = Convert.ToDouble(fpaBillUnits);
                double val4 = 0;
                if (totalUnits > 50)
                {
                    double val1 = Math.Round(totalUnits * fpaRate, 0);
                    double val2 = Math.Round(val1 * 1.5 / 100, 0);
                    double val3 = Math.Round((val1 + val2) * 18 / 100, 0);
                    val4 = val1 + val2 + val3;
                }

                TotalFPACHAR += val4;
            }

            //******************* FPA END HERE *****************// 

            //OPC — Round like Lotus (AwayFromZero); e.g. 5 × 9.9 → 50, not 49.5
            double? opcRate = GetTaxAmount("OPC", tariff.TarrifType);
            double opc = Math.Round(Convert.ToDouble(unitDifference1) * Convert.ToDouble(opcRate ?? 0), 0, MidpointRounding.AwayFromZero);

            //PTV FEES
            double? ptvFee = GetTaxAmount("PTVFee", customer.PlotType);

            // MDIAmount — Commercial only: MultiFactor × 1250 × ReadingSheet.MDIReading (MultiFactor = 1 for now)
            const double multiFactor = 1;
            double mdiAmount = 0;
            if (string.Equals(customer.TariffName?.Trim(), "Commercial", StringComparison.OrdinalIgnoreCase)
                && reading.MDIReading.HasValue)
            {
                mdiAmount = Math.Round(
                    multiFactor * 1250 * Convert.ToDouble(reading.MDIReading.Value),
                    0,
                    MidpointRounding.AwayFromZero);
            }

            // FURTHERTAX — only when CustomersDetail.FurtherTax = Yes AND TariffName = Commercial
            // amountFurtherTax = SumAmount + ExciseDuty + MDIFixedCharges + FinancialCost + SumAQTA
            // amountLess = Round(amountFurtherTax * 18/100, 0)
            // FurtherTax = Round((amountFurtherTax - amountLess) * 4/100, 0)
            // SumAmount = amount1 (units × Rate1 after minimum); MDIFixedCharges = MDIAmount; others = 0 for now
            double furtherTax = 0;
            if (string.Equals(customer.TariffName?.Trim(), "Commercial", StringComparison.OrdinalIgnoreCase)
                && string.Equals(customer.FurtherTax?.Trim(), "Yes", StringComparison.OrdinalIgnoreCase))
            {
                double sumAmount = Convert.ToDouble(amount1);
                double exciseduty = 0;
                double mdiFixedCharges = mdiAmount;
                double financialCost = 0;
                double sumAQTA = 0;

                double amountFurtherTax = sumAmount + exciseduty + mdiFixedCharges + financialCost + sumAQTA;
                double amountLess = Math.Round(amountFurtherTax * 18 / 100, 0, MidpointRounding.AwayFromZero);
                amountFurtherTax = amountFurtherTax - amountLess;
                furtherTax = Math.Round(amountFurtherTax * 4 / 100, 0, MidpointRounding.AwayFromZero);
            }

            // Shared commercial tax base (SalesTax / ExtraTax):
            // SumAmount + ExciseDuty + FinancialCost + SumAQTA + FPA + MDIFixedCharges
            double sumAmountTax = Convert.ToDouble(amount1);
            double excisedutyTax = 0;
            double financialCostTax = 0;
            double sumAQTATax = 0;
            double commercialTaxBase = sumAmountTax + excisedutyTax + financialCostTax + sumAQTATax + TotalFPACHAR + mdiAmount;

            // SALESTAX — Commercial + CustomersDetail.SalesTax = Yes
            // SumAmount <= 600 → 0
            // else strip 18%, then: base > 15000 → 7.5%, else → 5%
            double salesTaxAmount = 0;
            if (string.Equals(customer.TariffName?.Trim(), "Commercial", StringComparison.OrdinalIgnoreCase)
                && string.Equals(customer.SalesTax?.Trim(), "Yes", StringComparison.OrdinalIgnoreCase)
                && sumAmountTax > 600)
            {
                double billAmountForSalesTax = commercialTaxBase;
                double amountLess = Math.Round(billAmountForSalesTax * 18 / 100, 0, MidpointRounding.AwayFromZero);
                billAmountForSalesTax = billAmountForSalesTax - amountLess;
                // Threshold uses original base (before strip), matching Lotus If BillAmountForSalesTax > 15000
                if (commercialTaxBase > 15000)
                    salesTaxAmount = Math.Round(billAmountForSalesTax * 7.5 / 100, 0, MidpointRounding.AwayFromZero);
                else
                    salesTaxAmount = Math.Round(billAmountForSalesTax * 5 / 100, 0, MidpointRounding.AwayFromZero);
            }

            // EXTRATAX — Commercial + CustomersDetail.ExtraTax = Yes
            // SumAmount <= 600 → 0
            // else strip 18%, then: <=15000 → 7%; >15000 & <=50000 → 15%; >50000 → 17%
            double extraTaxAmount = 0;
            if (string.Equals(customer.TariffName?.Trim(), "Commercial", StringComparison.OrdinalIgnoreCase)
                && string.Equals(customer.ExtraTax?.Trim(), "Yes", StringComparison.OrdinalIgnoreCase)
                && sumAmountTax > 600)
            {
                double billAmountForExtraTax = commercialTaxBase;
                double amountLess = Math.Round(billAmountForExtraTax * 18 / 100, 0, MidpointRounding.AwayFromZero);
                double taxableBase = billAmountForExtraTax - amountLess;

                if (commercialTaxBase <= 15000)
                    extraTaxAmount = Math.Round(taxableBase * 7 / 100, 0, MidpointRounding.AwayFromZero);
                else if (commercialTaxBase <= 50000)
                    extraTaxAmount = Math.Round(taxableBase * 15 / 100, 0, MidpointRounding.AwayFromZero);
                else
                    extraTaxAmount = Math.Round(taxableBase * 17 / 100, 0, MidpointRounding.AwayFromZero);
            }

            // INCOMETAX — CustomersDetail.IncomeTax = Yes; SumAmount <= 600 → 0
            // Commercial: TaxableAmount = SumAmount − Round(SumAmount×18%,0)
            //   <= 500 → 0; >500 & <=20000 → Round(Taxable×10%,0);
            //   >20000 → 1950 + Round((Taxable−20000)×12%,0)
            // Residential (NTN empty): 0 for now (no residential rate provided)
            double incomeTaxAmount = 0;
            if (string.Equals(customer.IncomeTax?.Trim(), "Yes", StringComparison.OrdinalIgnoreCase)
                && sumAmountTax > 600
                && string.Equals(customer.TariffName?.Trim(), "Commercial", StringComparison.OrdinalIgnoreCase))
            {
                double taxableAmount = sumAmountTax;
                double amountLess = Math.Round(taxableAmount * 18 / 100, 0, MidpointRounding.AwayFromZero);
                taxableAmount = taxableAmount - amountLess;

                if (taxableAmount <= 500)
                {
                    incomeTaxAmount = 0;
                }
                else if (taxableAmount <= 20000)
                {
                    incomeTaxAmount = Math.Round(taxableAmount * 10 / 100, 0, MidpointRounding.AwayFromZero);
                }
                else
                {
                    incomeTaxAmount = Math.Round((taxableAmount - 20000) * 12 / 100, 0, MidpointRounding.AwayFromZero);
                    incomeTaxAmount = 1950 + incomeTaxAmount;
                }
            }

            //GST & ENERGY COAST — Lotus Round (AwayFromZero)
            var gst = GetTaxAmount("GST", customer.PlotType);
            double grossAmount = Convert.ToDouble(amount1);
            double calcgst = Math.Round(grossAmount - (grossAmount / 1.18), 0, MidpointRounding.AwayFromZero);
            double EnergyCoast = grossAmount - calcgst;

            // BillAmount / TotalBill
            double billAmount = Math.Round(
                EnergyCoast + opc + Convert.ToDouble(ptvFee ?? 0) + calcgst + TotalFPACHAR
                + furtherTax + mdiAmount + salesTaxAmount + extraTaxAmount + incomeTaxAmount,
                0,
                MidpointRounding.AwayFromZero);

            // Calculate surcharge as 10% of EnergyCoast and round that as well
            double surcharge = Math.Round(EnergyCoast * 10 / 100, 0, MidpointRounding.AwayFromZero);


            int RoundToNearestTen(decimal value)
            {
                int intValue = (int)Math.Floor(value);
                int remainder = intValue % 10;
                if (remainder >= 5)
                    return intValue + (10 - remainder); // round up
                else
                    return intValue - remainder;        // round down
            }


            // Create the new bill: Net Meter → ElectricityBillsNetMeter; else → EBill_Comparison
            string invoiceMonth = DateTime.ParseExact(currentBillingMonth, "MMMM", null).ToString("MM");
            string invoiceYear = DateTime.ParseExact(currentBillingYear, "yyyy", null).ToString("yyyy");
            var customerNo = customer.CustomerNo ?? string.Empty;
            var paddedCustomerNo = customerNo.PadLeft(5, '0');
            var invoiceNo = $"{invoiceYear}{invoiceMonth}{paddedCustomerNo.Substring(Math.Max(0, paddedCustomerNo.Length - 5))}";

            if (isNetMeter)
            {
                var newNmBill = new ElectricityBillNetMeter
                {
                    CustomerNo = customer.CustomerNo,
                    Btno = customer.Btno,
                    BillingMonth = currentBillingMonth,
                    BillingYear = currentBillingYear,
                    EnergyCoast = Convert.ToInt32(EnergyCoast),
                    CurrentBill = Math.Round(Convert.ToDecimal(billAmount)),
                    BillAmountInDueDate = RoundToNearestTen(Convert.ToDecimal(billAmount) + Convert.ToDecimal(arrears)),
                    BillSurcharge = (int?)surcharge,
                    BillAmountAfterDueDate = RoundToNearestTen(Convert.ToDecimal(billAmount) + Convert.ToDecimal(surcharge) + Convert.ToDecimal(arrears)),
                    CustomerName = customer.CustomerName,
                    IssueDate = IssueDate,
                    DueDate = DueDate,
                    ValidDate = ValidDate,
                    MeterType = customer.MeterType,
                    MeterNo = customer.MeterNo,
                    Sector = customer.Sector,
                    Block = customer.Block,
                    Opc = Convert.ToDecimal(opc),
                    Ptvfee = Convert.ToDecimal(ptvFee),
                    Furthertax = Convert.ToDecimal(furtherTax),
                    Gst = Convert.ToDecimal(calcgst),
                    PreviousReading1 = reading.Previous1,
                    CurrentReading1 = reading.Present1,
                    PreviousReading2 = reading.Previous2,
                    CurrentReading2 = reading.Present2,
                    PreviousSolarReading = reading.Previous3,
                    CurrentSolarReading = reading.Present3,
                    Difference1 = unitDifference1,
                    TotalUnit = TotalUNits,
                    BillAmount = Convert.ToDecimal(billAmount),
                    Arrears = Convert.ToDecimal(arrears),
                    FPACHARGES = Convert.ToDecimal(TotalFPACHAR),
                    AmountPaid = 0,
                    PaymentStatus = "Unpaid",
                    CreatedBy = UserName,
                    CreateOn = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    TariffType = customer.TariffType,
                    InvoiceNo = invoiceNo,
                };

                dbContext.ElectricityBillsNetMeters.Add(newNmBill);
                customer.BillStatus = $"Bill Generated (Net Meter) for {currentBillingMonth} {currentBillingYear}";
            }
            else
            {
                var newBill = new EBillComparison
                {
                    CustomerNo = customer.CustomerNo,
                    Btno = customer.Btno,
                    BillingMonth = currentBillingMonth,
                    BillingYear = currentBillingYear,
                    EnergyCoast = Convert.ToInt32(EnergyCoast),
                    CurrentBill = Math.Round(Convert.ToDecimal(billAmount)),
                    BillAmountInDueDate = RoundToNearestTen(Convert.ToDecimal(billAmount) + Convert.ToDecimal(arrears)),
                    BillSurcharge = (int?)surcharge,
                    BillAmountAfterDueDate = RoundToNearestTen(Convert.ToDecimal(billAmount) + Convert.ToDecimal(surcharge) + Convert.ToDecimal(arrears)),

                    CustomerName = customer.CustomerName,
                    IssueDate = IssueDate,
                    DueDate = DueDate,
                    ValidDate = ValidDate,
                    MeterType = customer.MeterType,
                    MeterNo = customer.MeterNo,
                    Sector = customer.Sector,
                    Block = customer.Block,
                    Opc = Convert.ToDecimal(opc),
                    Ptvfee = Convert.ToDecimal(ptvFee),
                    Furthertax = Convert.ToDecimal(furtherTax),
                    Gst = Convert.ToDecimal(calcgst),
                    PreviousReading1 = reading.Previous1,
                    CurrentReading1 = reading.Present1,
                    PreviousReading2 = reading.Previous2,
                    CurrentReading2 = reading.Present2,
                    PreviousSolarReading = reading.Previous3,
                    CurrentSolarReading = reading.Present3,
                    Difference1 = unitDifference1,

                    TotalUnit = TotalUNits,
                    BillAmount = Convert.ToDecimal(billAmount),
                    Arrears = Convert.ToDecimal(arrears),

                    FPACHARGES = Convert.ToDecimal(TotalFPACHAR),
                    MDIAmount = Convert.ToDecimal(mdiAmount),
                    SalesTax = Convert.ToDecimal(salesTaxAmount),
                    ExtraTax = Convert.ToDecimal(extraTaxAmount),
                    IncomeTax = Convert.ToDecimal(incomeTaxAmount),
                    AmountPaid = 0,
                    PaymentStatus = "Unpaid",
                    CreatedBy = UserName,
                    CreateOn = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    InvoiceNo = invoiceNo,
                };

                dbContext.EBillComparisons.Add(newBill);
                customer.BillStatus = $"Bill Generated (Comparison) for {currentBillingMonth} {currentBillingYear}";
            }

            customer.BillGenerationStatus = null;
            dbContext.Update(customer);
            dbContext.SaveChanges();

            return $"Bill created successfully for customer {customer.CustomerName}.";
        }

        private string SetGenerationFailure(CustomersDetail customer, string statusMessage, string returnMessage)
        {
            customer.BillStatus = statusMessage;
            // Column is varchar(500); keep in sync if DB length changes
            customer.BillGenerationStatus = returnMessage.Length <= 500
                ? returnMessage
                : returnMessage.Substring(0, 500);
            dbContext.Update(customer);
            dbContext.SaveChanges();
            return returnMessage;
        }

        /// <summary>
        /// Loads TotalUnit by billing period for one BTNo (SQL filtered by BTNo only).
        /// Key format: "{Month}|{Year}" (trimmed).
        /// </summary>
        private Dictionary<string, decimal> LoadBillUnitsByPeriodForFpa(string? btno, bool isNetMeter)
        {
            var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(btno))
            {
                return result;
            }

            var trimmedBtno = btno.Trim();

            void AddPeriod(string? month, string? year, decimal? totalUnit)
            {
                if (string.IsNullOrWhiteSpace(month) || string.IsNullOrWhiteSpace(year))
                {
                    return;
                }

                var key = $"{month.Trim()}|{year.Trim()}";
                if (!result.ContainsKey(key))
                {
                    result[key] = totalUnit ?? 0m;
                }
            }

            if (isNetMeter)
            {
                foreach (var row in dbContext.ElectricityBillsNetMeters
                    .Where(b => b.Btno == trimmedBtno)
                    .Select(b => new { b.BillingMonth, b.BillingYear, b.TotalUnit })
                    .ToList())
                {
                    AddPeriod(row.BillingMonth, row.BillingYear, row.TotalUnit);
                }

                return result;
            }

            foreach (var row in dbContext.ElectricityBills
                .Where(b => b.Btno == trimmedBtno)
                .Select(b => new { b.BillingMonth, b.BillingYear, b.TotalUnit })
                .ToList())
            {
                AddPeriod(row.BillingMonth, row.BillingYear, row.TotalUnit);
            }

            foreach (var row in dbContext.EBillComparisons
                .Where(b => b.Btno == trimmedBtno)
                .Select(b => new { b.BillingMonth, b.BillingYear, b.TotalUnit })
                .ToList())
            {
                AddPeriod(row.BillingMonth, row.BillingYear, row.TotalUnit);
            }

            return result;
        }

        private double ?GetTaxAmount(string taxName, string TarrifType)
        {
            return dbContext.TaxInformations
                .Where(t => t.TaxName == taxName && (t.ApplicableFor == TarrifType || t.ApplicableFor == "All"))
                .Sum(t => (double)t.TaxRate);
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

    }
}
