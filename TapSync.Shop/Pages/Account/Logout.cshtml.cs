using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TapSync.Shop.Data;

namespace TapSync.Shop.Pages.Account;

/// <summary>
/// Signing out is POST-only (with Razor Pages' built-in anti-forgery check) so another site
/// can't sign you out with a link.
/// </summary>
public class LogoutModel(SignInManager<ShopUser> signIn) : PageModel
{
    public IActionResult OnGet() => RedirectToPage("/Index");

    public async Task<IActionResult> OnPostAsync()
    {
        await signIn.SignOutAsync();
        return RedirectToPage("/Index");
    }
}
