using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TapSync.Shop.Data;

namespace TapSync.Shop.Pages.Products;

public class IndexModel(ShopDbContext db) : PageModel
{
    public List<Product> Products { get; private set; } = new();
    public string? Category { get; private set; }
    public string? CategorySlug { get; private set; }
    public string? Query { get; private set; }
    public string Sort { get; private set; } = "featured";

    public async Task OnGetAsync(string? category, string? q, string? sort)
    {
        Category = Categories.FromSlug(category);
        CategorySlug = Category != null ? category : null;
        Query = string.IsNullOrWhiteSpace(q) ? null : q.Trim();
        Sort = sort is "price-low" or "price-high" or "name" ? sort : "featured";

        var query = db.Products.AsQueryable();
        if (Category != null) query = query.Where(p => p.Category == Category);
        if (Query != null)
        {
            var term = Query.ToLower();
            query = query.Where(p => p.Name.ToLower().Contains(term) || p.Summary.ToLower().Contains(term) || p.Category.ToLower().Contains(term));
        }

        var list = await query.ToListAsync();
        Products = Sort switch
        {
            "price-low" => list.OrderBy(p => p.PriceCents).ToList(),
            "price-high" => list.OrderByDescending(p => p.PriceCents).ToList(),
            "name" => list.OrderBy(p => p.Name).ToList(),
            _ => list.OrderByDescending(p => p.IsFeatured).ThenBy(p => p.Id).ToList(),
        };
    }
}
