using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TapSync.Shop.Data;
using TapSync.Shop.Services;

var builder = WebApplication.CreateBuilder(args);

// ---- Data ----
builder.Services.AddDbContext<ShopDbContext>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Shop")));

// ---- Accounts: email + password (ASP.NET Core Identity) ----
builder.Services
    .AddIdentity<ShopUser, IdentityRole>(o =>
    {
        o.User.RequireUniqueEmail = true;
        o.Password.RequiredLength = 8;
        o.Password.RequireNonAlphanumeric = false;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);
    })
    .AddEntityFrameworkStores<ShopDbContext>()
    .AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(o =>
{
    o.LoginPath = "/Account/Login";
    o.LogoutPath = "/Account/Logout";
    o.AccessDeniedPath = "/Account/AccessDenied";
    o.Cookie.Name = "TapSync.Shop.Auth";
    o.SlidingExpiration = true;
    o.ExpireTimeSpan = TimeSpan.FromDays(14);
});

// ---- Sign in with Google (only when a client ID and secret are configured) ----
// Set them with:  dotnet user-secrets set "Authentication:Google:ClientId" "<id>"
//                 dotnet user-secrets set "Authentication:Google:ClientSecret" "<secret>"
var googleId = builder.Configuration["Authentication:Google:ClientId"];
var googleSecret = builder.Configuration["Authentication:Google:ClientSecret"];
bool googleEnabled = !string.IsNullOrWhiteSpace(googleId) && !string.IsNullOrWhiteSpace(googleSecret);
if (googleEnabled)
{
    builder.Services.AddAuthentication().AddGoogle(o =>
    {
        o.ClientId = googleId!;
        o.ClientSecret = googleSecret!;
        o.Scope.Add("profile");
        o.SaveTokens = false;
    });
}
builder.Services.AddSingleton(new ExternalAuthState(googleEnabled));

// ---- Shop ----
builder.Services.AddSingleton(builder.Configuration.GetSection("Shop").Get<ShopOptions>() ?? new ShopOptions());
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(o =>
{
    o.Cookie.Name = "TapSync.Shop.Session";
    o.Cookie.HttpOnly = true;
    o.Cookie.IsEssential = true;
    o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    o.IdleTimeout = TimeSpan.FromDays(2);
});
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<CartService>();

builder.Services.AddRazorPages(o =>
{
    o.Conventions.AuthorizePage("/Checkout");
    o.Conventions.AuthorizeFolder("/Orders");
    o.Conventions.AuthorizePage("/Account/Index");
});

var app = builder.Build();

// Create the database and the starting catalog on first run.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ShopDbContext>();
    db.Database.EnsureCreated();
    SeedData.Seed(db);
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseSession();
app.UseAuthentication();
app.UseAuthorization();
app.MapRazorPages();

if (!googleEnabled)
{
    app.Logger.LogWarning("Sign in with Google is off: no client ID/secret configured. See TapSync.Shop/README.md.");
}

app.Run();
