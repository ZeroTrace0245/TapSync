# TapSync Shop

The official TapSync hardware shop: NFC readers, encoders, wristbands, cards and kits.
It's an ASP.NET Core Razor Pages site with accounts (email + password, and Google sign-in).

**Right now it only runs on your computer.** Nothing is deployed, payments aren't connected,
and orders are saved as "Awaiting payment" in a local SQLite file (`shop.db`).

## Run it

```powershell
dotnet run --project TapSync.Shop --launch-profile https
```

Then open <https://localhost:7177>. In the TapSync app, the browser's home tab has
**Shop** buttons that open this address. You can change it in Settings → Browser → TapSync Shop address.

The first run creates `shop.db` with 12 demo products. Delete the file to start over.

## Turn on "Sign in with Google"

The Google button stays greyed out until you give the shop a Google OAuth client.
You create this yourself in your own Google account. It's free.

1. Open the [Google Cloud console](https://console.cloud.google.com/) and create a project (for example "TapSync Shop").
2. Go to **APIs & Services → OAuth consent screen** (or **Google Auth Platform → Branding**).
   - User type: **External**. App name: *TapSync Shop*. Add your email as the support and developer contact.
   - Under **Audience → Test users**, add the Google accounts you'll test with.
     While the app is in "Testing", only these accounts can sign in.
3. Go to **Credentials → Create credentials → OAuth client ID**.
   - Application type: **Web application**
   - Authorised JavaScript origins: `https://localhost:7177`
   - Authorised redirect URIs: `https://localhost:7177/signin-google`
4. Copy the **Client ID** and **Client secret**, then store them as user secrets.
   They live in your Windows profile, not in this repository:

   ```powershell
   dotnet user-secrets set "Authentication:Google:ClientId" "YOUR-CLIENT-ID" --project TapSync.Shop
   ```

   ```powershell
   dotnet user-secrets set "Authentication:Google:ClientSecret" "YOUR-CLIENT-SECRET" --project TapSync.Shop
   ```

5. Restart the shop. The Google buttons on **Sign in** and **Create account** are now live.

### How Google accounts are handled

- **First Google sign-in** creates a shop account from your Google name and email. No password is needed.
- **Email already registered with a password?** The shop won't silently attach Google to it.
  Sign in with your password, then use **Your account → Google → Connect**.
- From **Your account**, a Google-only user can also set a password, and anyone with a password can disconnect Google.

## Before going live

- Host it (for example Azure App Service), with a real domain and HTTPS.
- Add the production redirect URI (`https://your-domain/signin-google`) to the Google client, and publish the consent screen.
- Move from SQLite to a hosted database, and from `EnsureCreated` to EF Core migrations.
- Connect a payment provider (for example Stripe Checkout) and send order emails.
- Add an admin area for products, stock and orders.
- Set the shop address in TapSync Settings to the live URL.
