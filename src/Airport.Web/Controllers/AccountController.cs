using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Airport.Web.Security;
namespace Airport.Web.Controllers;
public sealed class AccountController(StaffStore staff) : Controller
{
    [AllowAnonymous,HttpGet("/login")]
    public IActionResult Login(string? returnUrl=null)
    {
        if(User.Identity?.IsAuthenticated==true)return Redirect("/"+StaffAccess.Home(StaffAccess.Role(User)));
        ViewData["ReturnUrl"]=Url.IsLocalUrl(returnUrl)?returnUrl:"";return View();
    }
    [AllowAnonymous,HttpPost("/login"),EnableRateLimiting("login")]
    public async Task<IActionResult> Login(string login,string password,string? returnUrl=null)
    {
        var user=staff.Validate(login??"",password??"");
        if(user==null){Response.StatusCode=400;ViewData["Error"]="Неверный логин или пароль.";ViewData["Login"]=login;ViewData["ReturnUrl"]=Url.IsLocalUrl(returnUrl)?returnUrl:"";return View();}
        var identity=new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,user.Login),new Claim(ClaimTypes.Name,user.Name),new Claim(ClaimTypes.Role,user.Role)},CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,new ClaimsPrincipal(identity));
        // после входа администратор выбирает справочник, остальные сотрудники могут вернуться на запрошенную страницу
        var home = "/" + StaffAccess.Home(user.Role);
        return LocalRedirect(user.Role != StaffAccess.Administrator && Url.IsLocalUrl(returnUrl) ? returnUrl! : home);
    }
    [Authorize,HttpPost("/logout")]
    public async Task<IActionResult> Logout(){await HttpContext.SignOutAsync();return Redirect("/login");}
    [AllowAnonymous,HttpGet("/access-denied")]
    public IActionResult Denied(){Response.StatusCode=403;return View();}
}
