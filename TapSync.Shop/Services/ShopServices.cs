using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TapSync.Shop.Data;

namespace TapSync.Shop.Services;

public class ShopOptions
{
    public string Currency { get; set; } = "USD";
    public int FlatShippingCents { get; set; } = 990;
    public int FreeShippingOverCents { get; set; } = 20000;

    public int ShippingFor(int subtotalCents) =>
        subtotalCents == 0 || subtotalCents >= FreeShippingOverCents ? 0 : FlatShippingCents;
}

/// <summary>Whether "Sign in with Google" is set up (client ID and secret present).</summary>
public record ExternalAuthState(bool GoogleEnabled);

public static class Money
{
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("en-US");

    public static string Format(int cents) => (cents / 100m).ToString("C", Culture);
}

public record CartLine(Product Product, int Quantity)
{
    public int LineTotalCents => Product.PriceCents * Quantity;
}

/// <summary>
/// The shopping cart, kept in the visitor's session so it works before signing in.
/// Stores only product IDs and quantities; prices always come from the database.
/// </summary>
public class CartService(IHttpContextAccessor http, ShopDbContext db, ShopOptions options)
{
    private const string Key = "cart";
    public const int MaxQuantity = 99;

    private ISession Session => http.HttpContext!.Session;

    private Dictionary<int, int> Read()
    {
        var json = Session.GetString(Key);
        if (string.IsNullOrEmpty(json)) return new();
        try { return JsonSerializer.Deserialize<Dictionary<int, int>>(json) ?? new(); }
        catch (JsonException) { return new(); }
    }

    private void Write(Dictionary<int, int> cart) => Session.SetString(Key, JsonSerializer.Serialize(cart));

    public int ItemCount => Read().Values.Sum();

    public async Task AddAsync(int productId, int quantity)
    {
        if (quantity < 1 || !await db.Products.AnyAsync(p => p.Id == productId)) return;
        var cart = Read();
        cart[productId] = Math.Min(MaxQuantity, cart.GetValueOrDefault(productId) + quantity);
        Write(cart);
    }

    public void SetQuantity(int productId, int quantity)
    {
        var cart = Read();
        if (quantity <= 0) cart.Remove(productId);
        else cart[productId] = Math.Min(MaxQuantity, quantity);
        Write(cart);
    }

    public void Clear() => Session.Remove(Key);

    public async Task<List<CartLine>> GetLinesAsync()
    {
        var cart = Read();
        if (cart.Count == 0) return new();

        var ids = cart.Keys.ToList();
        var products = await db.Products.Where(p => ids.Contains(p.Id)).ToListAsync();
        return products
            .Select(p => new CartLine(p, cart[p.Id]))
            .OrderBy(l => l.Product.Name)
            .ToList();
    }

    public int Shipping(int subtotalCents) => options.ShippingFor(subtotalCents);
}
