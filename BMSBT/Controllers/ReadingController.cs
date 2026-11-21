using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using OfficeOpenXml;
using BMSBT.Models;
using System.Globalization;
using static DevExpress.XtraPrinting.Native.PageSizeInfo;
using BMSBT.Roles;
using BMSBT.Services;
using BMSBT.ViewModels;
using X.PagedList;
using X.PagedList.Extensions;

namespace BMSBT.Controllers
{
    public class ReadingController : Controller
    {
        private readonly BmsbtContext _context; // Your DbContext
        private readonly IAuditLogService _auditLogService;
        private const int AddReadingPageSize = 50;
        private const string ReadingAuditTable = "ReadingSheet";
        private const string ReadingAuditModule = "Reading Sheet";

        public ReadingController(BmsbtContext context, IAuditLogService auditLogService)
        {
            _context = context;
            _auditLogService = auditLogService;
        }


        public IActionResult Index(string search)
        {
            return View(BuildLastThreeMonthsReadingStats());
        }


        public IActionResult Dashboard()
        {
            return View(BuildLastThreeMonthsReadingStats());
        }

        private List<MonthlyReadingStat> BuildLastThreeMonthsReadingStats()
        {
            var userName = HttpContext.Session.GetString("UserName");
            var operatorId = HttpContext.Session.GetString("OperatorId");
            var operatorSetup = OperatorSetupResolver.Resolve(_context, userName, operatorId);

            var anchorMonth = operatorSetup?.BillingMonth?.Trim();
            var anchorYear = operatorSetup?.BillingYear?.Trim();

            var periods = GetLastThreeBillingPeriods(anchorMonth, anchorYear);

            var totalCustomers = _context.CustomersDetails
                .Count(c => c.Btno != null && c.Btno.Trim() != "");

            var monthNames = periods.Select(p => p.Month).Distinct().ToList();
            var years = periods.Select(p => p.Year).Distinct().ToList();

            var readings = _context.ReadingSheets
                .Where(r => r.Month != null && r.Year != null
                            && monthNames.Contains(r.Month)
                            && years.Contains(r.Year))
                .Select(r => new { r.Btno, Month = r.Month!, Year = r.Year! })
                .ToList()
                .Where(r => periods.Any(p =>
                    string.Equals(p.Month, r.Month.Trim(), StringComparison.OrdinalIgnoreCase)
                    && string.Equals(p.Year, r.Year.Trim(), StringComparison.OrdinalIgnoreCase)))
                .ToList();

            var stats = new List<MonthlyReadingStat>();
            foreach (var period in periods)
            {
                var monthRows = readings
                    .Where(r => string.Equals(r.Month.Trim(), period.Month, StringComparison.OrdinalIgnoreCase)
                                && string.Equals(r.Year.Trim(), period.Year, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                var entered = monthRows.Count;
                var customersWithReading = monthRows
                    .Where(r => !string.IsNullOrWhiteSpace(r.Btno))
                    .Select(r => r.Btno!.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Count();

                stats.Add(new MonthlyReadingStat
                {
                    Month = period.Month,
                    Year = period.Year,
                    TotalEntered = entered,
                    Pending = Math.Max(0, totalCustomers - customersWithReading)
                });
            }

            ViewBag.AnchorMonth = periods.Count > 0 ? periods[^1].Month : null;
            ViewBag.AnchorYear = periods.Count > 0 ? periods[^1].Year : null;
            ViewBag.OperatorName = operatorSetup?.OperatorName ?? userName;

            return stats;
        }

        /// <summary>
        /// Returns three periods ending at the operator billing month (or calendar month), oldest first.
        /// </summary>
        private static List<(string Month, string Year)> GetLastThreeBillingPeriods(string? monthName, string? yearText)
        {
            var monthMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["January"] = 1, ["February"] = 2, ["March"] = 3, ["April"] = 4,
                ["May"] = 5, ["June"] = 6, ["July"] = 7, ["August"] = 8,
                ["September"] = 9, ["October"] = 10, ["November"] = 11, ["December"] = 12
            };

            int month;
            int year;
            if (!string.IsNullOrWhiteSpace(monthName)
                && monthMap.TryGetValue(monthName.Trim(), out month)
                && int.TryParse(yearText, out year))
            {
                // use operator period
            }
            else
            {
                month = DateTime.Now.Month;
                year = DateTime.Now.Year;
            }

            var result = new List<(string Month, string Year)>();
            var cursor = new DateTime(year, month, 1);
            for (int i = 2; i >= 0; i--)
            {
                var d = cursor.AddMonths(-i);
                result.Add((d.ToString("MMMM", CultureInfo.InvariantCulture), d.Year.ToString()));
            }

            return result;
        }


        public IActionResult ViewReading(int id)
        {
            var reading = _context.ReadingSheets.FirstOrDefault(r => r.Uid == id); // use your PK field
            if (reading == null)
                return NotFound();

            return View(reading); // Create View: Views/ReadingSheet/ViewReading.cshtml
        }



        [HttpPost]
        public IActionResult UpdateReading(int id, int previousReading, int presentReading, string billingMonth)
        {
            var reading = _context.ReadingSheets.FirstOrDefault(r => r.Uid == id);
            if (reading == null)
                return NotFound();

            string updatedBy = HttpContext.Session.GetString("UserName") ?? "Unknown";
            string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm");

            string historyEntry = $"[{timestamp}] Previous: {reading.Previous1} → {previousReading}, " +
                                  $"Present: {reading.Present1} → {presentReading}, " +
                                  $"Month: {reading.Month} → {billingMonth} by {updatedBy}";

            // Apply changes
            reading.Previous1 = previousReading;
            reading.Present1 = presentReading;
            reading.Month = billingMonth;


            // ✅ Set CreatedBy and CreatedOn if not already set (optional)
            if (string.IsNullOrEmpty(reading.CreatedBy))
                reading.CreatedBy = updatedBy;

            //if (reading.CreatedOn == null || reading.CreatedOn.Value == DateTime.MinValue)
                reading.CreatedOn = DateTime.Now;


            // Append history
            reading.History = string.IsNullOrEmpty(reading.History)
                ? historyEntry
                : reading.History + Environment.NewLine + historyEntry;

            _context.SaveChanges();

            TempData["SuccessMessage"] = "Reading updated successfully.";
            return RedirectToAction("ViewReading", new { id = id });
        }






        public IActionResult Search(string search)
        {
            if (HttpContext.Session.GetString("UserName") == null)
            {
                return RedirectToAction("Index", "Login");
            }
            ViewBag.Username = HttpContext.Session.GetString("UserName");
            ViewBag.LoginTime = HttpContext.Session.GetString("LoginTime");


            // If search is empty, return an empty list
            if (string.IsNullOrEmpty(search))
            {
                return View(new List<ReadingSheet>());
            }

            var readingSheets = _context.ReadingSheets
                .Where(r => (r.Btno != null && r.Btno.Contains(search)) ||
                            (r.CustomerNo != null && r.CustomerNo.Contains(search)))
                .ToList();

            return View(readingSheets);

        }


        private const string ReadingExcelPreviewSessionKey = "ReadingExcelPreviewRows";

        public IActionResult UploadExcel()
        {
            return View();
        }

        /// <summary>Legacy direct-upload URL → same as Preview.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult UploadExcelFile(IFormFile file) => PreviewUploadExcel(file);

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult PreviewUploadExcel(IFormFile file)
        {
            if (file == null || file.Length == 0)
            {
                TempData["ErrorMessage"] = "Please select a valid Excel file (.xlsx / .xls).";
                return View("UploadExcel");
            }

            var ext = Path.GetExtension(file.FileName)?.ToLowerInvariant();
            if (ext is not (".xlsx" or ".xls"))
            {
                TempData["ErrorMessage"] = "Only Excel files (.xlsx, .xls) are allowed.";
                return View("UploadExcel");
            }

            try
            {
                ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
                using var stream = new MemoryStream();
                file.CopyTo(stream);
                using var package = new ExcelPackage(stream);

                if (package.Workbook.Worksheets.Count == 0)
                {
                    TempData["ErrorMessage"] = "The Excel file has no worksheets.";
                    return View("UploadExcel");
                }

                var worksheet = package.Workbook.Worksheets[0];
                if (worksheet.Dimension == null)
                {
                    TempData["ErrorMessage"] = "The Excel worksheet is empty.";
                    return View("UploadExcel");
                }

                var preview = BuildReadingExcelPreview(worksheet, file.FileName);
                HttpContext.Session.SetString(
                    ReadingExcelPreviewSessionKey,
                    JsonSerializer.Serialize(preview.Rows));

                return View("UploadExcel", preview);
            }
            catch (Exception ex)
            {
                TempData["ErrorMessage"] = $"Preview failed: {ex.Message}";
                return View("UploadExcel");
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult ConfirmUploadExcel()
        {
            var json = HttpContext.Session.GetString(ReadingExcelPreviewSessionKey);
            if (string.IsNullOrWhiteSpace(json))
            {
                TempData["ErrorMessage"] = "Preview expired. Please upload the file again and preview first.";
                return View("UploadExcel");
            }

            List<ReadingExcelPreviewRow>? rows;
            try
            {
                rows = JsonSerializer.Deserialize<List<ReadingExcelPreviewRow>>(json);
            }
            catch
            {
                TempData["ErrorMessage"] = "Could not read preview data. Please upload again.";
                HttpContext.Session.Remove(ReadingExcelPreviewSessionKey);
                return View("UploadExcel");
            }

            var readyRows = (rows ?? new List<ReadingExcelPreviewRow>())
                .Where(r => string.Equals(r.Status, "Ready", StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (readyRows.Count == 0)
            {
                TempData["ErrorMessage"] = "No rows are ready to upload. Fix Fail/Skip rows and preview again.";
                HttpContext.Session.Remove(ReadingExcelPreviewSessionKey);
                return View("UploadExcel");
            }

            string username = HttpContext.Session.GetString("UserName") ?? "UnknownUser";
            string uploadInfo = $"Uploaded By: {username} - {DateTime.Now:yyyy-MM-dd HH:mm:ss}";

            var result = new ReadingExcelUploadResultViewModel();
            var toInsert = new List<ReadingSheet>();

            // Re-check DB for duplicates (trim-safe keys)
            var months = readyRows
                .Select(r => (r.Month ?? string.Empty).Trim())
                .Where(m => m.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var years = readyRows
                .Select(r => (r.Year ?? string.Empty).Trim())
                .Where(y => y.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var existingKeys = LoadExistingReadingKeys(months, years);

            foreach (var row in readyRows)
            {
                var btno = (row.Btno ?? string.Empty).Trim();
                var month = (row.Month ?? string.Empty).Trim();
                var year = (row.Year ?? string.Empty).Trim();
                var key = BuildReadingKey(btno, month, year);

                if (string.IsNullOrEmpty(btno) || string.IsNullOrEmpty(month) || string.IsNullOrEmpty(year) || !row.Present1.HasValue)
                {
                    result.Failed++;
                    result.Messages.Add($"Row {row.ExcelRow}: missing required fields.");
                    continue;
                }

                if (existingKeys.Contains(key))
                {
                    result.Skipped++;
                    result.Messages.Add($"Row {row.ExcelRow}: already exists ({btno} {month} {year}).");
                    continue;
                }

                toInsert.Add(new ReadingSheet
                {
                    Btno = btno,
                    Month = month,
                    Year = year,
                    Previous1 = row.Previous1,
                    Present1 = row.Present1,
                    Previous2 = row.Previous2,
                    Present2 = row.Present2,
                    Previous3 = row.Previous3,
                    Present3 = row.Present3,
                    MDIReading = row.MdiReading,
                    CustomerNo = uploadInfo,
                    CreatedBy = username,
                    CreatedOn = DateTime.Now
                });

                existingKeys.Add(key);
            }

            if (toInsert.Count > 0)
            {
                _context.ReadingSheets.AddRange(toInsert);
                _context.SaveChanges();
            }

            result.Applied = toInsert.Count;
            HttpContext.Session.Remove(ReadingExcelPreviewSessionKey);
            ViewBag.UploadResult = result;

            TempData["SuccessMessage"] =
                $"Upload complete. Added: {result.Applied}, Skipped: {result.Skipped}, Failed: {result.Failed}.";

            return View("UploadExcel");
        }

        // Source Excel column map (1-based):
        // BT No=A(1), Month=U(21), Year=V(22),
        // Prev1=K(11), Curr1=B(2), Prev2=M(13), Curr2=C(3),
        // Prev3=O(15), Curr3=D(4), MDI=J(10)
        private const int ColBtno = 1;       // A
        private const int ColMonth = 21;     // U
        private const int ColYear = 22;      // V
        private const int ColPrevious1 = 11; // K
        private const int ColPresent1 = 2;   // B
        private const int ColPrevious2 = 13; // M
        private const int ColPresent2 = 3;   // C
        private const int ColPrevious3 = 15; // O
        private const int ColPresent3 = 4;   // D
        private const int ColMdi = 10;       // J

        private ReadingExcelPreviewViewModel BuildReadingExcelPreview(ExcelWorksheet worksheet, string fileName)
        {
            var preview = new ReadingExcelPreviewViewModel { FileName = fileName };
            int rowCount = worksheet.Dimension.Rows;
            var parsed = new List<ReadingExcelPreviewRow>();

            for (int row = 2; row <= rowCount; row++)
            {
                var btno = GetReadingCellText(worksheet, row, ColBtno);
                var month = GetReadingCellText(worksheet, row, ColMonth);
                var year = GetReadingCellText(worksheet, row, ColYear);

                // Skip completely blank trailing rows
                if (string.IsNullOrEmpty(btno)
                    && string.IsNullOrEmpty(month)
                    && string.IsNullOrEmpty(year)
                    && string.IsNullOrWhiteSpace(worksheet.Cells[row, ColPresent1].Text))
                {
                    continue;
                }

                parsed.Add(new ReadingExcelPreviewRow
                {
                    ExcelRow = row,
                    Btno = btno,
                    Month = month,
                    Year = year,
                    Previous1 = TryParseIntCell(worksheet, row, ColPrevious1),
                    Present1 = TryParseIntCell(worksheet, row, ColPresent1),
                    Previous2 = TryParseIntCell(worksheet, row, ColPrevious2),
                    Present2 = TryParseIntCell(worksheet, row, ColPresent2),
                    Previous3 = TryParseIntCell(worksheet, row, ColPrevious3),
                    Present3 = TryParseIntCell(worksheet, row, ColPresent3),
                    MdiReading = TryParseDecimalCell(worksheet, row, ColMdi)
                });
            }

            var months = parsed.Select(r => r.Month).Where(m => !string.IsNullOrEmpty(m)).Distinct().ToList();
            var years = parsed.Select(r => r.Year).Where(y => !string.IsNullOrEmpty(y)).Distinct().ToList();
            var existingKeys = LoadExistingReadingKeys(months!, years!);
            var fileKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in parsed)
            {
                var btno = item.Btno ?? string.Empty;
                var month = item.Month ?? string.Empty;
                var year = item.Year ?? string.Empty;

                if (string.IsNullOrEmpty(btno) || string.IsNullOrEmpty(month) || string.IsNullOrEmpty(year))
                {
                    item.Status = "Fail";
                    item.Message = "BT No, Billing Month and Billing Year are required.";
                }
                else if (!item.Present1.HasValue)
                {
                    item.Status = "Fail";
                    item.Message = "Current Reading 1 (Excel column B) is required and must be a number.";
                }
                else
                {
                    var key = BuildReadingKey(btno, month, year);
                    if (!fileKeys.Add(key))
                    {
                        item.Status = "Skip";
                        item.Message = "Duplicate row in this Excel file.";
                    }
                    else if (existingKeys.Contains(key))
                    {
                        item.Status = "Skip";
                        item.Message = "Reading already exists in database.";
                    }
                    else
                    {
                        item.Status = "Ready";
                        item.Message = "Ready to upload.";
                    }
                }

                preview.Rows.Add(item);
            }

            preview.TotalRows = preview.Rows.Count;
            preview.ReadyCount = preview.Rows.Count(r => r.Status == "Ready");
            preview.SkipCount = preview.Rows.Count(r => r.Status == "Skip");
            preview.FailCount = preview.Rows.Count(r => r.Status == "Fail");

            if (preview.TotalRows == 0)
                preview.Messages.Add("No data rows found. Ensure row 1 is the header and data starts from row 2.");

            return preview;
        }

        /// <summary>
        /// Loads existing ReadingSheet keys for the given months/years.
        /// Keys use trimmed BTNo|Month|Year (case-insensitive).
        /// </summary>
        private HashSet<string> LoadExistingReadingKeys(List<string> months, List<string> years)
        {
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (months == null || months.Count == 0 || years == null || years.Count == 0)
                return keys;

            var rows = _context.ReadingSheets
                .Where(r => r.Month != null && r.Year != null
                            && months.Contains(r.Month) && years.Contains(r.Year))
                .Select(r => new { r.Btno, r.Month, r.Year })
                .ToList();

            foreach (var r in rows)
                keys.Add(BuildReadingKey(r.Btno, r.Month, r.Year));

            return keys;
        }

        private static string BuildReadingKey(string? btno, string? month, string? year)
            => $"{(btno ?? string.Empty).Trim()}|{(month ?? string.Empty).Trim()}|{(year ?? string.Empty).Trim()}";

        private static string GetReadingCellText(ExcelWorksheet worksheet, int row, int col)
        {
            var text = worksheet.Cells[row, col].Text?.Trim();
            if (!string.IsNullOrEmpty(text) && text != "-")
                return text;

            var val = worksheet.Cells[row, col].Value;
            if (val == null)
                return string.Empty;

            var s = Convert.ToString(val, CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
            return s == "-" ? string.Empty : s;
        }

        private static int? TryParseIntCell(ExcelWorksheet worksheet, int row, int col)
        {
            var text = GetReadingCellText(worksheet, row, col);
            if (string.IsNullOrEmpty(text))
                return null;

            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
                return n;

            // Excel may store 1234.0
            if (double.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var d)
                && Math.Abs(d - Math.Round(d)) < 0.0001)
            {
                return (int)Math.Round(d);
            }

            return null;
        }

        private static decimal? TryParseDecimalCell(ExcelWorksheet worksheet, int row, int col)
        {
            var cell = worksheet.Cells[row, col];
            var text = cell.Text?.Trim();
            if (!string.IsNullOrEmpty(text) && text != "-"
                && decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var fromText))
            {
                return fromText;
            }

            if (cell.Value != null
                && decimal.TryParse(
                    Convert.ToString(cell.Value, CultureInfo.InvariantCulture),
                    NumberStyles.Any,
                    CultureInfo.InvariantCulture,
                    out var fromVal))
            {
                return fromVal;
            }

            return null;
        }




        public IActionResult ShowReading(string? search, string? billingMonth, string? billingYear, int page = 1)
        {
            int pageSize = 10; // Show 10 records per page

            // Populate dropdown lists
            ViewBag.BillingMonths = _context.ReadingSheets
                                             .Select(r => r.Month)
                                             .Distinct()
                                             .OrderBy(m => m)
                                             .ToList();

            ViewBag.BillingYears = _context.ReadingSheets
                                            .Select(r => r.Year)
                                            .Distinct()
                                            .OrderBy(y => y)
                                            .ToList();

            var readings = _context.ReadingSheets.AsQueryable();

            // Store filter values in ViewBag to persist them in the pagination links
            ViewBag.Search = search;
            ViewBag.BillingMonth = billingMonth;
            ViewBag.BillingYear = billingYear;

            // If no filter is selected, return an empty list
            if (string.IsNullOrEmpty(billingMonth) && string.IsNullOrEmpty(billingYear) && string.IsNullOrEmpty(search))
            {
                ViewBag.CurrentPage = 1;
                ViewBag.TotalPages = 1;
                return View(new List<ReadingSheet>()); // Empty list on first load
            }

            // Apply filters
            if (!string.IsNullOrEmpty(billingMonth))
            {
                readings = readings.Where(r => r.Month == billingMonth);
            }

            if (!string.IsNullOrEmpty(billingYear))
            {
                readings = readings.Where(r => r.Year == billingYear);
            }

            if (!string.IsNullOrEmpty(search))
            {
                readings = readings.Where(r => r.Btno.Contains(search) || r.CustomerNo.Contains(search));
            }

            // Get total count AFTER filtering
            int totalRecords = readings.Count();
            ViewBag.TotalRecords = totalRecords; // Store total number of bills in ViewBag

            // If no records found, return empty list
            if (totalRecords == 0)
            {
                ViewBag.CurrentPage = 1;
                ViewBag.TotalPages = 1;
                return View(new List<ReadingSheet>());
            }

            // Apply sorting before pagination (ensures stable ordering)
            var paginatedReadings = readings
                                     .OrderBy(r => r.Uid) // Adjust sorting based on your model
                                     .Skip((page - 1) * pageSize)
                                     .Take(pageSize)
                                     .ToList();

            // Pass pagination details to View
            ViewBag.CurrentPage = page;
            ViewBag.TotalPages = (int)Math.Ceiling((double)totalRecords / pageSize);

            return View(paginatedReadings);
        }






        [HttpPost]
        public IActionResult DeleteSelected(List<int> selectedReadings)
        {
            if (selectedReadings == null || selectedReadings.Count == 0)
            {
                TempData["Message"] = "No records selected for deletion!";
                return RedirectToAction("ShowReading");
            }

            var readingsToDelete = _context.ReadingSheets
                .Where(r => selectedReadings.Contains(r.Uid))
                .ToList();

            if (readingsToDelete.Any())
            {
                _context.ReadingSheets.RemoveRange(readingsToDelete);
                _context.SaveChanges();
                TempData["Message"] = $"{readingsToDelete.Count} records deleted successfully!";
            }
            else
            {
                TempData["Message"] = "No matching records found!";
            }

            return RedirectToAction("ShowReading");
        }







        // GET: Edit Reading
        public IActionResult EditReading(int id)
        {
            var reading = _context.ReadingSheets.FirstOrDefault(r => r.Uid == id);
            if (reading == null)
            {
                return NotFound();
            }

            // Populate dropdown lists
            ViewBag.BillingMonths = new List<string>
    {
        "January", "February", "March", "April", "May", "June",
        "July", "August", "September", "October", "November", "December"
    };

            ViewBag.BillingYears = Enumerable.Range(DateTime.Now.Year - 5, 6)
                                             .Select(y => y.ToString())
                                             .ToList();

            return View(reading);
        }

        // POST: Save Edited Reading
        [HttpPost]
        public IActionResult EditReading(ReadingSheet model)
        {
            if (ModelState.IsValid)
            {
                var existingReading = _context.ReadingSheets.FirstOrDefault(r => r.Uid == model.Uid);
                if (existingReading == null)
                {
                    return NotFound();
                }

                // Prevent duplicates (except for the same record)
                var duplicate = _context.ReadingSheets.Any(r => r.Btno == model.Btno
                                                                 && r.Month == model.Month
                                                                 && r.Year == model.Year
                                                                 && r.Uid != model.Uid);
                if (duplicate)
                {
                    ModelState.AddModelError("", "This reading already exists for the selected month and year.");
                    return View(model);
                }

                // Update the reading record
                existingReading.Btno = model.Btno;
                existingReading.Month = model.Month;
                existingReading.Year = model.Year;
                existingReading.CustomerNo = model.CustomerNo;
                existingReading.Previous1 = model.Previous1;
                existingReading.Present1 = model.Present1;
                existingReading.Previous2 = model.Previous2;
                existingReading.Present2 = model.Present2;
                existingReading.Previous3 = model.Previous3;
                existingReading.Present3 = model.Present3;
                existingReading.MDIReading = model.MDIReading;
                existingReading.Difference1 = (model.Previous1 != null && model.Present1 != null)
                    ? model.Present1 - model.Previous1
                    : existingReading.Difference1;
                existingReading.Difference2 = (model.Previous2 != null && model.Present2 != null)
                    ? model.Present2 - model.Previous2
                    : existingReading.Difference2;
                existingReading.Difference3 = (model.Previous3 != null && model.Present3 != null)
                    ? model.Present3 - model.Previous3
                    : existingReading.Difference3;

                _context.SaveChanges();
                TempData["SuccessMessage"] = "Reading updated successfully!";
                return RedirectToAction("ShowReading");
            }

            return View(model);
        }



        // GET: Create Reading
        public IActionResult CreateReading(string btno = null)
        {
            PopulateReadingDropdowns();

            var model = new ReadingSheet();

            // Default month/year from operator setup when available
            string? userName = HttpContext.Session.GetString("UserName");
            if (!string.IsNullOrWhiteSpace(userName))
            {
                var operatorSetup = _context.OperatorsSetups
                    .AsEnumerable()
                    .FirstOrDefault(o => string.Equals(o.OperatorName?.Trim(), userName.Trim(), StringComparison.OrdinalIgnoreCase)
                                      || string.Equals(o.OperatorID?.Trim(), userName.Trim(), StringComparison.OrdinalIgnoreCase));
                if (operatorSetup != null)
                {
                    model.Month = operatorSetup.BillingMonth ?? model.Month;
                    model.Year = operatorSetup.BillingYear ?? model.Year;
                }
            }

            if (!string.IsNullOrEmpty(btno))
            {
                var customer = _context.CustomersDetails.FirstOrDefault(c => c.Btno == btno);
                if (customer != null)
                {
                    model.Btno = customer.Btno!;
                    model.CustomerNo = customer.CustomerNo;
                    model.TarrifName = customer.TariffName;
                    model.MeterType = customer.MeterType;
                    ViewBag.CustomerName = customer.CustomerName ?? "";
                    ViewBag.TariffType = customer.TariffType ?? "";
                    ViewBag.IsNetMeter = IsNetMeterTariff(customer.TariffType);

                    var existingReading = FindReading(customer.Btno, model.Month, model.Year);
                    if (existingReading != null)
                    {
                        model.Uid = existingReading.Uid;
                        model.Previous1 = existingReading.Previous1;
                        model.Present1 = existingReading.Present1;
                        model.Difference1 = existingReading.Difference1;
                        model.Previous2 = existingReading.Previous2;
                        model.Present2 = existingReading.Present2;
                        model.Difference2 = existingReading.Difference2;
                        model.Previous3 = existingReading.Previous3;
                        model.Present3 = existingReading.Present3;
                        model.Difference3 = existingReading.Difference3;
                        model.MDIReading = existingReading.MDIReading;
                        model.CreatedBy = existingReading.CreatedBy;
                        model.CreatedOn = existingReading.CreatedOn;
                        model.History = existingReading.History;
                        ViewBag.IsExistingReading = true;
                    }
                    else
                    {
                        // Prefill previous readings from last saved present readings for this BTNo
                        var lastReading = _context.ReadingSheets
                            .Where(r => r.Btno == customer.Btno)
                            .OrderByDescending(r => r.Uid)
                            .FirstOrDefault();
                        if (lastReading != null)
                        {
                            if (lastReading.Present1 != null)
                                model.Previous1 = lastReading.Present1;
                            if (lastReading.Present2 != null)
                                model.Previous2 = lastReading.Present2;
                            if (lastReading.Present3 != null)
                                model.Previous3 = lastReading.Present3;
                        }
                    }
                }
            }

            return View(model);
        }

        // POST: Create Reading (inserts new, or updates existing BTNo + Month + Year)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateReading(ReadingSheet model)
        {
            PopulateReadingDropdowns();
            SetCustomerNameDisplay(model.Btno);

            if (string.IsNullOrWhiteSpace(model.Btno) ||
                string.IsNullOrWhiteSpace(model.Month) ||
                string.IsNullOrWhiteSpace(model.Year))
            {
                ModelState.AddModelError("", "BT No, Month and Year are required.");
                return View(model);
            }

            model.Btno = model.Btno.Trim();
            model.Month = model.Month.Trim();
            model.Year = model.Year.Trim();

            var existingReading = FindReading(model.Btno, model.Month, model.Year);
            ViewBag.IsExistingReading = existingReading != null;

            // Fill customer fields if missing
            var customer = _context.CustomersDetails.FirstOrDefault(c => c.Btno == model.Btno);
            if (customer != null)
            {
                model.CustomerNo ??= customer.CustomerNo;
                model.TarrifName ??= customer.TariffName;
                model.MeterType ??= customer.MeterType;
                ViewBag.TariffType = customer.TariffType ?? "";
                ViewBag.IsNetMeter = IsNetMeterTariff(customer.TariffType);
            }

            bool isNetMeter = ViewBag.IsNetMeter == true;
            if (!ValidateReadingPair(model.Previous1, model.Present1, "Reading 1", required: true))
            {
                return View(model);
            }

            if (!ValidateReadingPair(model.Previous2, model.Present2, "Reading 2", required: isNetMeter))
            {
                return View(model);
            }

            if (!ValidateReadingPair(model.Previous3, model.Present3, "Solar Reading", required: isNetMeter))
            {
                return View(model);
            }

            model.Difference1 = model.Present1 - model.Previous1;
            model.Difference2 = (model.Previous2 != null && model.Present2 != null)
                ? model.Present2 - model.Previous2
                : null;
            model.Difference3 = (model.Previous3 != null && model.Present3 != null)
                ? model.Present3 - model.Previous3
                : null;

            var modifiedBy = HttpContext.Session.GetString("UserName") ?? "System";

            if (existingReading != null)
            {
                var oldSnapshot = CreateReadingSnapshot(existingReading);
                var updatedOn = DateTime.Now;
                var historyEntry =
                    $"[{updatedOn:yyyy-MM-dd HH:mm}] " +
                    $"R1: {existingReading.Previous1}/{existingReading.Present1} → {model.Previous1}/{model.Present1}, " +
                    $"R2: {existingReading.Previous2}/{existingReading.Present2} → {model.Previous2}/{model.Present2}, " +
                    $"R3: {existingReading.Previous3}/{existingReading.Present3} → {model.Previous3}/{model.Present3}, " +
                    $"MDI: {existingReading.MDIReading} → {model.MDIReading} " +
                    $"by {modifiedBy}";

                existingReading.Previous1 = model.Previous1;
                existingReading.Present1 = model.Present1;
                existingReading.Difference1 = model.Difference1;
                existingReading.Previous2 = model.Previous2;
                existingReading.Present2 = model.Present2;
                existingReading.Difference2 = model.Difference2;
                existingReading.Previous3 = model.Previous3;
                existingReading.Present3 = model.Present3;
                existingReading.Difference3 = model.Difference3;
                existingReading.MDIReading = model.MDIReading;
                existingReading.CustomerNo = model.CustomerNo ?? existingReading.CustomerNo;
                existingReading.TarrifName = model.TarrifName ?? existingReading.TarrifName;
                existingReading.MeterType = model.MeterType ?? existingReading.MeterType;
                existingReading.History = string.IsNullOrEmpty(existingReading.History)
                    ? historyEntry
                    : existingReading.History + Environment.NewLine + historyEntry;

                var newSnapshot = CreateReadingSnapshot(existingReading);
                var (oldData, newData) = AuditDiffHelper.BuildDiff(oldSnapshot, newSnapshot);

                HttpContext.Items["SkipEfAudit"] = true;
                try
                {
                    await _context.SaveChangesAsync();
                }
                finally
                {
                    HttpContext.Items.Remove("SkipEfAudit");
                }

                if (oldData.Count > 0)
                {
                    await _auditLogService.LogAsync(
                        ReadingAuditTable,
                        "UPDATE",
                        $"{existingReading.Btno}|{existingReading.Month}|{existingReading.Year}",
                        oldData,
                        newData,
                        ReadingAuditModule);
                }

                TempData["SuccessMessage"] =
                    $"Reading updated for BT No {model.Btno} ({model.Month} {model.Year}). Previous values were saved to Audit Logs.";
                return RedirectToAction("GenerateBill", "SGCustomers");
            }

            model.CreatedOn = DateTime.Now;
            model.CreatedBy = modifiedBy;
            model.History = $"Created on {model.CreatedOn:yyyy-MM-dd HH:mm} by {model.CreatedBy}";

            _context.ReadingSheets.Add(model);
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = $"Reading saved for BT No {model.Btno} ({model.Month} {model.Year}).";
            return RedirectToAction("GenerateBill", "SGCustomers");
        }

        [HttpGet]
        public IActionResult ExistingReading(string btno, string month, string year)
        {
            var reading = FindReading(btno, month, year);
            if (reading == null)
            {
                return Json(new { exists = false });
            }

            return Json(new
            {
                exists = true,
                previous1 = reading.Previous1,
                present1 = reading.Present1,
                previous2 = reading.Previous2,
                present2 = reading.Present2,
                previous3 = reading.Previous3,
                present3 = reading.Present3,
                createdBy = reading.CreatedBy,
                createdOn = reading.CreatedOn
            });
        }

        private bool ValidateReadingPair(int? previous, int? present, string label, bool required)
        {
            bool eitherFilled = previous != null || present != null;
            if (required || eitherFilled)
            {
                if (previous == null || present == null)
                {
                    ModelState.AddModelError("", $"{label}: Previous and Current readings are required.");
                    return false;
                }

                if (previous < 0 || present < 0)
                {
                    ModelState.AddModelError("", $"{label}: Readings cannot be negative.");
                    return false;
                }

                if (previous > present)
                {
                    ModelState.AddModelError("", $"{label}: Previous Reading cannot be greater than Current Reading.");
                    return false;
                }
            }

            return true;
        }

        private static bool IsNetMeterTariff(string? tariffType)
        {
            return !string.IsNullOrWhiteSpace(tariffType)
                   && tariffType.Trim().Equals("Net Meter", StringComparison.OrdinalIgnoreCase);
        }

        private ReadingSheet? FindReading(string? btno, string? month, string? year)
        {
            if (string.IsNullOrWhiteSpace(btno) ||
                string.IsNullOrWhiteSpace(month) ||
                string.IsNullOrWhiteSpace(year))
            {
                return null;
            }

            return _context.ReadingSheets.FirstOrDefault(r =>
                r.Btno == btno &&
                r.Month == month &&
                r.Year == year);
        }

        private static Dictionary<string, object?> CreateReadingSnapshot(ReadingSheet reading)
        {
            return new Dictionary<string, object?>
            {
                ["Uid"] = reading.Uid,
                ["Btno"] = reading.Btno,
                ["Month"] = reading.Month,
                ["Year"] = reading.Year,
                ["CustomerNo"] = reading.CustomerNo,
                ["Previous1"] = reading.Previous1,
                ["Present1"] = reading.Present1,
                ["Difference1"] = reading.Difference1,
                ["Previous2"] = reading.Previous2,
                ["Present2"] = reading.Present2,
                ["Difference2"] = reading.Difference2,
                ["Previous3"] = reading.Previous3,
                ["Present3"] = reading.Present3,
                ["Difference3"] = reading.Difference3,
                ["MDIReading"] = reading.MDIReading,
                ["CreatedBy"] = reading.CreatedBy,
                ["CreatedOn"] = reading.CreatedOn,
                ["History"] = reading.History
            };
        }

        private void SetCustomerNameDisplay(string? btno)
        {
            ViewBag.CustomerName = "";
            ViewBag.TariffType = "";
            ViewBag.IsNetMeter = false;
            if (string.IsNullOrWhiteSpace(btno))
            {
                return;
            }

            var customer = _context.CustomersDetails.FirstOrDefault(c => c.Btno == btno);
            if (customer != null)
            {
                ViewBag.CustomerName = customer.CustomerName ?? "";
                ViewBag.TariffType = customer.TariffType ?? "";
                ViewBag.IsNetMeter = IsNetMeterTariff(customer.TariffType);
            }
        }

        private void PopulateReadingDropdowns()
        {
            ViewBag.BillingMonths = new List<string>
            {
                "January", "February", "March", "April", "May", "June",
                "July", "August", "September", "October", "November", "December"
            };

            ViewBag.BillingYears = Enumerable.Range(DateTime.Now.Year - 5, 8)
                .Select(y => y.ToString())
                .ToList();
        }

        /// <summary>
        /// Customer list for selecting a customer and opening the Add Reading form.
        /// </summary>
        public IActionResult AddReading(string selectedProject, string selectedBlock, string btNoSearch, int? page)
        {
            if (HttpContext.Session.GetString("UserName") == null)
            {
                return RedirectToAction("Index", "Login");
            }

            string? userName = HttpContext.Session.GetString("UserName");
            ViewBag.UserName = userName;
            ViewBag.LoginTime = HttpContext.Session.GetString("LoginTime");

            string? billingMonth = null;
            string? billingYear = null;
            if (!string.IsNullOrWhiteSpace(userName))
            {
                var operatorSetup = _context.OperatorsSetups
                    .AsEnumerable()
                    .FirstOrDefault(o => string.Equals(o.OperatorName?.Trim(), userName.Trim(), StringComparison.OrdinalIgnoreCase)
                                      || string.Equals(o.OperatorID?.Trim(), userName.Trim(), StringComparison.OrdinalIgnoreCase));
                if (operatorSetup != null)
                {
                    billingMonth = operatorSetup.BillingMonth?.Trim();
                    billingYear = operatorSetup.BillingYear?.Trim();
                }
            }

            ViewBag.BillingMonth = billingMonth;
            ViewBag.BillingYear = billingYear;

            var projects = _context.CustomersDetails
                .Where(p => p.Project != null && p.Project.Trim() != "")
                .Select(p => p.Project!.Trim())
                .Distinct()
                .OrderBy(p => p)
                .ToList();

            var blocks = new List<string>();
            if (!string.IsNullOrWhiteSpace(selectedProject))
            {
                var trimProject = selectedProject.Trim();
                blocks = _context.CustomersDetails
                    .Where(c => c.Project != null
                                && c.Project.Trim() == trimProject
                                && c.Block != null
                                && c.Block.Trim() != "")
                    .Select(c => c.Block!.Trim())
                    .Distinct()
                    .OrderBy(b => b)
                    .ToList();
            }

            IPagedList<AddReadingCustomerRow> customers =
                new StaticPagedList<AddReadingCustomerRow>(Array.Empty<AddReadingCustomerRow>(), 1, AddReadingPageSize, 0);

            if (!string.IsNullOrWhiteSpace(selectedProject))
            {
                var trimProject = selectedProject.Trim();
                var query = _context.CustomersDetails
                    .Where(c => c.Project != null && c.Project.Trim() == trimProject);

                if (!string.IsNullOrWhiteSpace(selectedBlock))
                {
                    var trimBlock = selectedBlock.Trim();
                    query = query.Where(c => c.Block != null && c.Block.Trim() == trimBlock);
                }

                if (!string.IsNullOrWhiteSpace(btNoSearch))
                {
                    var term = btNoSearch.Trim();
                    query = query.Where(c =>
                        (c.Btno != null && c.Btno.Contains(term)) ||
                        (c.CustomerName != null && c.CustomerName.Contains(term)) ||
                        (c.PloNo != null && c.PloNo.Contains(term)));
                }

                var pageNumber = page ?? 1;
                var pagedCustomers = query
                    .OrderBy(c => c.Block)
                    .ThenBy(c => c.Btno)
                    .ToPagedList(pageNumber, AddReadingPageSize);

                var pageBtNos = pagedCustomers
                    .Where(c => !string.IsNullOrWhiteSpace(c.Btno))
                    .Select(c => c.Btno!)
                    .Distinct()
                    .ToList();

                Dictionary<string, ReadingSheet> readingsByBtno = new(StringComparer.OrdinalIgnoreCase);
                if (pageBtNos.Count > 0
                    && !string.IsNullOrWhiteSpace(billingMonth)
                    && !string.IsNullOrWhiteSpace(billingYear))
                {
                    readingsByBtno = _context.ReadingSheets
                        .Where(r => r.Month == billingMonth
                                    && r.Year == billingYear
                                    && r.Btno != null
                                    && pageBtNos.Contains(r.Btno))
                        .AsEnumerable()
                        .GroupBy(r => r.Btno!, StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Uid).First(), StringComparer.OrdinalIgnoreCase);
                }

                var rows = pagedCustomers.Select(c =>
                {
                    ReadingSheet? reading = null;
                    bool hasReading = !string.IsNullOrWhiteSpace(c.Btno)
                                     && readingsByBtno.TryGetValue(c.Btno!, out reading);

                    return new AddReadingCustomerRow
                    {
                        Uid = c.Uid,
                        Btno = c.Btno,
                        CustomerName = c.CustomerName,
                        PloNo = c.PloNo,
                        Block = c.Block,
                        Sector = c.Sector,
                        Category = c.Category,
                        HasReading = hasReading,
                        PreviousReading = reading?.Previous1,
                        CurrentReading = reading?.Present1
                    };
                }).ToList();

                customers = new StaticPagedList<AddReadingCustomerRow>(
                    rows, pagedCustomers.PageNumber, pagedCustomers.PageSize, pagedCustomers.TotalItemCount);
            }

            ViewBag.Projects = projects;
            ViewBag.Blocks = blocks;
            ViewBag.SelectedProject = selectedProject;
            ViewBag.SelectedBlock = selectedBlock;
            ViewBag.BTNoSearch = btNoSearch;

            return View(customers);
        }

        [HttpGet]
        public JsonResult GetBlocksByProject(string project)
        {
            if (string.IsNullOrWhiteSpace(project))
            {
                return Json(new List<string>());
            }

            var trimProject = project.Trim();
            var blocks = _context.CustomersDetails
                .Where(c => c.Project != null
                            && c.Project.Trim() == trimProject
                            && c.Block != null
                            && c.Block.Trim() != "")
                .Select(c => c.Block!.Trim())
                .Distinct()
                .OrderBy(b => b)
                .ToList();

            return Json(blocks);
        }

        public IActionResult SearchCustomer(string sector = null, string searchTerm = null)
        {
            // Load all distinct sectors for the dropdown
            ViewBag.Sectors = _context.CustomersDetails
                                      .Select(c => c.Sector)
                                      .Distinct()
                                      .OrderBy(s => s)
                                      .ToList();

            // 🔍 PRIORITY 1: Text search - overrides dropdown filter if provided
            if (!string.IsNullOrEmpty(searchTerm))
            {
                var searchResults = _context.CustomersDetails
                    .Where(c =>
                        (c.Btno ?? "").Contains(searchTerm) ||
                        (c.CustomerName ?? "").Contains(searchTerm) ||
                        (c.Cnicno ?? "").Contains(searchTerm) ||
                        (c.MobileNo ?? "").Contains(searchTerm))
                    .GroupBy(c => c.Sector)
                    .Select(g => new SectorCustomersViewModel
                    {
                        Sector = g.Key,
                        Customers = g.ToList()
                    })
                    .ToList();

                return View(searchResults);
            }

            // 🧭 PRIORITY 2: Dropdown filter if no search term is provided
            if (!string.IsNullOrEmpty(sector))
            {
                var groupedData = _context.CustomersDetails
                    .Where(c => c.Sector == sector)
                    .GroupBy(c => c.Sector)
                    .Select(g => new SectorCustomersViewModel
                    {
                        Sector = g.Key,
                        Customers = g.ToList()
                    })
                    .ToList();

                return View(groupedData);
            }

            // Default: No filters applied
            return View(new List<SectorCustomersViewModel>());
        }


    }






}

