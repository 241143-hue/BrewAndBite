# Local database and admin access

## Browse SQL Server tables

SQL Server Management Studio 22 is installed on this machine. Open **SQL Server Management Studio** from the Windows Start menu. In the connection window choose **Database Engine**, enter `.\SQLEXPRESS` as the server name, and select **Windows Authentication**. The app's local development configuration uses the same SQL Server Express instance through the local shared-memory connection.

If SSMS reports an untrusted certificate when connecting to this local instance, select **Trust server certificate** in the connection settings and try again. Use the SSMS [connection quickstart](https://learn.microsoft.com/sql/ssms/quickstarts/ssms-connect) for the connection dialog.

From **Object Explorer**, expand **Databases → BrewAndBiteDB → Tables**. Press **F8** if Object Explorer is hidden. Right-click a table and choose **Select Top 1000 Rows** to see its records. See the [Object Explorer guide](https://learn.microsoft.com/en-us/ssms/object/open-and-configure-object-explorer).

| Table | Records |
|---|---|
| `dbo.Users`, `dbo.CustomerProfiles` | Firebase UID, email and login access, plus the customer's name and phone |
| `dbo.Roles`, `dbo.UserRoles` | Available roles and roles assigned to accounts |
| `dbo.Products`, `dbo.Categories`, `dbo.ProductImages` | Menu, prices, stock, categories, and product photos |
| `dbo.Carts`, `dbo.CartItems` | Saved baskets and quantities |
| `dbo.Orders`, `dbo.OrderItems`, `dbo.OrderStatusHistory` | Orders, purchased items, and tracking history |
| `dbo.DeliveryAddresses` | Delivery addresses and map coordinates |
| `dbo.Payments`, `dbo.Invoices`, `dbo.StripeEvents` | Payments, invoices, and processed Stripe webhook events |
| `dbo.Coupons`, `dbo.CouponUsage` | Discount codes and order redemptions |
| `dbo.Reviews`, `dbo.Notifications` | Ratings for delivered items and customer updates |
| `dbo.CafeSettings`, `dbo.ActivityLogs` | Café settings and management activity |

Use a separate SQL operator login for schema updates and `dbo.ProvisionRole`. Use the application database login for routine access to café data.

Use **New Query** for a read-only menu summary.

```sql
USE BrewAndBiteDB;

SELECT c.Name AS Category, p.Name AS Product, p.Price, p.Stock, p.Available, i.Url AS ImageUrl
FROM dbo.Products p
JOIN dbo.Categories c ON c.Id = p.CategoryId
LEFT JOIN dbo.ProductImages i ON i.ProductId = p.Id
WHERE p.Archived = 0
ORDER BY c.Name, p.Name;
```

If the original seven-item database already exists and needs the menu update, run the following from the workspace. The expansion can be reapplied safely.

```powershell
sqlcmd -S 'lpc:.\SQLEXPRESS' -E -C -I -b -f 65001 -i Database/003-expanded-menu.sql
```

## Open and manage the admin panel

1. Start the app with `dotnet run --project BrewAndBite.Web --launch-profile https`. The [README](../README.md) covers local HTTPS and first-time setup.
2. Configure [Firebase Authentication](Integrations.md#firebase-authentication) for your existing project. Open [Create Account](https://localhost:7287/register), enter your name and contact details, and submit. This creates a Firebase identity and saves a Customer profile in SQL Server. Sign in first at [the account page](https://localhost:7287/account) to confirm your customer profile. After the role is assigned, verify your email when the app prompts you.
3. In **Firebase Console → Authentication → Users**, copy the UID for the email you verified. If you already signed in to Brew & Bite, you can also find the UID in SSMS using this query. Replace the example email with your own.

   ```sql
   USE BrewAndBiteDB;
   SELECT Email, FirebaseUid FROM dbo.Users WHERE Email = N'your-email@example.com';
   ```

   In SSMS, use **New Query** to provision the Admin role for that UID.

   ```sql
   USE BrewAndBiteDB;
   EXEC dbo.ProvisionRole @FirebaseUid = N'<paste-your-firebase-uid>', @Role = 'Admin';
   ```

4. Sign out and sign back in with the same Firebase email and password. If prompted, select **Resend verification email**, open the link from your inbox, and sign in again. Open the [Admin panel](https://localhost:7287/admin). The login details belong to the Firebase account you registered. SQL Server stores its profile and role.

Use **Admin Panel** in the storefront header after signing in as Admin. Open **Admin → Products** to add items, upload photos, and change prices or stock. Use **Admin → Categories** to organize the menu and **Admin → Settings** to manage café information.

## Check Customer and Staff access

- Register a separate test account at [/register](https://localhost:7287/register). Sign in at [/account](https://localhost:7287/account) and confirm it opens [/dashboard](https://localhost:7287/dashboard) with the supplied name and phone. Open [/admin](https://localhost:7287/admin) while signed in and confirm access is restricted. Sign out from the profile, then confirm the dashboard sends you back to sign in.
- An administrator signs in through the same [/account](https://localhost:7287/account) page and lands at [/admin](https://localhost:7287/admin). Verify that **Products** opens. For an employee test account, repeat the provisioning command using its UID and `@Role = 'Staff'`, then sign in again. Staff can open **Orders**, **Payments**, and **Reports**. Product and customer management require Admin.
- Use [Forgot Password](https://localhost:7287/forgot-password) to request a reset link from Firebase. If an Admin or Staff sign-in requires verification, choose **Resend verification email** after the site prompts you.
If the admin link is missing, run `dotnet run --project BrewAndBite.Web --launch-profile https -- --check-setup` from the workspace. A database with zero enabled Admin accounts still needs the SQL role assignment above. If an Admin exists, sign out and back in with the same email that was provisioned.
