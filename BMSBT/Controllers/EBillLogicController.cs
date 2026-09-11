using BMSBT.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace BMSBT.Controllers
{
    public class EBillLogicController : Controller
    {
        private readonly IWebHostEnvironment _environment;

        public EBillLogicController(IWebHostEnvironment environment)
        {
            _environment = environment;
        }

        public override void OnActionExecuting(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context)
        {
            ViewBag.UserName = HttpContext.Session.GetString("UserName");
            ViewBag.LoginTime = HttpContext.Session.GetString("LoginTime");
            base.OnActionExecuting(context);
        }

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            if (HttpContext.Session.GetString("UserName") == null)
            {
                return RedirectToAction("Index", "Login");
            }

            var path = GetElectricityLogicPath();
            var markdown = "";
            if (System.IO.File.Exists(path))
            {
                markdown = await System.IO.File.ReadAllTextAsync(path);
            }
            else
            {
                ViewBag.ErrorMessage = $"File not found: {path}";
            }

            return View(new BillLogicEditViewModel
            {
                Markdown = markdown,
                FileName = "BLogic_Electricity.md"
            });
        }

        private string GetElectricityLogicPath()
        {
            const string fileName = "BLogic_Electricity.md";

            var candidates = new[]
            {
                Path.Combine(_environment.ContentRootPath, "ElectricityLogic", fileName),
                Path.Combine(_environment.ContentRootPath, "..", "ElectricityLogic", fileName),
                Path.Combine(AppContext.BaseDirectory, "ElectricityLogic", fileName),
                Path.Combine(_environment.WebRootPath ?? _environment.ContentRootPath, "ElectricityLogic", fileName)
            };

            foreach (var candidate in candidates)
            {
                var fullPath = Path.GetFullPath(candidate);
                if (System.IO.File.Exists(fullPath))
                {
                    return fullPath;
                }
            }

            return Path.GetFullPath(candidates[0]);
        }
    }
}
