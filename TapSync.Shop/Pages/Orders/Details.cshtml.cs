using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TapSync.Shop.Data;

namespace TapSync.Shop.Pages.Orders;

public class DetailsModel(ShopDbContext db, UserManager<ShopUser> users) : PageModel
{
    public Order Order { get; private set; } = null!;
    public bool JustPlaced { get; private set; }

    public async Task<IActionResult> OnGetAsync(string number)
    {
        // Only the customer who placed an order can see it.
        var userId = users.GetUserId(User);
        var order = await db.Orders.Include(o => o.Lines)
            .FirstOrDefaultAsync(o => o.Number == number && o.UserId == userId);
        if (order == null) return NotFound();

        Order = order;
        JustPlaced = TempData["JustPlaced"] is true;
        return Page();
    }
}
