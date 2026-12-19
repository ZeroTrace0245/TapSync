using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TapSync.Shop.Services;

namespace TapSync.Shop.Pages;

public class CartModel(CartService cart) : PageModel
{
    public List<CartLine> Lines { get; private set; } = new();
    public int SubtotalCents { get; private set; }
    public int ShippingCents { get; private set; }
    public int TotalCents => SubtotalCents + ShippingCents;

    [TempData] public string? Message { get; set; }

    public async Task OnGetAsync()
    {
        Lines = await cart.GetLinesAsync();
        SubtotalCents = Lines.Sum(l => l.LineTotalCents);
        ShippingCents = cart.Shipping(SubtotalCents);
    }

    public async Task<IActionResult> OnPostAddAsync(int productId, int quantity = 1, string? returnUrl = null)
    {
        await cart.AddAsync(productId, Math.Clamp(quantity, 1, CartService.MaxQuantity));
        Message = "Added to your cart.";
        return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToPage();
    }

    public IActionResult OnPostUpdate(int productId, int quantity)
    {
        cart.SetQuantity(productId, quantity);
        return RedirectToPage();
    }

    public IActionResult OnPostRemove(int productId)
    {
        cart.SetQuantity(productId, 0);
        Message = "Removed from your cart.";
        return RedirectToPage();
    }
}
