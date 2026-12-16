using Microsoft.AspNetCore.Mvc;
using ari_final_sa_capstone.Data;
using ari_final_sa_capstone.Models;
using ari_final_sa_capstone.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Http;
using System.Threading.Tasks;
using System.Linq;

namespace ari_final_sa_capstone.Controllers
{
    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    public class AccountController : Controller
    {
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IEmailSender _emailSender;
        private readonly ApplicationDbContext _db;

        public AccountController(
            SignInManager<ApplicationUser> signInManager,
            UserManager<ApplicationUser> userManager,
            IEmailSender emailSender,
            ApplicationDbContext db)
        {
            _signInManager = signInManager;
            _userManager = userManager;
            _emailSender = emailSender;
            _db = db;
        }

        [HttpGet]
        public async Task<IActionResult> SessionStatus()
        {
            if (User?.Identity?.IsAuthenticated != true)
            {
                return Json(new { active = false });
            }

            var user = await _userManager.GetUserAsync(User);
            if (user == null || !user.IsActive)
            {
                await _signInManager.SignOutAsync();
                try { HttpContext.Session.Clear(); } catch { }
                return Json(new { active = false });
            }

            return Json(new { active = true });
        }

        [HttpGet]
        public IActionResult Login(string returnUrl = null, string disabled = null)
        {
            if (User?.Identity?.IsAuthenticated == true)
                return RedirectToAction("Index", "Home");

            if (disabled == "1")
            {
                ModelState.AddModelError(string.Empty, "Your administrator account has been disabled or removed. Please contact the Super Admin.");
            }

            ViewData["ReturnUrl"] = returnUrl;
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(LoginViewModel model, string returnUrl = null)
        {
            ViewData["ReturnUrl"] = returnUrl;
            if (!ModelState.IsValid)
                return View(model);

            var user = await _userManager.FindByEmailAsync(model.Email);
            if (user != null)
            {
                if (!user.IsActive)
                {
                    await AuditLogger.LogAsync(_db, HttpContext, $"Blocked login attempt for disabled admin account ({model.Email})", model.Email);
                    ModelState.AddModelError(string.Empty, "This administrator account has been disabled. Please contact the Super Admin.");
                    return View(model);
                }

                // Force isPersistent to false so it requires login every time the browser is restarted.
                var result = await _signInManager.PasswordSignInAsync(user.UserName, model.Password, isPersistent: false, lockoutOnFailure: true);
                if (result.Succeeded)
                {
                    var roles = await _userManager.GetRolesAsync(user);
                    var role = roles.FirstOrDefault() ?? string.Empty;
                    HttpContext.Session.SetString("UserRole", role);
                    HttpContext.Session.SetString("UserName", user.FullName ?? user.Email);

                    await AuditLogger.LogAsync(_db, HttpContext, $"Signed in to the system ({(string.IsNullOrEmpty(role) ? "User" : role)})", user.Email ?? user.UserName);

                    if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                        return Redirect(returnUrl);

                    // If the signed in user is any of the admin roles, go to the admin dashboard.
                    if (role == "SuperAdmin" || role == "BantayDagatAdmin" || role == "FisheriesAdmin")
                    {
                        return RedirectToAction("Index", "AdminDashboard");
                    }

                    // Default: redirect to public overview
                    return RedirectToAction("Index", "Home");
                }
                if (result.IsLockedOut)
                {
                    await AuditLogger.LogAsync(_db, HttpContext, $"Account locked out after repeated failed login attempts ({model.Email})", model.Email);
                    ViewData["IsLockedOut"] = true;
                    return View(model);
                }
            }

            ModelState.AddModelError(string.Empty, "Invalid login attempt.");
            return View(model);
        }

        [HttpGet]
        public IActionResult ForgotPassword()
        {
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
        {
            if (ModelState.IsValid)
            {
                var user = await _userManager.FindByEmailAsync(model.Email);
                if (user == null || !(await _userManager.IsEmailConfirmedAsync(user)))
                {
                    // Don't reveal that the user does not exist or is not confirmed
                    // However, we don't have email confirmation in this app, so we bypass the IsEmailConfirmedAsync check
                }
                
                if (user != null) 
                {
                    var code = await _userManager.GeneratePasswordResetTokenAsync(user);
                    var callbackUrl = Url.Action("ResetPassword", "Account", new { userId = user.Id, code = code }, protocol: HttpContext.Request.Scheme);

                    await _emailSender.SendEmailAsync(
                        model.Email,
                        "Reset Password",
                        $"Please reset your password by clicking here: <a href='{callbackUrl}'>link</a>");
                }
                return RedirectToAction(nameof(ForgotPasswordConfirmation));
            }

            return View(model);
        }

        [HttpGet]
        public IActionResult ForgotPasswordConfirmation()
        {
            return View();
        }

        [HttpGet]
        public IActionResult ResetPassword(string code = null)
        {
            return code == null ? BadRequest("A code must be supplied for password reset.") : View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = await _userManager.FindByEmailAsync(model.Email);
            if (user == null)
            {
                // Don't reveal that the user does not exist
                return RedirectToAction(nameof(ResetPasswordConfirmation));
            }

            var result = await _userManager.ResetPasswordAsync(user, model.Token, model.Password);
            if (result.Succeeded)
            {
                await AuditLogger.LogAsync(_db, HttpContext, $"Completed self-service password reset ({model.Email})", model.Email);
                return RedirectToAction(nameof(ResetPasswordConfirmation));
            }

            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }
            return View(model);
        }

        [HttpGet]
        public IActionResult ResetPasswordConfirmation()
        {
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            var actor = User?.Identity?.Name ?? HttpContext.Session.GetString("UserName") ?? "admin";
            await AuditLogger.LogAsync(_db, HttpContext, "Signed out of the system", actor);
            await _signInManager.SignOutAsync();
            HttpContext.Session.Remove("UserRole");
            HttpContext.Session.Remove("UserName");
            return RedirectToAction("Login", "Account");
        }
    }
}
