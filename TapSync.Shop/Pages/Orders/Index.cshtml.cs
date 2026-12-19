using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TapSync.Shop.Data;

namespace TapSync.Shop.Pages.Orders;

public class IndexModel(ShopDbContext db, UserManager<ShopUser> users) : PageModel
{
    public List<Order> Orders { get; private set; } = new();

    public async Task OnGetAsync()
    {
        var userId = users.GetUserId(User);
        Orders = await db.Orders
            .Where(o => o.UserId == userId)
            .OrderByDescending(o => o.CreatedUtc)
            .Include(o => o.Lines)
            .ToListAsync();
    }
}
