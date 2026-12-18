# Brew & Bite

Brew & Bite is a .NET 10 Blazor Web App for a café storefront and its staff. It stores the catalog, user profiles, carts, stock, orders, invoices, payments and reports in SQL Server through parameterized ADO.NET repositories.

## Run locally on Windows

Install the .NET 10 SDK, SQL Server Express, and the SQL Server command-line tools. Run the following commands from the solution directory using a Windows identity allowed to create the café database.

```powershell
sqlcmd -S 'lpc:.\SQLEXPRESS' -E -C -I -b -f 65001 -i Database/001-schema.sql,Database/002-seed.sql,Database/003-expanded-menu.sql
dotnet restore
dotnet build --no-restore
dotnet dev-certs https --trust
dotnet run --project BrewAndBite.Web --no-build --launch-profile https
```

Open `https://localhost:7287`. The home page and menu use the seeded SQL records as soon as the database is available. Development configuration targets the local Windows SQL Express instance. For another instance, configure `ConnectionStrings:Cafe` using user secrets or the `ConnectionStrings__Cafe` environment variable. Use a trusted SQL Server TLS certificate and a restricted runtime database login when deploying.

The seed supplies 25 menu items with photos across six categories, and café defaults. Currency is USD and the initial tax rate is 8%. Set the café contact information, tax rate, stock alert threshold and optional storefront offer in **Admin → Settings**.

## Customer and admin access

Configure Firebase before signing in. Open `/register` to create a Customer account, then sign in at `/account`. Registration saves a SQL Server profile with the Customer role and customers can sign in immediately. Admin and Staff must verify their email before entering the management panel. Users can browse the menu, add items to a saved cart, apply coupons, order, and visit `/dashboard` for their own profile, orders, payments and notifications.

To provision an Admin or Staff account, first register the account and sign in as Customer. In the Firebase console, confirm the UID for that account. An authorized SQL operator can then run this against `BrewAndBiteDB` in SSMS.

```sql
EXEC dbo.ProvisionRole @FirebaseUid = N'<firebase-uid>', @Role = 'Admin';
```

Sign out and back in to acquire the new role. If prompted, request a verification email, open the link, and sign in again before opening `/admin`. Use `Staff` as the role for employees who handle orders, cash payments and reports. Admins can also manage products, categories, customers, coupons, café settings and activity. The provisioning procedure replaces the account's existing role. The application derives roles from SQL Server and invalidates existing sessions after a database role or access change.

## What’s included

- SQL-backed menu, featured items, paid-order bestsellers, verified-purchase reviews, and a configurable storefront offer.
- Customer profile, persistent cart, server-side stock and coupon validation, delivery address and coordinates, and dine-in, takeaway and delivery checkout.
- Cash and Stripe Test Mode payment flows, transactional order creation, payment history, and a customer order timeline that refreshes over Blazor Server's SignalR connection.
- Separate admin dashboard with real revenue and sales charts, low-stock alerts, recent orders and payments, and management for products, images, categories, customers, coupons and settings.
- Order fulfillment and cancellation, invoices with printing and downloadable PDFs, CSV sales reports grouped by day, week, month or year, and administrative activity logs.

## Configuration and verification

- [Firebase, Stripe, and Google Maps setup](Documentation/Integrations.md)
- [Database access in SSMS, table map, and admin sign-in](Documentation/LocalAccess.md)
- [Automated tests and manual provider checks](Documentation/Testing.md)
- [Configuration template](BrewAndBite.Web/appsettings.json)

Stripe test payments and Google address search require their own credentials. The OpenStreetMap delivery pin, written delivery address, and cash checkout remain available after Firebase and SQL Server are configured. Stripe payments and refunds use distinct workflows. This app handles test-mode Checkout and expires unpaid sessions. Refunds for already-paid orders are outside the application. Product removal archives the item so historical orders remain readable. Invoice pages offer separate Print and Download PDF actions.

