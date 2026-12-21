using System.Security.Claims;
using ChicksNDrip.Data;
using ChicksNDrip.Helpers;
using ChicksNDrip.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ChicksNDrip.Controllers;

public class AccountController : Controller
{
    private readonly AppDbContext _db;

    public AccountController(AppDbContext db)
    {
        _db = db;
    }

    // Also the landing page for "access denied": signed-in users are sent to their own home screen.
    [AllowAnonymous]
    public IActionResult Index()
    {
        return User.Identity != null && User.Identity.IsAuthenticated ? GoHome() : RedirectToAction("Login");
    }

    [HttpGet, AllowAnonymous]
    public IActionResult Login(string returnUrl)
    {
        if (User.Identity != null && User.Identity.IsAuthenticated) return GoHome();
        ViewBag.ReturnUrl = returnUrl;
        return View(new LoginViewModel());
    }

    [HttpPost, AllowAnonymous]
    public async Task<IActionResult> Login(LoginViewModel model, string returnUrl)
    {
        ViewBag.ReturnUrl = returnUrl;
        if (!ModelState.IsValid) return View(model);

        var username = model.Username.Trim().ToLower();
        var user = _db.Users.FirstOrDefault(u => u.Username.ToLower() == username);
        if (user == null || !PasswordHelper.Verify(model.Password, user.PasswordHash))
        {
            ModelState.AddModelError("", "Incorrect username or password.");
            return View(model);
        }

        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, user.UserID.ToString()),
            new Claim(ClaimTypes.Name, user.Username),
            new Claim(ClaimTypes.Role, user.Role)
        };
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        var properties = new AuthenticationProperties { IsPersistent = model.RememberMe };
        if (model.RememberMe) properties.ExpiresUtc = DateTimeOffset.UtcNow.AddDays(14);
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity),
            properties);

        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return Redirect(returnUrl);
        return GoHome(user.Role);
    }

    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction("Login");
    }

    private IActionResult GoHome(string role = null)
    {
        role ??= User.IsInRole(Const.Admin) ? Const.Admin : Const.Cashier;
        return role == Const.Admin
            ? RedirectToAction("Dashboard", "Admin")
            : RedirectToAction("Index", "Pos");
    }
}
