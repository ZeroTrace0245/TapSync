using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TapSync.Shop.Data;
using TapSync.Shop.Services;

namespace TapSync.Shop.Pages.Account;

public class LoginModel(SignInManager<ShopUser> signIn, ExternalAuthState external) : PageModel
{
    [BindProperty]
    public InputModel Input { get; set; } = new();

    public string ReturnUrl { get; private set; } = "/";

    public bool GoogleEnabled => external.GoogleEnabled;

    [TempData]
    public string? Message { get; set; }

    public class InputModel
    {
        [Required, EmailAddress]
        public string Email { get; set; } = "";

        [Required, DataType(DataType.Password)]
        public string Password { get; set; } = "";

        [Display(Name = "Keep me signed in")]
        public bool RememberMe { get; set; } = true;
    }

    public IActionResult OnGet(string? returnUrl)
    {
        ReturnUrl = SafeReturnUrl(returnUrl);
        if (User.Identity?.IsAuthenticated == true) return LocalRedirect(ReturnUrl);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? returnUrl)
    {
        ReturnUrl = SafeReturnUrl(returnUrl);
        if (!ModelState.IsValid) return Page();

        var result = await signIn.PasswordSignInAsync(Input.Email, Input.Password, Input.RememberMe, lockoutOnFailure: true);
        if (result.Succeeded) return LocalRedirect(ReturnUrl);

        ModelState.AddModelError(string.Empty, result.IsLockedOut
            ? "Too many attempts. Your account is locked for 10 minutes."
            : "That email and password don't match an account.");
        return Page();
    }

    /// <summary>Starts "Sign in with Google": sends the browser to Google's sign-in page.</summary>
    public IActionResult OnPostGoogle(string? returnUrl)
    {
        if (!GoogleEnabled) return RedirectToPage(new { returnUrl });

        var callback = Url.Page("/Account/ExternalLogin", pageHandler: "Callback", values: new { returnUrl = SafeReturnUrl(returnUrl) });
        var properties = signIn.ConfigureExternalAuthenticationProperties("Google", callback);
        return Challenge(properties, "Google");
    }

    private string SafeReturnUrl(string? url) => !string.IsNullOrEmpty(url) && Url.IsLocalUrl(url) ? url : "/";
}
