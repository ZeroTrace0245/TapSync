using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TapSync.Shop.Data;
using TapSync.Shop.Services;

namespace TapSync.Shop.Pages.Account;

public class RegisterModel(UserManager<ShopUser> users, SignInManager<ShopUser> signIn, ExternalAuthState external) : PageModel
{
    [BindProperty]
    public InputModel Input { get; set; } = new();

    public string ReturnUrl { get; private set; } = "/";

    public bool GoogleEnabled => external.GoogleEnabled;

    public class InputModel
    {
        [Required, StringLength(100), Display(Name = "Your name")]
        public string DisplayName { get; set; } = "";

        [Required, EmailAddress]
        public string Email { get; set; } = "";

        [Required, StringLength(100, MinimumLength = 8, ErrorMessage = "Use at least 8 characters.")]
        [DataType(DataType.Password)]
        public string Password { get; set; } = "";

        [DataType(DataType.Password), Display(Name = "Confirm password")]
        [Compare(nameof(Password), ErrorMessage = "The passwords don't match.")]
        public string ConfirmPassword { get; set; } = "";
    }

    public void OnGet(string? returnUrl) => ReturnUrl = SafeReturnUrl(returnUrl);

    public async Task<IActionResult> OnPostAsync(string? returnUrl)
    {
        ReturnUrl = SafeReturnUrl(returnUrl);
        if (!ModelState.IsValid) return Page();

        var user = new ShopUser { UserName = Input.Email, Email = Input.Email, DisplayName = Input.DisplayName.Trim() };
        var result = await users.CreateAsync(user, Input.Password);
        if (result.Succeeded)
        {
            await signIn.SignInAsync(user, isPersistent: true);
            return LocalRedirect(ReturnUrl);
        }

        foreach (var error in result.Errors)
        {
            var message = error.Code is "DuplicateUserName" or "DuplicateEmail"
                ? "An account with this email already exists. Try signing in instead."
                : error.Description;
            if (!ModelState.Values.SelectMany(v => v.Errors).Any(e => e.ErrorMessage == message))
            {
                ModelState.AddModelError(string.Empty, message);
            }
        }
        return Page();
    }

    private string SafeReturnUrl(string? url) => !string.IsNullOrEmpty(url) && Url.IsLocalUrl(url) ? url : "/";
}
