using BMSBT.Models.MyObjects;
using BMSBT.Models;
using BMSBT.Services;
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
                        var billStatus = (previousNmBill.PaymentStatus ?? string.Empty).Trim();
                        // Partially Paid: arrears = AmountAfterDueDate − AmountPaid (e.g. 49000 − 40000 = 9000)
                        if (string.Equals(billStatus, "Partially Paid", StringComparison.OrdinalIgnoreCase))
                        {
                            arrears = Math.Max(0,
                                Convert.ToDouble(previousNmBill.BillAmountAfterDueDate ?? 0)
                                - Convert.ToDouble(previousNmBill.AmountPaid ?? 0));
                        }
                        else if (string.Equals(billStatus, "UnPaid", StringComparison.OrdinalIgnoreCase)
                                 || string.Equals(billStatus, "Unpaid", StringComparison.OrdinalIgnoreCase))
                        {
                            arrears = Convert.ToDouble(previousNmBill.BillAmountAfterDueDate ?? 0);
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
                        var billStatus = (previousBill.PaymentStatus ?? string.Empty).Trim();
                        // Partially Paid: arrears = AmountAfterDueDate − AmountPaid (e.g. 49000 − 40000 = 9000)
                        if (string.Equals(billStatus, "Partially Paid", StringComparison.OrdinalIgnoreCase))
                        {
                            arrears = Math.Max(0,
                                Convert.ToDouble(previousBill.BillAmountAfterDueDate ?? 0)
                                - Convert.ToDouble(previousBill.AmountPaid ?? 0));
                        }
                        else if (string.Equals(billStatus, "UnPaid", StringComparison.OrdinalIgnoreCase)
                                 || string.Equals(billStatus, "Unpaid", StringComparison.OrdinalIgnoreCase))
                        {
                            arrears = Convert.ToDouble(previousBill.BillAmountAfterDueDate ?? 0);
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

            // BSC (Bahria Self Consumption): Arrears always 0
            bool isBsc = IsBscTariff(customer.TariffName);
            if (isBsc)
            {
                arrears = 0;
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

            // Units = (ReadingCurrent − ReadingPrevious) × MultiFactor
            // MultiFactor = CustomersDetail.MF (null / <= 0 → 1)
            // Difference1 = raw meter difference (without MF); TotalUnit = Round(Units × MultiFactor, 0)
            int unitDifference1 = Convert.ToInt32(reading.Present1) - Convert.ToInt32(reading.Previous1);
            int mfFromCustomer = customer.MF ?? 0;
            int multiFactor = mfFromCustomer > 0 ? mfFromCustomer : 1;
            decimal? TotalUNits = (decimal)RoundPlaces((double)unitDifference1 * multiFactor, 0);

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

            // Special Discount: if Units > 300 → Units = Units − 300 (else keep Units)
            // Difference1 stays as raw meter difference; billable TotalUnit / amount use SpecialUnits
            if (IsSpecialDiscountTariff(customer.TariffName) && (TotalUNits ?? 0m) > 300m)
            {
                TotalUNits = (decimal)RoundPlaces((double)((TotalUNits ?? 0m) - 300m), 0);
            }

            int billableUnits = (int)(TotalUNits ?? 0m);

            //Tarrif rate multiply units  to calculate Bill Amount 

            var tariff = dbContext.Tarrifs.AsNoTracking()
                        .FirstOrDefault(t => t.TarrifType == customer.Category);

            if (tariff == null)
            {
                return SetGenerationFailure(customer,
                    $"Tariff Not Found for {month} {year}",
                    $"Tariff not found for customer {customer.CustomerName}.");
            }


            // Rate used for EnergyCoast / GST (saved on bill as UnitRate)
            decimal unitRate = tariff.Rate1 ?? 0m;

            // EnergyCoast (gross, GST-inclusive) = Billable Units × Rate
            // Example: 320 × 54.5 = 17440
            int amount1 = (int)Math.Round(
                Convert.ToDouble(billableUnits) * Convert.ToDouble(unitRate),
                0,
                MidpointRounding.AwayFromZero);

            // Minimum GST-inclusive amount before Energy/GST split (Lotus)
            // Residential < 500 → 250; Commercial < 350 → 600; Special Discount < 350 → 350
            // e.g. Residential 8 * 54.5 = 436 → BillAmount = 250
            if (string.Equals(customer.TariffName?.Trim(), "Residential", StringComparison.OrdinalIgnoreCase)
                && amount1 < 500)
            {
                amount1 = 250;
            }
            else if (string.Equals(customer.TariffName?.Trim(), "Commercial", StringComparison.OrdinalIgnoreCase)
                && amount1 < 350)
            {
                amount1 = 600;
            }
            else if (IsSpecialDiscountTariff(customer.TariffName)
                && amount1 < 350)
            {
                amount1 = 350;
            }

            // FPA LOGIC: pick FpaCharges by current BillingMonth + BillingYear
            // BSC: FPA always 0 (no FPA lookup / no missing-FPA failure)
            // If no matching BillingMonth/BillingYear → FPA = 0
            // Else use that row's FPARate; units from that row's FpaMonth/FpaYear
            // Only when bill.TotalUnit > 50; otherwise FPA = 0
            // val1 = Round(TotalUnits * FPARate, 0)
            // val2 = Round(val1 * 1.5 / 100, 0)
            // val3 = Round((val1 + val2) * 18 / 100, 0)
            // val4 (FPA) = val1 + val2 + val3
            double TotalFPACHAR = 0;
            if (!isBsc)
            {
                var billingMonthKey = (currentBillingMonth ?? string.Empty).Trim();
                var billingYearKey = (currentBillingYear ?? string.Empty).Trim();

                var fpaCandidates = dbContext.FpaCharges
                    .Where(f => f.Status == true
                                && f.BillingMonth != null
                                && f.BillingMonth != ""
                                && f.BillingYear != null
                                && f.BillingYear != ""
                                && f.FpaRate != null)
                    .Select(f => new { f.BillingMonth, f.BillingYear, f.FpaMonth, f.FpaYear, f.FpaRate })
                    .ToList();

                var fpaSetup = fpaCandidates.FirstOrDefault(f =>
                    string.Equals(f.BillingMonth!.Trim(), billingMonthKey, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(f.BillingYear!.Trim(), billingYearKey, StringComparison.OrdinalIgnoreCase));

                if (fpaSetup != null)
                {
                    var fpaMonth = (fpaSetup.FpaMonth ?? string.Empty).Trim();
                    var fpaYear = (fpaSetup.FpaYear ?? string.Empty).Trim();
                    var fpaRate = Convert.ToDouble(fpaSetup.FpaRate);
                    var periodKey = $"{fpaMonth}|{fpaYear}";

                    var fpaBillUnitsByPeriod = LoadBillUnitsByPeriodForFpa(customer.Btno, isNetMeter);

                    if (string.IsNullOrEmpty(fpaMonth)
                        || string.IsNullOrEmpty(fpaYear)
                        || !fpaBillUnitsByPeriod.TryGetValue(periodKey, out var fpaBillUnits))
                    {
                        return SetGenerationFailure(customer,
                            $"Bill for FPA not found for: {fpaMonth} {fpaYear}",
                            $"Bill for FPA not found for: {fpaMonth} {fpaYear} (BT No {customer.Btno}).");
                    }

                    double totalUnits = Convert.ToDouble(fpaBillUnits);
                    if (totalUnits > 50)
                    {
                        double val1 = Math.Round(totalUnits * fpaRate, 0);
                        double val2 = Math.Round(val1 * 1.5 / 100, 0);
                        double val3 = Math.Round((val1 + val2) * 18 / 100, 0);
                        TotalFPACHAR = val1 + val2 + val3;
                    }
                }
            }

            //******************* FPA END HERE *****************// 

            // OPC = Round(Units × OPC Rate, 0); BSC: OPC = 0
            double opc = 0;
            if (!isBsc)
            {
                double? opcRate = GetTaxAmount("OPC", tariff.TarrifType);
                opc = RoundPlaces(Convert.ToDouble(billableUnits) * Convert.ToDouble(opcRate ?? 0), 0);
            }

            //PTV FEES (tax config — used in bill total)
            // BSC: PTVFee = 0 (Lotus Else branch when TariffName is not Res/Comm/Special Discount)
            double? ptvFee = isBsc ? 0 : GetTaxAmount("PTVFee", customer.PlotType);

            // MDIAmount — Commercial only (Plot_Category ≈ TariffName / Category / PlotType):
            // MultiFactor = CustomersDetail.MF (null/empty → 1)
            // MDIReading  = ReadingSheet.MDIReading (null → 0)
            // MDIAmount   = MultiFactor × 1250 × MDIReading
            // Same calculated value is written to EBill_Comparison.PTVFee and EBill_Comparison.MDIAmount
            bool isCommercial = string.Equals(customer.TariffName?.Trim(), "Commercial", StringComparison.OrdinalIgnoreCase)
                || string.Equals(customer.Category?.Trim(), "Commercial", StringComparison.OrdinalIgnoreCase)
                || string.Equals(customer.PlotType?.Trim(), "Commercial", StringComparison.OrdinalIgnoreCase);

            double mdiAmount = 0;
            if (isCommercial)
            {
                // Same MultiFactor as units (CustomersDetail.MF; null/<=0 → 1)
                double mdiMultiFactor = multiFactor;
                double mdiReading = reading.MDIReading.HasValue
                    ? Convert.ToDouble(reading.MDIReading.Value)
                    : 0;

                mdiAmount = mdiMultiFactor * 1250 * mdiReading;
            }

            // GST = Round(SumAmount_raw − (SumAmount_raw/1.18), 0); SumAmount/EnergyCoast = raw − GST
            // BSC: GST = 0 and EnergyCoast stays as full SumAmount_raw (no 1.18 split)
            var gst = GetTaxAmount("GST", customer.PlotType); // loaded for config; split uses hard-coded 1.18
            double sumAmountRaw = Convert.ToDouble(amount1);
            double EnergyCoast = sumAmountRaw;
            double calcGst = 0;
            if (!isBsc)
            {
                calcGst = RoundPlaces(EnergyCoast - (EnergyCoast / 1.18), 0);
                EnergyCoast = EnergyCoast - calcGst;
            }
            double calcgst = calcGst; // keep existing downstream variable name

            // --- Further Tax components (Lotus AddFurtherTax) ---
            // SumAQTA = Round(Units × 1.5965, 0); BSC: 0
            // ExciseDuty = Round((SumAmount + SumAQTA) × 1.5 / 100, 0); BSC: 0
            // FinancialCost = Round(Units × 1.43, 0); BSC: 0
            // MDIFixedCharges = Round(MDIRate × MDIFactor × MultiFactor, 0); only A-2-c, else 0
            // Base = SumAmount + ExciseDuty + MDIFixedCharges + FinancialCost + SumAQTA
            // FurtherTax = Round((Base − Round(Base×18%,0)) × 4%, 0)
            const double AqtaRate = 1.5965;
            const double FinancialCostRate = 1.43;
            const double MdiRate = 1250; // Lotus MDIRate

            double sumAqta = 0;
            double financialCost = 0;
            double exciseDuty = 0;
            double mdiFixedCharges = 0;

            if (!isBsc)
            {
                sumAqta = RoundPlaces(Convert.ToDouble(billableUnits) * AqtaRate, 0);
                financialCost = RoundPlaces(Convert.ToDouble(billableUnits) * FinancialCostRate, 0);
                exciseDuty = RoundPlaces((EnergyCoast + sumAqta) * 1.5 / 100, 0);

                if (IsA2cCategory(customer.Category, customer.TariffName, customer.PlotType))
                {
                    double mdiFactor = reading.MDIReading.HasValue
                        ? Convert.ToDouble(reading.MDIReading.Value)
                        : 0;
                    mdiFixedCharges = RoundPlaces(MdiRate * mdiFactor * multiFactor, 0);
                }
            }

            // FurtherTax only when:
            //   SumAmount > 600 AND TariffName = Commercial AND FurtherTax_Flag = Yes
            // SumAmount = EnergyCoast (after GST split)
            double furtherTax = 0;
            bool isCommercialTariff = string.Equals(
                (customer.TariffName ?? string.Empty).Trim(),
                "Commercial",
                StringComparison.OrdinalIgnoreCase);

            if (EnergyCoast > 600
                && isCommercialTariff
                && string.Equals(customer.FurtherTax?.Trim(), "Yes", StringComparison.OrdinalIgnoreCase))
            {
                // Step 1: Base
                double furtherTaxBase = EnergyCoast + exciseDuty + mdiFixedCharges + financialCost + sumAqta;
                // Step 2: amountLess = Round(Base × 18%, 0)
                double amountLess = RoundPlaces(furtherTaxBase * 18 / 100, 0);
                // Step 3: amountFurtherTax = Base − amountLess
                double amountFurtherTax = furtherTaxBase - amountLess;
                // Step 4: FurtherTax = Round(amountFurtherTax × 4%, 0)
                furtherTax = RoundPlaces(amountFurtherTax * 4 / 100, 0);
            }

            // ExtraTax / IncomeTax base = EnergyCoast; SalesTax base = EnergyCoast + FPA
            double sumAmountTax = Convert.ToDouble(amount1);
            double taxBaseEnergy = EnergyCoast;

            // SalesTax = Round((Amount − 18%) × 7.5% / 5%, 0) — Commercial + SalesTax=Yes
            double salesTaxAmount = 0;
            if (!isBsc
                && string.Equals(customer.TariffName?.Trim(), "Commercial", StringComparison.OrdinalIgnoreCase)
                && string.Equals(customer.SalesTax?.Trim(), "Yes", StringComparison.OrdinalIgnoreCase)
                && sumAmountTax > 600)
            {
                double salesTaxBase = EnergyCoast + TotalFPACHAR;
                double billAmountForSalesTax = salesTaxBase;
                double amountLess = RoundPlaces(billAmountForSalesTax * 18 / 100, 0);
                billAmountForSalesTax = billAmountForSalesTax - amountLess;
                // Threshold uses original base (before strip)
                if (salesTaxBase > 15000)
                    salesTaxAmount = RoundPlaces(billAmountForSalesTax * 7.5 / 100, 0);
                else
                    salesTaxAmount = RoundPlaces(billAmountForSalesTax * 5 / 100, 0);
            }

            // ExtraTax = Round((Amount − 18%) × 7% / 15% / 17%, 0) — Commercial + ExtraTax=Yes
            double extraTaxAmount = 0;
            if (!isBsc
                && string.Equals(customer.TariffName?.Trim(), "Commercial", StringComparison.OrdinalIgnoreCase)
                && string.Equals(customer.ExtraTax?.Trim(), "Yes", StringComparison.OrdinalIgnoreCase)
                && sumAmountTax > 600)
            {
                double billAmountForExtraTax = taxBaseEnergy;
                double amountLess = RoundPlaces(billAmountForExtraTax * 18 / 100, 0);
                double taxableBase = billAmountForExtraTax - amountLess;

                if (taxBaseEnergy <= 15000)
                    extraTaxAmount = RoundPlaces(taxableBase * 7 / 100, 0);
                else if (taxBaseEnergy <= 50000)
                    extraTaxAmount = RoundPlaces(taxableBase * 15 / 100, 0);
                else
                    extraTaxAmount = RoundPlaces(taxableBase * 17 / 100, 0);
            }

            // IncomeTax = Round(Amount × 10%, 0) / Round((Amount−20000) × 12%, 0) + 1950
            double incomeTaxAmount = 0;
            if (!isBsc
                && string.Equals(customer.IncomeTax?.Trim(), "Yes", StringComparison.OrdinalIgnoreCase)
                && sumAmountTax > 600
                && string.Equals(customer.TariffName?.Trim(), "Commercial", StringComparison.OrdinalIgnoreCase))
            {
                double taxableAmount = taxBaseEnergy;
                double amountLess = RoundPlaces(taxableAmount * 18 / 100, 0);
                taxableAmount = taxableAmount - amountLess;

                if (taxableAmount <= 500)
                {
                    incomeTaxAmount = 0;
                }
                else if (taxableAmount <= 20000)
                {
                    incomeTaxAmount = RoundPlaces(taxableAmount * 10 / 100, 0);
                }
                else
                {
                    incomeTaxAmount = RoundPlaces((taxableAmount - 20000) * 12 / 100, 0);
                    incomeTaxAmount = 1950 + incomeTaxAmount;
                }
            }

            // CurrentBill (tax PTV + MDI both included when applicable)
            double billAmount = RoundPlaces(
                EnergyCoast + opc + Convert.ToDouble(ptvFee ?? 0) + calcgst + TotalFPACHAR
                + furtherTax + mdiAmount + salesTaxAmount + extraTaxAmount + incomeTaxAmount,
                0);

            // BillSurcharge = Round(AmountSurcharge × 10%, 0)
            double surcharge = RoundPlaces(EnergyCoast * 10 / 100, 0);

            // BillAmountInDueDate = Round(CurrentBill + Arrears, -1) → nearest 10
            int amountInDueDate = (int)RoundPlaces(
                Convert.ToDouble(billAmount) + Convert.ToDouble(arrears ?? 0), -1);
            int amountAfterDueDate = (int)RoundPlaces(
                Convert.ToDouble(billAmount) + Convert.ToDouble(surcharge) + Convert.ToDouble(arrears ?? 0), -1);
            int surchargeInt = (int)surcharge;

            // Previous month AdvanceAmount (> 0) reduces / pays the current bill
            // If advance >= AmountInDueDate → Paid, RemainingAdvance = advance - AmountInDueDate
            // If advance < AmountInDueDate → AmountInDueDate -= advance, AdvanceAmount = 0, Unpaid
            int previousAdvance = GetPreviousAdvanceAmount(
                customer.Btno, PreviousMonth, previousYear, isNetMeter);

            var advanceResult = MaintenanceAdvanceAmountApplier.Apply(
                amountInDueDate, surchargeInt, amountAfterDueDate, previousAdvance);

            amountInDueDate = advanceResult.AmountInDueDate;
            surchargeInt = advanceResult.Surcharge;
            amountAfterDueDate = advanceResult.AmountAfterDueDate;

            string paymentStatus = advanceResult.FullyCoveredByAdvance ? "Paid" : "Unpaid";
            int amountPaid = advanceResult.FullyCoveredByAdvance ? amountInDueDate : 0;
            int? currentAdvanceAmount = previousAdvance > 0
                ? (advanceResult.FullyCoveredByAdvance
                    ? Math.Max(0, advanceResult.RemainingAdvance)
                    : 0)
                : null;

            string? advanceHistory = null;
            if (previousAdvance > 0)
            {
                advanceHistory = advanceResult.FullyCoveredByAdvance
                    ? $"[{DateTime.Now:dd-MMM-yyyy HH:mm}] Advance {previousAdvance} applied; bill Paid; RemainingAdvance={currentAdvanceAmount ?? 0}"
                    : $"[{DateTime.Now:dd-MMM-yyyy HH:mm}] Advance {previousAdvance} applied; AmountInDue reduced; AdvanceAmount=0";
                ClearPreviousAdvanceAmount(customer.Btno, PreviousMonth, previousYear, isNetMeter);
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
                    BillAmountInDueDate = amountInDueDate,
                    BillSurcharge = surchargeInt,
                    BillAmountAfterDueDate = amountAfterDueDate,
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
                    AmountPaid = amountPaid,
                    AdvanceAmount = currentAdvanceAmount,
                    PaymentStatus = paymentStatus,
                    PaymentDate = advanceResult.FullyCoveredByAdvance ? DateOnly.FromDateTime(DateTime.Today) : null,
                    History = advanceHistory,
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
                    BillAmountInDueDate = amountInDueDate,
                    BillSurcharge = surchargeInt,
                    BillAmountAfterDueDate = amountAfterDueDate,

                    CustomerName = customer.CustomerName,
                    IssueDate = IssueDate,
                    DueDate = DueDate,
                    ValidDate = ValidDate,
                    MeterType = customer.MeterType,
                    MeterNo = customer.MeterNo,
                    Sector = customer.Sector,
                    Block = customer.Block,
                    Opc = Convert.ToDecimal(opc),
                    Ptvfee = Convert.ToDecimal(ptvFee ?? 0),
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
                    UnitRate = unitRate,
                    BillAmount = Convert.ToDecimal(billAmount),
                    Arrears = Convert.ToDecimal(arrears),

                    FPACHARGES = Convert.ToDecimal(TotalFPACHAR),
                    MDIAmount = Convert.ToDecimal(mdiAmount),
                    SalesTax = Convert.ToDecimal(salesTaxAmount),
                    ExtraTax = Convert.ToDecimal(extraTaxAmount),
                    IncomeTax = Convert.ToDecimal(incomeTaxAmount),
                    // MF@ = CustomersDetail.MF (factor used in Units formula)
                    MfAt = multiFactor,
                    AmountPaid = amountPaid,
                    AdvanceAmount = currentAdvanceAmount,
                    PaymentStatus = paymentStatus,
                    PaymentDate = advanceResult.FullyCoveredByAdvance ? DateOnly.FromDateTime(DateTime.Today) : null,
                    History = advanceHistory,
                    CreatedBy = UserName,
                    CreateOn = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    InvoiceNo = invoiceNo,
                };

                // MDI calculated value must be stored in BOTH PTVFee and MDIAmount
                if (mdiAmount != 0)
                {
                    var mdiDecimal = Convert.ToDecimal(mdiAmount);
                    newBill.MDIAmount = mdiDecimal;
                    newBill.Ptvfee = mdiDecimal;
                }

                dbContext.EBillComparisons.Add(newBill);
                customer.BillStatus = $"Bill Generated (Comparison) for {currentBillingMonth} {currentBillingYear}";
            }

            customer.BillGenerationStatus = null;
            dbContext.Update(customer);
            dbContext.SaveChanges();

            return $"Bill created successfully for customer {customer.CustomerName}.";
        }

        /// <summary>
        /// VB/Lotus-style Round(number, places).
        /// places = 0 → nearest integer; places = -1 → nearest 10.
        /// </summary>
        private static double RoundPlaces(double number, int places)
        {
            double scale = Math.Pow(10, places);
            return Math.Round(number * scale, MidpointRounding.AwayFromZero) / scale;
        }

        /// <summary>
        /// MDIFixedCharges apply only for A-2-c (Category / TariffName / PlotType).
        /// </summary>
        private static bool IsA2cCategory(string? category, string? tariffName, string? plotType)
        {
            static bool IsA2c(string? value)
            {
                var v = (value ?? string.Empty).Trim();
                if (v.Length == 0) return false;
                return string.Equals(v, "A-2-c", StringComparison.OrdinalIgnoreCase)
                       || string.Equals(v, "A2-c", StringComparison.OrdinalIgnoreCase)
                       || string.Equals(v, "A2c", StringComparison.OrdinalIgnoreCase)
                       || v.Contains("A-2-c", StringComparison.OrdinalIgnoreCase);
            }

            return IsA2c(category) || IsA2c(tariffName) || IsA2c(plotType);
        }

        /// <summary>
        /// TariffName "Special Discount" (also accepts common misspelling "Special Disount").
        /// </summary>
        private static bool IsSpecialDiscountTariff(string? tariffName)
        {
            var name = (tariffName ?? string.Empty).Trim();
            return string.Equals(name, "Special Discount", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(name, "Special Disount", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// TariffName BSC / Bahria Self Consumption (also "BSC  -  Multi Meter").
        /// </summary>
        private static bool IsBscTariff(string? tariffName)
        {
            var name = (tariffName ?? string.Empty).Trim();
            return name.StartsWith("BSC", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Reads AdvanceAmount from previous billing period (live / comparison / net meter).
        /// </summary>
        private int GetPreviousAdvanceAmount(string? btno, string previousMonth, string previousYear, bool isNetMeter)
        {
            if (string.IsNullOrWhiteSpace(btno)
                || string.IsNullOrWhiteSpace(previousMonth)
                || string.IsNullOrWhiteSpace(previousYear))
            {
                return 0;
            }

            var bt = btno.Trim();
            var month = previousMonth.Trim();
            var year = previousYear.Trim();

            if (isNetMeter)
            {
                var nm = dbContext.ElectricityBillsNetMeters
                    .Where(b => b.Btno != null && b.Btno.Trim() == bt
                                && b.BillingMonth != null && b.BillingMonth.Trim() == month
                                && b.BillingYear != null && b.BillingYear.Trim() == year
                                && b.AdvanceAmount != null && b.AdvanceAmount > 0)
                    .OrderByDescending(b => b.Uid)
                    .Select(b => b.AdvanceAmount)
                    .FirstOrDefault();
                return nm ?? 0;
            }

            var live = dbContext.ElectricityBills
                .Where(b => b.Btno != null && b.Btno.Trim() == bt
                            && b.BillingMonth != null && b.BillingMonth.Trim() == month
                            && b.BillingYear != null && b.BillingYear.Trim() == year
                            && b.AdvanceAmount != null && b.AdvanceAmount > 0)
                .OrderByDescending(b => b.Uid)
                .Select(b => b.AdvanceAmount)
                .FirstOrDefault();
            if (live.HasValue && live.Value > 0)
                return live.Value;

            var comparison = dbContext.EBillComparisons
                .Where(b => b.Btno != null && b.Btno.Trim() == bt
                            && b.BillingMonth != null && b.BillingMonth.Trim() == month
                            && b.BillingYear != null && b.BillingYear.Trim() == year
                            && b.AdvanceAmount != null && b.AdvanceAmount > 0)
                .OrderByDescending(b => b.Uid)
                .Select(b => b.AdvanceAmount)
                .FirstOrDefault();
            return comparison ?? 0;
        }

        /// <summary>
        /// Clears previous period AdvanceAmount after it has been applied to the new bill.
        /// </summary>
        private void ClearPreviousAdvanceAmount(string? btno, string previousMonth, string previousYear, bool isNetMeter)
        {
            if (string.IsNullOrWhiteSpace(btno)
                || string.IsNullOrWhiteSpace(previousMonth)
                || string.IsNullOrWhiteSpace(previousYear))
            {
                return;
            }

            var bt = btno.Trim();
            var month = previousMonth.Trim();
            var year = previousYear.Trim();

            if (isNetMeter)
            {
                foreach (var row in dbContext.ElectricityBillsNetMeters
                    .Where(b => b.Btno != null && b.Btno.Trim() == bt
                                && b.BillingMonth != null && b.BillingMonth.Trim() == month
                                && b.BillingYear != null && b.BillingYear.Trim() == year
                                && b.AdvanceAmount != null && b.AdvanceAmount > 0)
                    .ToList())
                {
                    row.AdvanceAmount = 0;
                }

                return;
            }

            foreach (var row in dbContext.ElectricityBills
                .Where(b => b.Btno != null && b.Btno.Trim() == bt
                            && b.BillingMonth != null && b.BillingMonth.Trim() == month
                            && b.BillingYear != null && b.BillingYear.Trim() == year
                            && b.AdvanceAmount != null && b.AdvanceAmount > 0)
                .ToList())
            {
                row.AdvanceAmount = 0;
            }

            foreach (var row in dbContext.EBillComparisons
                .Where(b => b.Btno != null && b.Btno.Trim() == bt
                            && b.BillingMonth != null && b.BillingMonth.Trim() == month
                            && b.BillingYear != null && b.BillingYear.Trim() == year
                            && b.AdvanceAmount != null && b.AdvanceAmount > 0)
                .ToList())
            {
                row.AdvanceAmount = 0;
            }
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
