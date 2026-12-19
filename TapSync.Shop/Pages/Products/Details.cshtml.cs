using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TapSync.Shop.Data;

namespace TapSync.Shop.Pages.Products;

public class DetailsModel(ShopDbContext db) : PageModel
{
    public Product Product { get; private set; } = null!;
    public List<Product> Related { get; private set; } = new();

    public async Task<IActionResult> OnGetAsync(string slug)
    {
        var product = await db.Products.FirstOrDefaultAsync(p => p.Slug == slug);
        if (product == null) return NotFound();

        Product = product;
        Related = await db.Products
            .Where(p => p.Id != product.Id && (p.Category == product.Category || p.IsFeatured))
            .OrderByDescending(p => p.Category == product.Category)
            .Take(3)
            .ToListAsync();
        return Page();
    }
}
