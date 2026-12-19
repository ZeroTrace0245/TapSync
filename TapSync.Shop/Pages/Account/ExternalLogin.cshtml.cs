using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TapSync.Shop.Data;

namespace TapSync.Shop.Pages.Account;

/// <summary>Google sends the browser back here after the user signs in there.</summary>
public class ExternalLoginModel(SignInManager<ShopUser> signIn, UserManager<ShopUser> users, ILogger<ExternalLoginModel> log) : PageModel
{
    [TempData]
    public string? Message { get; set; }

    public IActionResult OnGet() => RedirectToPage("/Account/Login");

    public async Task<IActionResult> OnGetCallbackAsync(string? returnUrl, string? remoteError)
    {
        returnUrl = !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : "/";

        if (remoteError != null)
        {
            return BackToLogin($"Google sign-in didn't finish: {remoteError}", returnUrl);
        }

        var info = await signIn.GetExternalLoginInfoAsync();
        if (info == null)
        {
            return BackToLogin("Google sign-in didn't finish. Please try again.", returnUrl);
        }

        // Returning customer who has signed in with Google before.
        var result = await signIn.ExternalLoginSignInAsync(info.LoginProvider, info.ProviderKey, isPersistent: true, bypassTwoFactor: true);
        if (result.Succeeded)
        {
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
            return LocalRedirect(returnUrl);
        }
        if (result.IsLockedOut)
        {
            return BackToLogin("This account is locked for a few minutes. Please try again later.", returnUrl);
        }

        var email = info.Principal.FindFirstValue(ClaimTypes.Email);
        if (string.IsNullOrEmpty(email))
        {
            return BackToLogin("Google didn't share an email address, so we can't create your account.", returnUrl);
        }

        // An email/password account with this address already exists. Don't attach Google to it
        // automatically: whoever created it never proved they own the address. The owner can sign
        // in with the password and connect Google from "Your account".
        if (await users.FindByEmailAsync(email) != null)
        {
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
            return BackToLogin($"There's already an account for {email}. Sign in with your password, then connect Google from Your account.", returnUrl);
        }

        // First Google sign-in: create the account. Google has verified the email address.
        var user = new ShopUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            DisplayName = info.Principal.FindFirstValue(ClaimTypes.Name) ?? info.Principal.FindFirstValue(ClaimTypes.GivenName),
        };

        var created = await users.CreateAsync(user);
        if (created.Succeeded)
        {
            created = await users.AddLoginAsync(user, info);
        }
        if (!created.Succeeded)
        {
            log.LogWarning("Could not create account from Google sign-in: {Errors}", string.Join("; ", created.Errors.Select(e => e.Description)));
            return BackToLogin("We couldn't create your account. Please try again.", returnUrl);
        }

        await signIn.SignInAsync(user, isPersistent: true, info.LoginProvider);
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
        return LocalRedirect(returnUrl);
    }

    private IActionResult BackToLogin(string message, string returnUrl)
    {
        Message = message;
        return RedirectToPage("/Account/Login", new { returnUrl });
    }
}
