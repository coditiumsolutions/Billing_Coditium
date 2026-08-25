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
            var fromRepo = Path.GetFullPath(Path.Combine(_environment.ContentRootPath, "..", "BusinessLogics", "BLogic_Electricity.md"));
            if (System.IO.File.Exists(fromRepo))
            {
                return fromRepo;
            }

            return Path.GetFullPath(Path.Combine(_environment.ContentRootPath, "BusinessLogics", "BLogic_Electricity.md"));
        }
    }
}
