# Verification

## Run the suite

From the solution directory:

```powershell
dotnet build --no-restore
dotnet test --no-build
```

Set `BREW_TEST_SQL` to run the database tests against an instance where your Windows identity can create and drop temporary test databases. Each fixture uses a new database named `BrewAndBite_Test_<unique-id>` and applies the same scripts used by the app. The fixture removes only its own database. Set `BREW_TEST_BROWSER` to `chrome` or `msedge` for an installed Chromium-based browser. Set it to `chromium` if using Playwright's bundled Chromium.

```powershell
$env:BREW_TEST_SQL = 'Server=lpc:.\SQLEXPRESS;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
$env:BREW_TEST_BROWSER = 'chrome'
dotnet test --no-build --logger 'console;verbosity=normal'
```

For Playwright's bundled browser, use `pwsh BrewAndBite.Tests/bin/Debug/net10.0/playwright.ps1 install chromium` after building.

## Automated coverage

- xUnit checks pricing, coupon limits and expiry, status transition rules, report dates, phone format, and rejection of non-image uploads.
- SQL Server tests exercise stock reservations, concurrent checkout, duplicate submissions, cancellation, category relationships, product updates, photo storage, coupon reservations, activity, reports, notifications and reviews.
- HTTP tests verify role checks, customer ownership of order and PDF routes, CSRF rejection, application account disabling, CSV export and the PDF response.
- Stripe webhook tests send locally signed Checkout events through the actual HTTP handler and verify signature checks, amount and checkout correlation, idempotency, cancellation, and reconciliation using the stored Stripe Checkout Session.
- The Playwright scenario uses a real browser and test tickets for the SQL-backed users. It exercises a mobile storefront, cart, delivery address and browser geolocation, staff fulfillment, customer tracking over SignalR, and invoice printing.

## Provider acceptance checks

Provider accounts and credentials are required for the following checks. See [integration setup](Integrations.md) for configuration.

1. **Firebase**. Register with a new email and sign in as Customer before verifying it. Assign the Admin role and check that sign-in is blocked until completing email verification. Request a reset, set a new password, sign in again, and sign out. Repeat with Google after enabling its provider. Provision a staff test account and confirm access to order and payment management.
2. **Stripe Test Mode**. Start Stripe CLI, place an online order and complete hosted Checkout with a test card. Confirm the order shows Paid after Stripe confirms the payment. Repeat with an abandoned checkout and choose **Cancel checkout**. Confirm the order is cancelled and its stock is restored.
3. **Google Maps**. Select delivery, grant location permission, drag the map marker, and confirm the reverse-geocoded address. Check the saved location from the staff order screen. Repeat with denied permission and use a manual address.

## Authentication browser test

The authentication scenario uses a local Firebase Authentication emulator with a demo project and the temporary SQL Server test database. With Firebase CLI installed, start the emulator from the solution directory.

```powershell
firebase emulators:start --only auth --project demo-brew-and-bite --config BrewAndBite.Tests/firebase-auth-emulator.json
```

In another terminal, configure SQL Server and Chrome as above, then run the authentication scenario.

```powershell
$env:FIREBASE_AUTH_EMULATOR_HOST = '127.0.0.1:9099'
dotnet test -c Release --filter FullyQualifiedName~AuthenticationBrowserTests
Remove-Item Env:FIREBASE_AUTH_EMULATOR_HOST
```

Use the [first Admin setup and Customer checks](LocalAccess.md#open-and-manage-the-admin-panel) for the hosted Firebase project. The local suite uses the emulator's out-of-band codes for verification and reset. Hosted email delivery and Google sign-in can be checked with the configured project.
