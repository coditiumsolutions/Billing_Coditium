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

    energyGross = units * tariff.Rate1     // treated as GST-inclusive later


    // ---------- 6. FPA charges (from active FpaCharges rows) ----------
    // Table: dbo.FpaCharges WHERE Status = true
    // For each active row (Month, Year, Rate):
    //   bill = customer bill for that Month/Year (same BTNo)
    //   IF bill missing → FAIL "Bill for FPA not found"
    //   val1 = ROUND(bill.TotalUnit * FPARate, 0)
    //   val2 = ROUND(val1 * 1.5 / 100, 0)
    //   val3 = ROUND((val1 + val2) * 18 / 100, 0)
    //   FPA (val4) = val1 + val2 + val3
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

        val1 = ROUND(fpaBill.TotalUnit * fpaRate, 0)
        val2 = ROUND(val1 * 1.5 / 100, 0)
        val3 = ROUND((val1 + val2) * 18 / 100, 0)
        FPA  = val1 + val2 + val3
        TotalFPA = TotalFPA + FPA


    // ---------- 7. Taxes / fees ----------
    opcRate   = SUM TaxInformation WHERE TaxName = "OPC"
                AND ApplicableFor IN (tariff.TarrifType, "All")
    opc       = units * opcRate

    ptvFee    = SUM TaxInformation WHERE TaxName = "PTVFee"
                AND ApplicableFor IN (customer.PlotType, "All")

    furtherTax = SUM TaxInformation WHERE TaxName = "Further Tax"
                 AND ApplicableFor IN (customer.PlotType, "All")
    // NOTE: furtherTax is loaded but NOT added to BillCost today

    gstConfig = SUM TaxInformation WHERE TaxName = "GST"
                AND ApplicableFor IN (customer.PlotType, "All")
    // NOTE: gstConfig rate is loaded; actual GST uses hard-coded 18% split below


    // ---------- 8. Energy + GST split ----------
    EnergyCoast = energyGross
    calcGst     = ROUND(EnergyCoast - (EnergyCoast / 1.18))   // 18% inclusive GST
    EnergyCoast = EnergyCoast - calcGst                       // energy excluding GST


    // ---------- 9. Totals ----------
    BillCost   = ROUND(EnergyCoast + opc + ptvFee + calcGst + TotalFPA)
    surcharge  = ROUND(EnergyCoast * 10 / 100)                // 10% of energy ex-GST

    amountInDueDate     = RoundToNearestTen(BillCost + arrears)
    amountAfterDueDate  = RoundToNearestTen(BillCost + surcharge + arrears)

    FUNCTION RoundToNearestTen(value):
        // remainder >= 5 → round UP to next 10
        // remainder <  5 → round DOWN to previous 10


    // ---------- 10. Save bill ----------
    newBill = NEW ElectricityBill:
        CustomerNo, Btno, CustomerName
        BillingMonth, BillingYear
        IssueDate, DueDate, ValidDate
        EnergyCoast
        CurrentBill              = ROUND(BillCost)
        BillAmountInDueDate      = amountInDueDate
        BillSurcharge            = surcharge
        BillAmountAfterDueDate   = amountAfterDueDate
        OPC, PTVFEE, FURTHERTAX, GST
        Previous/Current readings (1, 2, solar)
        Difference1 = units
        TotalUnit   = units
        BillAmount  = units * tariff.Rate1
        Arrears
        FPACHARGES  = TotalFPA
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
| Energy (gross) | `Units × Tarrif.Rate1` |
| GST (calc) | `Energy − Energy / 1.18` (hard-coded 18%) |
| Energy (net) | `Gross − GST` |
| OPC | `Units × TaxRate(OPC)` |
| PTV Fee | `TaxRate(PTVFee)` by PlotType |
| Further Tax | Loaded, **not in BillCost** |
| FPA (each active row) | `val1=Round(u×r,0); val2=Round(val1×1.5%,0); val3=Round((val1+val2)×18%,0); FPA=val1+val2+val3`; `TotalFPA = sum` |
| Bill Cost | `EnergyNet + OPC + PTV + GST + TotalFPA` |
| Surcharge | `10% of EnergyNet` |
| Due (in date) | `Round10(BillCost + Arrears)` |
| Due (after date) | `Round10(BillCost + Surcharge + Arrears)` |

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

[ ] FPA
    Current: all active FpaCharges (Status=true); for each, find bill by BTNo+Month+Year;
            val1=Round(u×r); val2=Round(val1×1.5%); val3=Round((val1+val2)×18%); FPA=val4=val1+val2+val3.
            TotalFPA = sum. Fail if bill missing for an active period.
    Wanted : _______________________________________________

[ ] Include Further Tax in BillCost?
    Current: NO
    Wanted : YES / NO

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
- `OperatorsSetup`
- `ElectricityBills`
- `ReadingSheet`
- `Tarrif`
- `TaxInformation`
