using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using BMSBT.Models;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace BMSBT.Controllers
{
    public class CustomersMaintenanceController : Controller
    {
        private readonly BmsbtContext _context; // Replace with your actual DbContext

        public CustomersMaintenanceController(BmsbtContext context)
        {
            _context = context;
        }

        // GET: CustomersMaintenance
        public async Task<IActionResult> Index()
        {
            var customers = await _context.CustomersMaintenance.ToListAsync();
            return View(customers);
        }

        // GET: CustomersMaintenance/SearchCustomers
        public async Task<IActionResult> SearchCustomers()
        {
            var customers = await _context.CustomersMaintenance.ToListAsync();
            return View(customers);
        }


        // GET: CustomersMaintenance/GetCustomersPSPS
        public async Task<IActionResult> GetCustomersPSPS(string project, string subproject, string sectorname)
        {
            var query = _context.CustomersMaintenance.AsQueryable();

            if (!string.IsNullOrEmpty(project))
            {
                query = query.Where(c => c.Project == project);
            }

            if (!string.IsNullOrEmpty(subproject))
            {
                query = query.Where(c => c.SubProject == subproject);
            }

            if (!string.IsNullOrEmpty(sectorname))
            {
                query = query.Where(c => c.Sector == sectorname);
            }

            var customers = await query.ToListAsync();

            // Return HTML string for table rows
            var htmlContent = new System.Text.StringBuilder();

            foreach (var item in customers)
            {
                htmlContent.AppendLine("<tr data-customer-id='" + item.Uid + "'>");
                htmlContent.AppendLine("<td>" + (string.IsNullOrEmpty(item.CustomerName) ? "" : System.Net.WebUtility.HtmlEncode(item.CustomerName)) + "</td>");
                htmlContent.AppendLine("<td>" + (string.IsNullOrEmpty(item.BTNo) ? "" : System.Net.WebUtility.HtmlEncode(item.BTNo)) + "</td>");
                htmlContent.AppendLine("<td>" + (string.IsNullOrEmpty(item.CNICNo) ? "" : System.Net.WebUtility.HtmlEncode(item.CNICNo)) + "</td>");
                htmlContent.AppendLine("<td>" + (string.IsNullOrEmpty(item.FatherName) ? "" : System.Net.WebUtility.HtmlEncode(item.FatherName)) + "</td>");
                htmlContent.AppendLine("<td>" + (string.IsNullOrEmpty(item.MobileNo) ? "" : System.Net.WebUtility.HtmlEncode(item.MobileNo)) + "</td>");
                htmlContent.AppendLine("<td>" + (string.IsNullOrEmpty(item.Project) ? "" : System.Net.WebUtility.HtmlEncode(item.Project)) + "</td>");
                htmlContent.AppendLine("<td>" + (string.IsNullOrEmpty(item.SubProject) ? "" : System.Net.WebUtility.HtmlEncode(item.SubProject)) + "</td>");
                htmlContent.AppendLine("<td>" + (string.IsNullOrEmpty(item.Sector) ? "" : System.Net.WebUtility.HtmlEncode(item.Sector)) + "</td>");
                htmlContent.AppendLine("<td>" + (string.IsNullOrEmpty(item.TariffName) ? "" : System.Net.WebUtility.HtmlEncode(item.TariffName)) + "</td>");
                htmlContent.AppendLine("<td>" + (string.IsNullOrEmpty(item.BTNoMaintenance) ? "" : System.Net.WebUtility.HtmlEncode(item.BTNoMaintenance)) + "</td>");
                htmlContent.AppendLine("<td><span class='badge " + GetStatusBadgeClass(item.BillStatusMaint) + "'>" + (string.IsNullOrEmpty(item.BillStatusMaint) ? "" : System.Net.WebUtility.HtmlEncode(item.BillStatusMaint)) + "</span></td>");
                htmlContent.AppendLine("<td>");
                htmlContent.AppendLine("<div class='btn-group btn-group-sm'>");
                htmlContent.AppendLine("<a href='/CustomersMaintenance/Edit/" + item.Uid + "' class='btn btn-outline-primary' title='Edit'><i class='fas fa-edit'></i></a>");
                htmlContent.AppendLine("<a href='/CustomersMaintenance/Details/" + item.Uid + "' class='btn btn-outline-info' title='Details'><i class='fas fa-info-circle'></i></a>");
                htmlContent.AppendLine("<a href='/CustomersMaintenance/Delete/" + item.Uid + "' class='btn btn-outline-danger' title='Delete'><i class='fas fa-trash'></i></a>");
                htmlContent.AppendLine("</div>");
                htmlContent.AppendLine("</td>");
                htmlContent.AppendLine("</tr>");
            }

            if (!customers.Any())
            {
                htmlContent.AppendLine("<tr><td colspan='12' class='text-center'>No maintenance customers found for the selected criteria</td></tr>");
            }

            return Content(htmlContent.ToString(), "text/html");
        }

        private string GetStatusBadgeClass(string status)
        {
            if (string.IsNullOrEmpty(status)) return "badge-secondary";

            return status.ToLower() switch
            {
                "paid" => "badge-paid",
                "pending" => "badge-pending",
                "overdue" => "badge-overdue",
                _ => "badge-secondary"
            };
        }



        // GET: CustomersMaintenance/Details/5
        public async Task<IActionResult> Details(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var customer = await _context.CustomersMaintenance
                .FirstOrDefaultAsync(m => m.Uid == id);
            if (customer == null)
            {
                return NotFound();
            }

            return View(customer);
        }

        // GET: CustomersMaintenance/Create
        public IActionResult Create()
        {
            return View();
        }

        // POST: CustomersMaintenance/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(CustomersMaintenance customer)
        {
            if (ModelState.IsValid)
            {
                _context.Add(customer);
                await _context.SaveChangesAsync();
                return RedirectToAction(nameof(Index));
            }
            return View(customer);
        }

        // GET: CustomersMaintenance/Edit/5
        public async Task<IActionResult> Edit(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var customer = await _context.CustomersMaintenance.FindAsync(id);
            if (customer == null)
            {
                return NotFound();
            }

            LoadSizeOptions(customer.Size);
            return View(customer);
        }

        // POST: CustomersMaintenance/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, CustomersMaintenance customer)
        {
            if (id != customer.Uid)
            {
                return NotFound();
            }

            var entity = await _context.CustomersMaintenance.FindAsync(id);
            if (entity == null)
            {
                return NotFound();
            }

            // Copy editable fields onto the tracked entity so unposted columns (e.g. BillGenerationStatus)
            // are not overwritten with nulls, which happened with Update(customer) + incomplete binding.
            entity.CustomerName = customer.CustomerName;
            entity.FatherName = customer.FatherName;
            entity.CNICNo = customer.CNICNo;
            entity.MobileNo = customer.MobileNo;
            entity.Project = customer.Project;
            entity.SubProject = customer.SubProject;
            entity.Block = customer.Block;
            entity.Sector = customer.Sector;
            entity.PloNo = customer.PloNo;
            entity.PlotType = customer.PlotType;
            entity.Category = customer.Category;
            entity.Size = customer.Size;
            entity.TariffName = customer.TariffName;
            entity.MeterNo = customer.MeterNo;
            entity.City = customer.City;
            entity.InstalledOn = customer.InstalledOn;
            entity.BTNoMaintenance = customer.BTNoMaintenance ?? entity.BTNoMaintenance;
            entity.BillStatusMaint = customer.BillStatusMaint;

            ModelState.Clear();
            if (!TryValidateModel(entity))
            {
                LoadSizeOptions(entity.Size);
                return View(entity);
            }

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!CustomerExists(entity.Uid))
                {
                    return NotFound();
                }

                throw;
            }

            TempData["SuccessMessage"] = "The record has been saved successfully.";
            return RedirectToAction(nameof(Details), new { id = entity.Uid });
        }

        // GET: CustomersMaintenance/Delete/5
        public async Task<IActionResult> Delete(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var customer = await _context.CustomersMaintenance
                .FirstOrDefaultAsync(m => m.Uid == id);
            if (customer == null)
            {
                return NotFound();
            }

            return View(customer);
        }

        // POST: CustomersMaintenance/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var customer = await _context.CustomersMaintenance.FindAsync(id);
            if (customer != null)
            {
                _context.CustomersMaintenance.Remove(customer);
            }

            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Index));
        }

        // POST: CustomersMaintenance/ProcessCustomers
        [HttpPost]
        public async Task<IActionResult> ProcessCustomers([FromBody] List<CustomerSelectionModel> selectedCustomers)
        {
            try
            {
                // Your processing logic here
                foreach (var customer in selectedCustomers)
                {
                    var cust = await _context.CustomersMaintenance.FindAsync(customer.Uid);
                    if (cust != null)
                    {
                        cust.BillGenerationStatus = "Processed";
                        // Add other processing logic
                    }
                }

                await _context.SaveChangesAsync();

                return Json(new { success = true, message = "Customers processed successfully!" });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = "Error processing customers: " + ex.Message });
            }
        }

        private bool CustomerExists(int id)
        {
            return _context.CustomersMaintenance.Any(e => e.Uid == id);
        }

        private void LoadSizeOptions(string? selectedValue = null)
        {
            var sizes = SplitConfigValues("Sizes");

            // Keep current Size selectable even if it is no longer in Configurations.
            if (!string.IsNullOrWhiteSpace(selectedValue)
                && !sizes.Any(s => string.Equals(s, selectedValue, StringComparison.OrdinalIgnoreCase)))
            {
                sizes.Insert(0, selectedValue.Trim());
            }

            ViewBag.SizeOptions = sizes
                .Select(v => new SelectListItem
                {
                    Text = v,
                    Value = v,
                    Selected = !string.IsNullOrEmpty(selectedValue)
                        && string.Equals(v, selectedValue, StringComparison.OrdinalIgnoreCase)
                })
                .ToList();
        }

        private List<string> SplitConfigValues(params string[] configKeys)
        {
            var rawValues = _context.Configurations
                .AsNoTracking()
                .Where(c => c.ConfigKey != null && configKeys.Contains(c.ConfigKey))
                .Select(c => c.ConfigValue)
                .ToList();

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<string>();
            foreach (var raw in rawValues)
            {
                foreach (var part in (raw ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (part.Length == 0 || !seen.Add(part))
                        continue;
                    result.Add(part);
                }
            }

            return result;
        }
    }

    // Model for selected customers
    public class CustomerSelectionModel
    {
        public int Uid { get; set; }
        public string Btno { get; set; }
        public string CustomerName { get; set; }
        public string TariffName { get; set; }
    }
}