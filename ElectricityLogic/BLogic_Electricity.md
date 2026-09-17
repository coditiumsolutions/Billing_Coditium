# Electricity Bill Business Logic

**Purpose:** Review and change requirements here first.  
**Source of truth in code:** `ElectrcityFunctions.GenerateEBillForCustomer`  
**UI:** `/SGCustomers/GenerateBill` → button posts to `EBillU/GenerateElectricityBills`

> Edit the RULES and FORMULAS sections below to describe what you want.  
> Then implement those changes in the files listed at the bottom.

---

## A. Page load (list customers)

```
FUNCTION ShowGenerateBillPage(selectedProject, btNoSearch):

    SHOW OperatorName, BillingMonth, BillingYear
         (from session OperatorSetupDetail / OperatorsSetup)

    LOAD distinct Projects FROM CustomersDetail

    IF selectedProject is empty:
        SHOW empty list
        RETURN

    customers = CustomersDetail WHERE
        Project = selectedProject
        AND (BillGenerationStatus is NULL OR BillGenerationStatus = "Not Generated")

    IF btNoSearch provided:
        customers = customers WHERE Btno CONTAINS btNoSearch

    GROUP customers BY Sector
    SHOW accordion list with checkboxes (value = customer.Uid)
```

**Current gap to review:**  
Page filters on `BillGenerationStatus`, but bill creation updates `BillStatus` only (not `BillGenerationStatus`).

---

## B. Generate Bill button click

```
FUNCTION OnGenerateBillButtonClick():

    selectedIds = all checked customer Uids

    IF selectedIds is empty:
        ALERT "No records selected."
        STOP

    SHOW loading overlay

    POST JSON { selectedIds } TO /GenerateElectricityBills

    IF response.success:
        ALERT "Operation Completed Successfully"
    ELSE:
        ALERT warning message
```

---

## C. API entry — operator / period setup

```
FUNCTION GenerateElectricityBills(selectedIds):

    operatorId = Session["OperatorId"]
    IF operatorId is missing:
        RETURN FAIL "Operator ID not found in session"

    operator = LOAD OperatorsSetup WHERE OperatorID = operatorId
    IF operator not found:
        RETURN FAIL "Operator details not found"

    billingMonth = operator.BillingMonth
    billingYear  = operator.BillingYear

    IF billingMonth OR billingYear is empty:
        RETURN FAIL "Please Update Operator Setup"

    previousMonth, previousYear = PreviousCalendarMonth(billingMonth, billingYear)

    issueDate = operator.IssueDate
    dueDate   = operator.DueDate
    validDate = operator.ValidDate          // NOTE: not currently mapped in CurrentOperatorService

    // FPA rates/months come from dbo.FpaCharges (Status = true), not OperatorsSetup FPA1/FPA2

    results = []
    FOR EACH customerId IN selectedIds:
        result = GenerateEBillForCustomer(
            customerId,
            billingMonth, billingYear,
            previousMonth, previousYear,
            issueDate, dueDate, validDate,
            userName
        )
        results.ADD(result)

    RETURN SUCCESS "Bills generated successfully"
    // NOTE: individual per-customer failures are not returned to UI today
```

---

## D. Core bill generation (one customer)

```
FUNCTION GenerateEBillForCustomer(customerId, currentMonth, currentYear, prevMonth, prevYear, ...):

    // ---------- 1. Load customer ----------
    customer = CustomersDetail WHERE Uid = customerId
    IF customer is null:
        RETURN "Customer not found"


    // ---------- 2. Duplicate check ----------
    IF EXISTS ElectricityBills WHERE
           Btno = customer.Btno
       AND BillingMonth = currentMonth
       AND BillingYear  = currentYear:

        customer.BillStatus = "Bill Already Generated for {month} {year}"
        SAVE customer
        RETURN "Bill already generated"


    // ---------- 3. Arrears from previous bill ----------
    arrears = 0
    priorBillCount = COUNT ElectricityBills WHERE Btno = customer.Btno

    IF priorBillCount > 0:
        previousBill = ElectricityBills WHERE
               Btno = customer.Btno
           AND BillingMonth = prevMonth
           AND BillingYear  = prevYear

        IF previousBill is null:
            customer.BillStatus = "No bill found for {prevMonth} {prevYear}"
            SAVE customer
            RETURN "No previous bill found"

        IF previousBill.PaymentStatus IN ("Partially Paid", "partially paid"):
            arrears = BillAmountInDueDate - AmountPaid

        ELSE IF previousBill.PaymentStatus IN ("UnPaid", "unpaid"):
            arrears = BillAmountAfterDueDate

        ELSE:
            arrears = 0
            // Paid / other statuses → no arrears


    // ---------- 4. Meter reading ----------
    reading = ReadingSheet WHERE
           Btno = customer.Btno
       AND Month = currentMonth
       AND Year  = currentYear

    IF reading is null:
        customer.BillStatus = "Reading sheet not found..."
        SAVE customer
        RETURN "Reading sheet not found"

    IF reading.Previous1 < 0 OR reading.Present1 < 0:
        customer.BillStatus = "Previous Or Present Reading cannot be Negative..."
        SAVE customer
        RETURN "Wrong Reading"

    units = Present1 - Previous1

    IF units < 0:
        customer.BillStatus = "Previous Reading cannot be Less Than Current Reading..."
        SAVE customer
        RETURN "Wrong Reading"


    // ---------- 5. Tariff ----------
    tariff = Tarrif WHERE TarrifType = customer.Category

    IF tariff is null:
        customer.BillStatus = "Tariff Not Found..."
        SAVE customer
        RETURN "Tariff not found"

    amount1 = ROUND(units * tariff.Rate1)     // GST-inclusive gross (full Rate1, e.g. 60.00)

    // Minimum GST-inclusive amount (before Energy/GST split)
    IF TariffName = "Residential" AND amount1 < 250:
        amount1 = 250
    ELSE IF TariffName = "Commercial" AND amount1 < 350:
        amount1 = 600

    energyGross = amount1


    // ---------- 6. FPA charges (from active FpaCharges rows) ----------
    // Table: dbo.FpaCharges WHERE Status = true
    // For each active row (Month, Year, Rate):
    //   bill = customer bill for that Month/Year (same BTNo)
    //   IF bill missing → FAIL "Bill for FPA not found"
    //   IF bill.TotalUnit > 50:
    //     val1 = ROUND(bill.TotalUnit * FPARate, 0)
    //     val2 = ROUND(val1 * 1.5 / 100, 0)
    //     val3 = ROUND((val1 + val2) * 18 / 100, 0)
    //     FPA (val4) = val1 + val2 + val3
    //   ELSE:
    //     FPA = 0
    //   TotalFPA = TotalFPA + FPA

    TotalFPA = 0
    activeFpaRows = FpaCharges WHERE Status = true
                    AND FPAMonth is not empty
                    AND FPAYear  is not empty
                    AND FPARate  is not null

    FOR EACH fpaSetup IN activeFpaRows:
        fpaMonth = TRIM(fpaSetup.FPAMonth)
        fpaYear  = TRIM(fpaSetup.FPAYear)
        fpaRate  = fpaSetup.FPARate

        IF customer is Net Meter:
            fpaBill = ElectricityBillsNetMeter WHERE
                   Btno = customer.Btno
               AND BillingMonth = fpaMonth
               AND BillingYear  = fpaYear
        ELSE:
            fpaBill = ElectricityBills WHERE
                   Btno = customer.Btno
               AND BillingMonth = fpaMonth
               AND BillingYear  = fpaYear
            IF fpaBill is null:
                fpaBill = EBill_Comparison WHERE
                       Btno = customer.Btno
                   AND BillingMonth = fpaMonth
                   AND BillingYear  = fpaYear

        IF fpaBill is null:
            customer.BillStatus = "Bill for FPA not found for: {fpaMonth} {fpaYear}"
            SAVE customer
            RETURN "Bill for FPA not found"

        IF fpaBill.TotalUnit > 50:
            val1 = ROUND(fpaBill.TotalUnit * fpaRate, 0)
            val2 = ROUND(val1 * 1.5 / 100, 0)
            val3 = ROUND((val1 + val2) * 18 / 100, 0)
            FPA  = val1 + val2 + val3
        ELSE:
            FPA = 0

        TotalFPA = TotalFPA + FPA


    // ---------- 7. Taxes / fees ----------
    opcRate   = SUM TaxInformation WHERE TaxName = "OPC"
                AND ApplicableFor IN (tariff.TarrifType, "All")
    opc       = ROUND(units * opcRate)   // AwayFromZero (Lotus Round)

    ptvFee    = SUM TaxInformation WHERE TaxName = "PTVFee"
                AND ApplicableFor IN (customer.PlotType, "All")

    // MDIAmount — Commercial only (MultiFactor = 1)
    mdiAmount = 0
    IF TariffName = "Commercial" AND ReadingSheet.MDIReading is not null:
        mdiAmount = ROUND(1 * 1250 * MDIReading, 0)

    furtherTax = 0
    IF TariffName = "Commercial" AND CustomersDetail.FurtherTax = "Yes":
        // SumAmount = amount1; MDIFixedCharges = mdiAmount
        amountFurtherTax = SumAmount + ExciseDuty + MDIFixedCharges + FinancialCost + SumAQTA
        amountLess       = ROUND(amountFurtherTax * 18 / 100, 0)
        amountFurtherTax = amountFurtherTax - amountLess
        furtherTax       = ROUND(amountFurtherTax * 4 / 100, 0)

    // commercialTaxBase = SumAmount + ExciseDuty + FinancialCost + SumAQTA + FPA + MDIFixedCharges
    commercialTaxBase = SumAmount + 0 + 0 + 0 + TotalFPA + mdiAmount

    salesTaxAmount = 0
    IF TariffName = "Commercial" AND CustomersDetail.SalesTax = "Yes" AND SumAmount > 600:
        amountLess = ROUND(commercialTaxBase * 18 / 100, 0)
        taxable     = commercialTaxBase - amountLess
        IF commercialTaxBase > 15000:
            salesTaxAmount = ROUND(taxable * 7.5 / 100, 0)
        ELSE:
            salesTaxAmount = ROUND(taxable * 5 / 100, 0)

    extraTaxAmount = 0
    IF TariffName = "Commercial" AND CustomersDetail.ExtraTax = "Yes" AND SumAmount > 600:
        amountLess = ROUND(commercialTaxBase * 18 / 100, 0)
        taxable     = commercialTaxBase - amountLess
        IF commercialTaxBase <= 15000:
            extraTaxAmount = ROUND(taxable * 7 / 100, 0)
        ELSE IF commercialTaxBase <= 50000:
            extraTaxAmount = ROUND(taxable * 15 / 100, 0)
        ELSE:
            extraTaxAmount = ROUND(taxable * 17 / 100, 0)

    incomeTaxAmount = 0
    IF CustomersDetail.IncomeTax = "Yes" AND SumAmount > 600 AND TariffName = "Commercial":
        TaxableAmount = SumAmount - ROUND(SumAmount * 18 / 100, 0)
        IF TaxableAmount <= 500:
            incomeTaxAmount = 0
        ELSE IF TaxableAmount <= 20000:
            incomeTaxAmount = ROUND(TaxableAmount * 10 / 100, 0)
        ELSE:
            incomeTaxAmount = 1950 + ROUND((TaxableAmount - 20000) * 12 / 100, 0)
    // Saved to bill.IncomeTax; added to BillAmount

    gstConfig = SUM TaxInformation WHERE TaxName = "GST"
                AND ApplicableFor IN (customer.PlotType, "All")
    // NOTE: gstConfig rate is loaded; actual GST uses hard-coded 18% split below


    // ---------- 8. Energy + GST split ----------
    // amount1 already has Residential/Commercial minimum applied above
    EnergyCoast = amount1
    calcGst     = ROUND(EnergyCoast - (EnergyCoast / 1.18))   // 18% inclusive GST
    EnergyCoast = EnergyCoast - calcGst                       // energy excluding GST


    // ---------- 9. Totals ----------
    BillAmount = ROUND(EnergyCoast + opc + ptvFee + calcGst + TotalFPA + furtherTax + mdiAmount + salesTaxAmount + extraTaxAmount + incomeTaxAmount)
    surcharge  = ROUND(EnergyCoast * 10 / 100)                // 10% of energy ex-GST

    amountInDueDate     = RoundToNearestTen(BillAmount + arrears)
    amountAfterDueDate  = RoundToNearestTen(BillAmount + surcharge + arrears)

    FUNCTION RoundToNearestTen(value):
        // remainder >= 5 → round UP to next 10
        // remainder <  5 → round DOWN to previous 10


    // ---------- 10. Save bill ----------
    newBill = NEW ElectricityBill:
        CustomerNo, Btno, CustomerName
        BillingMonth, BillingYear
        IssueDate, DueDate, ValidDate
        EnergyCoast
        CurrentBill              = ROUND(BillAmount)
        BillAmountInDueDate      = amountInDueDate
        BillSurcharge            = surcharge
        BillAmountAfterDueDate   = amountAfterDueDate
        OPC, PTVFEE, FURTHERTAX, GST, SalesTax, ExtraTax
        Previous/Current readings (1, 2, solar)
        Difference1 = units
        TotalUnit   = units
        BillAmount  = ROUND(EnergyCoast + opc + ptvFee + calcGst + TotalFPA + furtherTax + mdiAmount + salesTaxAmount + extraTaxAmount + incomeTaxAmount)
        Arrears
        FPACHARGES  = TotalFPA
        MDIAmount   = mdiAmount
        SalesTax    = salesTaxAmount
        ExtraTax    = extraTaxAmount
        IncomeTax   = incomeTaxAmount
        AmountPaid  = 0
        // PaymentStatus not set in code → DB default "Unpaid"

    INSERT newBill
    SAVE

    InvoiceNo = YEAR(yyyy) + MONTH(MM) + last 5 digits of CustomerNo
    UPDATE newBill.InvoiceNo

    customer.BillStatus = "Bill Generated for {month} {year}"
    // NOTE: BillGenerationStatus is NOT updated here
    SAVE customer

    RETURN "Bill created successfully"
```

---

## E. Formulas cheat-sheet (current system)

| Item | Current formula |
|---|---|
| Units | `Present1 − Previous1` |
| Energy (gross) | `amount1 = Units × Rate1`; then min: Residential `<250 → 250`, Commercial `<350 → 600` |
| GST (calc) | `Round(amount1 − amount1 / 1.18)` (hard-coded 18%) |
| Energy (net) / EnergyCost | `amount1 − GST` |
| OPC | `Round(Units × TaxRate(OPC))` (AwayFromZero; e.g. 5×9.9 → 50) |
| PTV Fee | `TaxRate(PTVFee)` by PlotType |
| Further Tax | Commercial + FurtherTax=Yes: base = SumAmount + MDIAmount; strip 18%; then 4%; saved to FURTHERTAX; added to BillAmount |
| Sales Tax | Commercial + SalesTax=Yes + SumAmount>600: base = SumAmount+FPA+MDI(+…); strip 18%; then 7.5% if base>15000 else 5%; saved to SalesTax |
| Extra Tax | Commercial + ExtraTax=Yes + SumAmount>600: same base; strip 18%; then 7% / 15% / 17% by base ≤15k / ≤50k / >50k; saved to ExtraTax |
| Income Tax | IncomeTax=Yes + SumAmount>600 + Commercial: Taxable=SumAmount−18%; ≤500→0; ≤20k→10%; >20k→1950+12% of (Taxable−20000); saved to IncomeTax |
| MDI Amount | Commercial only: `Round(1 × 1250 × ReadingSheet.MDIReading)`; added to BillAmount |
| FPA (each active row) | If `TotalUnit > 50`: `val1=Round(u×r,0); val2=Round(val1×1.5%,0); val3=Round((val1+val2)×18%,0); FPA=val1+val2+val3`; else `FPA=0`. `TotalFPA = sum` |
| Bill Amount | `Round(EnergyCost + OPC + PTVFee + GST + TotalFPA + FurtherTax + MDIAmount + SalesTax + ExtraTax + IncomeTax)` |
| Surcharge | `10% of EnergyNet` |
| Due (in date) | `Round10(BillAmount + Arrears)` |
| Due (after date) | `Round10(BillAmount + Surcharge + Arrears)` |

---

## F. YOUR REQUIREMENTS — edit this section

Use this block to write what you want changed. Keep it simple.

```
[ ] Who appears on the list?
    Current: BillGenerationStatus null / "Not Generated"
    Wanted : _______________________________________________

[ ] After success, update which customer field?
    Current: BillStatus only
    Wanted : _______________________________________________

[ ] Duplicate bill rule
    Current: same BTNo + Month + Year blocked
    Wanted : _______________________________________________

[ ] First-time customer (no prior bills)
    Current: arrears = 0, continue
    Wanted : _______________________________________________

[ ] Missing previous-month bill
    Current: fail that customer
    Wanted : _______________________________________________

[ ] Arrears rules
    Current:
      - Partially Paid → DueAmount − AmountPaid
      - UnPaid → AfterDueAmount
      - Else → 0
    Wanted : _______________________________________________

[ ] Reading validation
    Current: required; no negative; Present >= Previous
    Wanted : _______________________________________________

[ ] Tariff match
    Current: Tarrif.TarrifType == customer.Category
    Wanted : _______________________________________________

[x] FPA
    Current: all active FpaCharges (Status=true); for each, find bill by BTNo+Month+Year;
            IF TotalUnit > 50:
              val1=Round(u×r); val2=Round(val1×1.5%); val3=Round((val1+val2)×18%); FPA=val4=val1+val2+val3
            ELSE: FPA = 0
            TotalFPA = sum. Fail if bill missing for an active period.

[x] Further Tax in BillAmount for Commercial when CustomersDetail.FurtherTax = Yes
    Base = SumAmount(+ Excise/MDI/Financial/AQTA when available); strip 18%; then 4%.

[x] CustomersDetail tax flags (Yes/No)
    FurtherTax : varchar(10) — used in bill generation (Commercial + Yes → FurtherTax calc)
    SalesTax   : varchar(10) — Commercial + Yes → SalesTaxAmount on bill
    ExtraTax   : varchar(10) — Commercial + Yes → ExtraTaxAmount on bill

[x] BillAmount (replaces BillCost)
    BillAmount = Round(EnergyCost + OPC + PTVFee + GST + TotalFPA + FurtherTax + MDIAmount + SalesTax + ExtraTax + IncomeTax)
    CurrentBill / due amounts use BillAmount (no longer units × Rate1)

[x] MDIAmount for Commercial
    MDIAmount = Round(MultiFactor × 1250 × ReadingSheet.MDIReading); MultiFactor = 1
    Saved to bill.MDIAmount and included in BillAmount

[x] SalesTax / ExtraTax amounts on bill (Commercial)
    Base = SumAmount + FPA + MDIAmount (+ Excise/Financial/AQTA when available)
    SalesTax: SumAmount>600; strip 18%; then 7.5% if base>15000 else 5%
    ExtraTax: SumAmount>600; strip 18%; then 7% / 15% / 17% by ≤15k / ≤50k / >50k
    Saved to bill.SalesTax / bill.ExtraTax; both added to BillAmount

[x] IncomeTax amount on bill
    CustomersDetail.IncomeTax = Yes AND SumAmount > 600 AND Commercial:
    Taxable = SumAmount − Round(18%); ≤500 → 0; ≤20000 → 10%; >20000 → 1950 + 12%(Taxable−20000)
    Saved to bill.IncomeTax; added to BillAmount
    Residential path not fully specified (currently 0)

[x] EnergyCost minimum before GST split
    amount1 = units × Rate1
    Residential: if amount1 < 250 → 250
    Commercial: if amount1 < 350 → 600
    then GST = Round(amount1 − amount1/1.18); EnergyCost = amount1 − GST

[ ] GST
    Current: hard-coded 18% inclusive split
    Wanted : _______________________________________________

[ ] Surcharge
    Current: 10% of energy (ex-GST)
    Wanted : _______________________________________________

[ ] Rounding
    Current: nearest 10 for due amounts
    Wanted : _______________________________________________

[ ] Show per-customer success/fail on UI?
    Current: always generic success
    Wanted : _______________________________________________

[ ] Other notes:
    _______________________________________________
```

---

## G. Where to change code after you edit requirements

| Topic | File |
|---|---|
| Button / alerts / AJAX | `BMSBT/Views/SGCustomers/GenerateBill.cshtml` |
| Who is listed on page | `BMSBT/Controllers/SGCustomersController.cs` → `GenerateBill` |
| Operator checks / loop | `BMSBT/Controllers/EBillUController.cs` → `GenerateElectricityBills` |
| Operator fields (FPA, dates) | `BMSBT/Interface/ICurrentOperatorService.cs` → `CurrentOperatorService` |
| **All bill formulas & rules** | `BMSBT/BillServices/ElectrcityFunctions.cs` → `GenerateEBillForCustomer` |
| Tax rates data | table `TaxInformation` |
| Tariff rates data | table `Tarrif` |
| Billing month / FPA setup | table `OperatorsSetup` |

---

## H. Tables touched

- `CustomersDetail`
  - `FurtherTax` varchar(10) NULL — Yes/No
  - `SalesTax` varchar(10) NULL — Yes/No
  - `ExtraTax` varchar(10) NULL — Yes/No
- `OperatorsSetup`
- `ElectricityBills`
- `EBill_Comparison`
- `ReadingSheet` (includes `MDIReading`)
- `Tarrif`
- `TaxInformation`
- `FpaCharges`
