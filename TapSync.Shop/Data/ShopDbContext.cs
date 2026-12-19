using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace TapSync.Shop.Data;

public class ShopDbContext(DbContextOptions<ShopDbContext> options) : IdentityDbContext<ShopUser>(options)
{
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderLine> OrderLines => Set<OrderLine>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Product>().HasIndex(p => p.Slug).IsUnique();
        builder.Entity<Order>().HasIndex(o => o.Number).IsUnique();
        builder.Entity<Order>().HasIndex(o => o.UserId);
        builder.Entity<Order>().Ignore(o => o.TotalCents);
        builder.Entity<OrderLine>().Ignore(l => l.LineTotalCents);
        builder.Entity<Product>().Ignore(p => p.SpecLines);
    }
}
