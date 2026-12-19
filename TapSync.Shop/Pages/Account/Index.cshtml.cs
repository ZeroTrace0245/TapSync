using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TapSync.Shop.Data;
using TapSync.Shop.Services;

namespace TapSync.Shop.Pages.Account;

/// <summary>"Your account": name, sign-in methods (password, Google) and recent orders.</summary>
public class IndexModel(UserManager<ShopUser> users, SignInManager<ShopUser> signIn, ShopDbContext db, ExternalAuthState external) : PageModel
{
    public ShopUser Me { get; private set; } = null!;
    public bool HasPassword { get; private set; }
    public bool HasGoogle { get; private set; }
    public bool GoogleEnabled => external.GoogleEnabled;
    public List<Order> RecentOrders { get; private set; } = new();

    [TempData] public string? Message { get; set; }
    [TempData] public string? Error { get; set; }

    [BindProperty, StringLength(100), Display(Name = "Your name")]
    public string? DisplayName { get; set; }

    [BindProperty, DataType(DataType.Password)]
    public string? NewPassword { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadAsync()) return Challenge();
        DisplayName = Me.DisplayName;
        return Page();
    }

    public async Task<IActionResult> OnPostNameAsync()
    {
        if (!await LoadAsync()) return Challenge();
        Me.DisplayName = string.IsNullOrWhiteSpace(DisplayName) ? null : DisplayName.Trim();
        await users.UpdateAsync(Me);
        await signIn.RefreshSignInAsync(Me);
        Message = "Name saved.";
        return RedirectToPage();
    }

    /// <summary>Lets someone who signed up with Google also sign in with a password.</summary>
    public async Task<IActionResult> OnPostSetPasswordAsync()
    {
        if (!await LoadAsync()) return Challenge();
        if (HasPassword || string.IsNullOrEmpty(NewPassword)) return RedirectToPage();

        var result = await users.AddPasswordAsync(Me, NewPassword);
        if (result.Succeeded)
        {
            await signIn.RefreshSignInAsync(Me);
            Message = "Password set. You can now sign in with your email too.";
        }
        else
        {
            Error = string.Join(" ", result.Errors.Select(e => e.Description));
        }
        return RedirectToPage();
    }

    /// <summary>Connect Google to this account: off to Google, back to OnGetLinkCallbackAsync.</summary>
    public async Task<IActionResult> OnPostLinkGoogleAsync()
    {
        if (!GoogleEnabled) return RedirectToPage();
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);

        var callback = Url.Page("/Account/Index", pageHandler: "LinkCallback");
        var properties = signIn.ConfigureExternalAuthenticationProperties("Google", callback, users.GetUserId(User));
        return Challenge(properties, "Google");
    }

    public async Task<IActionResult> OnGetLinkCallbackAsync()
    {
        if (!await LoadAsync()) return Challenge();

        var info = await signIn.GetExternalLoginInfoAsync(Me.Id);
        if (info == null)
        {
            Error = "Connecting Google didn't finish. Please try again.";
            return RedirectToPage();
        }

        var result = await users.AddLoginAsync(Me, info);
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
        if (result.Succeeded)
        {
            await signIn.RefreshSignInAsync(Me);
            Message = "Google connected. You can now sign in with Google.";
        }
        else
        {
            Error = "That Google account is already connected to a different TapSync account.";
        }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostUnlinkGoogleAsync()
    {
        if (!await LoadAsync()) return Challenge();
        if (!HasPassword)
        {
            Error = "Set a password first, otherwise you'd have no way to sign in.";
            return RedirectToPage();
        }

        var google = (await users.GetLoginsAsync(Me)).FirstOrDefault(l => l.LoginProvider == "Google");
        if (google != null)
        {
            await users.RemoveLoginAsync(Me, google.LoginProvider, google.ProviderKey);
            await signIn.RefreshSignInAsync(Me);
            Message = "Google disconnected.";
        }
        return RedirectToPage();
    }

    private async Task<bool> LoadAsync()
    {
        var user = await users.GetUserAsync(User);
        if (user == null) return false;

        Me = user;
        HasPassword = await users.HasPasswordAsync(user);
        HasGoogle = (await users.GetLoginsAsync(user)).Any(l => l.LoginProvider == "Google");
        RecentOrders = await db.Orders
            .Where(o => o.UserId == user.Id)
            .OrderByDescending(o => o.CreatedUtc)
            .Take(3)
            .Include(o => o.Lines)
            .ToListAsync();
        return true;
    }
}
