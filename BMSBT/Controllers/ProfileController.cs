using BMSBT.Models;
using BMSBT.ViewModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BMSBT.Controllers
{
    public class ProfileController : Controller
    {
        private readonly BmsbtContext _context;
        private readonly PasswordHasher<User> _passwordHasher = new();

        public ProfileController(BmsbtContext context)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var redirect = RequireLogin();
            if (redirect != null)
                return redirect;

            var user = await GetCurrentUserAsync();
            if (user == null)
                return RedirectToAction("Index", "Login");

            return View(BuildProfileViewModel(user));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ChangePassword([Bind(Prefix = "ChangePassword")] ChangePasswordViewModel model)
        {
            var redirect = RequireLogin();
            if (redirect != null)
                return redirect;

            var user = await GetCurrentUserAsync(tracking: true);
            if (user == null)
                return RedirectToAction("Index", "Login");

            var profile = BuildProfileViewModel(user);
            profile.ChangePassword = model;

            if (!ModelState.IsValid)
                return View("Index", profile);

            var verify = _passwordHasher.VerifyHashedPassword(user, user.PasswordHash, model.CurrentPassword);
            if (verify != PasswordVerificationResult.Success)
            {
                ModelState.AddModelError("ChangePassword.CurrentPassword", "Current password is incorrect.");
                return View("Index", profile);
            }

            if (string.Equals(model.CurrentPassword, model.NewPassword, StringComparison.Ordinal))
            {
                ModelState.AddModelError("ChangePassword.NewPassword", "New password must be different from the current password.");
                return View("Index", profile);
            }

            user.PasswordHash = _passwordHasher.HashPassword(user, model.NewPassword);
            await _context.SaveChangesAsync();

            TempData["ProfileSuccess"] = "Password changed successfully.";
            return RedirectToAction(nameof(Index));
        }

        private IActionResult? RequireLogin()
        {
            if (HttpContext.Session.GetString("UserName") == null)
                return RedirectToAction("Index", "Login");

            ViewBag.UserName = HttpContext.Session.GetString("UserName");
            ViewBag.LoginTime = HttpContext.Session.GetString("LoginTime");
            return null;
        }

        private async Task<User?> GetCurrentUserAsync(bool tracking = false)
        {
            var username = HttpContext.Session.GetString("UserName");
            if (string.IsNullOrWhiteSpace(username))
                return null;

            var query = tracking ? _context.Users.AsQueryable() : _context.Users.AsNoTracking();
            return await query.FirstOrDefaultAsync(u => u.Username == username);
        }

        private ProfileViewModel BuildProfileViewModel(User user)
        {
            return new ProfileViewModel
            {
                Uid = user.Uid,
                EmployeeId = user.EmployeeId,
                Username = user.Username,
                Role = user.Role,
                LoginTime = HttpContext.Session.GetString("LoginTime"),
                ChangePassword = new ChangePasswordViewModel()
            };
        }
    }
}
