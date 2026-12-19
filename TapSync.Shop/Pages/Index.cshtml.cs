using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TapSync.Shop.Data;

namespace TapSync.Shop.Pages;

public class IndexModel(ShopDbContext db) : PageModel
{
    public List<Product> Featured { get; private set; } = new();
    public Product? Kit { get; private set; }

    public async Task OnGetAsync()
    {
        Featured = await db.Products.Where(p => p.IsFeatured && p.Category != Categories.Kits).OrderBy(p => p.Id).Take(4).ToListAsync();
        Kit = await db.Products.FirstOrDefaultAsync(p => p.Category == Categories.Kits);
    }
}
