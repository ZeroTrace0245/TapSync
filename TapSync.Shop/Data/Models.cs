using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;

namespace TapSync.Shop.Data;

/// <summary>A shop customer. Signs in with email and password, Google, or both.</summary>
public class ShopUser : IdentityUser
{
    [MaxLength(100)]
    public string? DisplayName { get; set; }
}

public static class Categories
{
    public const string Readers = "Readers";
    public const string Encoders = "Encoders";
    public const string Wristbands = "Wristbands";
    public const string Cards = "Cards";
    public const string Tags = "Tags & fobs";
    public const string Kits = "Kits";

    public static readonly string[] All = { Readers, Encoders, Wristbands, Cards, Tags, Kits };

    /// <summary>URL-friendly name, e.g. "Tags & fobs" → "tags-fobs".</summary>
    public static string Slug(string category) =>
        new string(category.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray())
            .Replace("---", "-").Trim('-');

    public static string? FromSlug(string? slug) => All.FirstOrDefault(c => Slug(c) == slug);
}

public class Product
{
    public int Id { get; set; }

    [MaxLength(80)]
    public required string Slug { get; set; }

    [MaxLength(120)]
    public required string Name { get; set; }

    [MaxLength(40)]
    public required string Category { get; set; }

    [MaxLength(200)]
    public required string Summary { get; set; }

    public required string Description { get; set; }

    /// <summary>Price in cents, to avoid rounding issues.</summary>
    public int PriceCents { get; set; }

    /// <summary>e.g. "Pack of 50". Empty for single items.</summary>
    [MaxLength(40)]
    public string PackSize { get; set; } = "";

    /// <summary>File name in wwwroot/img/products.</summary>
    [MaxLength(80)]
    public required string Image { get; set; }

    /// <summary>One specification per line.</summary>
    public string Specs { get; set; } = "";

    [MaxLength(30)]
    public string? Badge { get; set; }

    public bool IsFeatured { get; set; }

    public int StockCount { get; set; } = 100;

    public IEnumerable<string> SpecLines =>
        Specs.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

public static class OrderStatus
{
    public const string AwaitingPayment = "Awaiting payment";
    public const string Paid = "Paid";
    public const string Shipped = "Shipped";
    public const string Cancelled = "Cancelled";
}

public class Order
{
    public int Id { get; set; }

    [MaxLength(20)]
    public required string Number { get; set; }

    [MaxLength(450)]
    public required string UserId { get; set; }

    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    [MaxLength(30)]
    public string Status { get; set; } = OrderStatus.AwaitingPayment;

    // Shipping details
    [MaxLength(100)] public required string FullName { get; set; }
    [MaxLength(100)] public string? Organisation { get; set; }
    [MaxLength(200)] public required string AddressLine { get; set; }
    [MaxLength(80)] public required string City { get; set; }
    [MaxLength(20)] public required string PostalCode { get; set; }
    [MaxLength(60)] public required string Country { get; set; }
    [MaxLength(30)] public required string Phone { get; set; }
    [MaxLength(500)] public string? Notes { get; set; }

    public int SubtotalCents { get; set; }
    public int ShippingCents { get; set; }
    public int TotalCents => SubtotalCents + ShippingCents;

    public List<OrderLine> Lines { get; set; } = new();
}

public class OrderLine
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public int ProductId { get; set; }

    /// <summary>Name and price are copied so old orders don't change if the catalog does.</summary>
    [MaxLength(120)]
    public required string ProductName { get; set; }

    public int UnitPriceCents { get; set; }
    public int Quantity { get; set; }
    public int LineTotalCents => UnitPriceCents * Quantity;
}
