using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TapSync.Shop.Data;
using TapSync.Shop.Services;

namespace TapSync.Shop.Pages;

/// <summary>Shipping details and order placement. Requires sign-in (see Program.cs).</summary>
public class CheckoutModel(CartService cart, ShopDbContext db, UserManager<ShopUser> users) : PageModel
{
    public List<CartLine> Lines { get; private set; } = new();
    public int SubtotalCents { get; private set; }
    public int ShippingCents { get; private set; }

    [BindProperty]
    public ShippingInput Input { get; set; } = new();

    public class ShippingInput
    {
        [Required, StringLength(100), Display(Name = "Full name")]
        public string FullName { get; set; } = "";

        [StringLength(100), Display(Name = "Organisation (optional)")]
        public string? Organisation { get; set; }

        [Required, StringLength(200), Display(Name = "Address")]
        public string AddressLine { get; set; } = "";

        [Required, StringLength(80)]
        public string City { get; set; } = "";

        [Required, StringLength(20), Display(Name = "Postal code")]
        public string PostalCode { get; set; } = "";

        [Required, StringLength(60)]
        public string Country { get; set; } = "";

        [Required, Phone, StringLength(30)]
        public string Phone { get; set; } = "";

        [StringLength(500), Display(Name = "Delivery notes (optional)")]
        public string? Notes { get; set; }
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadCartAsync()) return RedirectToPage("/Cart");

        var me = await users.GetUserAsync(User);
        Input.FullName = me?.DisplayName ?? "";
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!await LoadCartAsync()) return RedirectToPage("/Cart");
        if (!ModelState.IsValid) return Page();

        var userId = users.GetUserId(User)!;
        var order = new Order
        {
            Number = await NewOrderNumberAsync(),
            UserId = userId,
            FullName = Input.FullName.Trim(),
            Organisation = Input.Organisation?.Trim(),
            AddressLine = Input.AddressLine.Trim(),
            City = Input.City.Trim(),
            PostalCode = Input.PostalCode.Trim(),
            Country = Input.Country.Trim(),
            Phone = Input.Phone.Trim(),
            Notes = Input.Notes?.Trim(),
            SubtotalCents = SubtotalCents,
            ShippingCents = ShippingCents,
            Lines = Lines.Select(l => new OrderLine
            {
                ProductId = l.Product.Id,
                ProductName = l.Product.Name + (l.Product.PackSize != "" ? $" ({l.Product.PackSize})" : ""),
                UnitPriceCents = l.Product.PriceCents,
                Quantity = l.Quantity,
            }).ToList(),
        };

        db.Orders.Add(order);
        await db.SaveChangesAsync();
        cart.Clear();

        TempData["JustPlaced"] = true;
        return RedirectToPage("/Orders/Details", new { number = order.Number });
    }

    private async Task<bool> LoadCartAsync()
    {
        Lines = await cart.GetLinesAsync();
        SubtotalCents = Lines.Sum(l => l.LineTotalCents);
        ShippingCents = cart.Shipping(SubtotalCents);
        return Lines.Count > 0;
    }

    /// <summary>e.g. "TS-261219-4821".</summary>
    private async Task<string> NewOrderNumberAsync()
    {
        while (true)
        {
            var number = $"TS-{DateTime.UtcNow:yyMMdd}-{RandomNumberGenerator.GetInt32(1000, 10000)}";
            if (!await db.Orders.AnyAsync(o => o.Number == number)) return number;
        }
    }
}
