# External service setup

The repository includes blank values for account-specific settings. Set the values locally with user secrets or pass them to a managed deployment as environment variables using double underscores in place of colons. Never commit service account JSON, database passwords, Stripe keys or webhook signing secrets.

## Firebase Authentication

1. Create a Firebase project, register a Web app, and enable the Email/Password provider in Authentication. Configure the verification and password reset email templates as needed.
2. If using Google Sign-In, enable the Google provider and select a project support email. Add your local or published hostname under Authentication → Settings → Authorized domains. Add `localhost` for local use if it is absent.
3. Set the Firebase web configuration from the registered app. These browser values are sent to the client so it can initialize the Firebase JavaScript SDK.

```powershell
dotnet user-secrets set 'Firebase:ApiKey' '<web-api-key>' --project BrewAndBite.Web
dotnet user-secrets set 'Firebase:AuthDomain' '<firebase-auth-domain>' --project BrewAndBite.Web
dotnet user-secrets set 'Firebase:ProjectId' '<firebase-project-id>' --project BrewAndBite.Web
dotnet user-secrets set 'Firebase:AppId' '<firebase-app-id>' --project BrewAndBite.Web
dotnet user-secrets set 'Firebase:GoogleEnabled' 'true' --project BrewAndBite.Web
```

Set `GoogleEnabled` only after enabling the provider. Configure Application Default Credentials for the Firebase Admin SDK, using a service account from the same Firebase project with permission to look up Authentication users. When developing with a local key file, keep it outside the repository and set its path before starting the app.

```powershell
$env:GOOGLE_APPLICATION_CREDENTIALS = 'C:\secure\brew-firebase-admin.json'
dotnet run --project BrewAndBite.Web --launch-profile https
```

For a project-specific setup that persists across terminals, store only the path in Web project user secrets and restart the app.

```powershell
dotnet user-secrets set 'Firebase:CredentialsPath' 'C:\secure\brew-firebase-admin.json' --project BrewAndBite.Web
```

Use `/register` to create an account, `/account` to sign in or resend the verification email, and `/forgot-password` for password reset. The browser SDK handles passwords, verification emails, password reset, and optional Google sign-in. Registration submits the Firebase ID token, name, and phone to the application so SQL Server can save a Customer profile linked to the UID. Customers can sign in immediately after registration. The server verifies the Firebase ID token and checks revocation for every role. Admin and Staff also need the Firebase verified-email claim before the app issues an eight-hour HTTPS-only sign-in cookie. The sign-in page shows a resend link if a management account needs verification. SQL controls roles and account access. Lock an application account in Admin → Customers to invalidate its current application session. For Firebase-side account changes, the app verifies revocation when exchanging a new ID token.

See [Firebase email/password sign-in](https://firebase.google.com/docs/auth/web/password-auth), [email verification and password reset](https://firebase.google.com/docs/auth/web/manage-users), and [Firebase Admin ID token verification](https://firebase.google.com/docs/auth/admin/verify-id-tokens).

## Stripe Checkout Test Mode

1. Open a Stripe sandbox and copy a test secret key beginning with `sk_test_` or a test restricted key beginning with `rk_test_` that can read and write Checkout Sessions. If Stripe CLI created your sandbox, use its `secret_key` (prefix `rkcs_test_`) during its validity period. Store the server key in project user secrets. A `pk_test_` key is for browser use, while this app creates Checkout Sessions on the server. Set the public base URL to your HTTPS app origin. The app uses USD and enables online checkout when the test key, signing secret and origin are configured. Under **Checkout → Payment**, Stripe is visible with an availability message until those values are set.
2. Run `stripe login` and approve the login in your browser if the CLI has not been authenticated. If Windows installed it with WinGet and PowerShell cannot find `stripe`, use `$env:LOCALAPPDATA\Microsoft\WinGet\Links\stripe.exe` as the command path. In a second terminal, run the listener below. `--skip-verify` is for the local development certificate.
3. Copy the listener's `whsec_` value into the configured webhook secret. Keep the listener running for local testing. Restart the app after saving the keys, or run the configuration check below first.

```powershell
stripe listen --events checkout.session.completed,checkout.session.expired,checkout.session.async_payment_succeeded,checkout.session.async_payment_failed --forward-to https://localhost:7287/webhooks/stripe --skip-verify
```

```powershell
dotnet user-secrets set 'Stripe:SecretKey' '<stripe_test_secret_key>' --project BrewAndBite.Web
dotnet user-secrets set 'Stripe:WebhookSecret' '<whsec_from_stripe_listen>' --project BrewAndBite.Web
dotnet user-secrets set 'Application:PublicUrl' 'https://localhost:7287' --project BrewAndBite.Web
```

Check the configuration the app reads before testing. The report displays configuration status and the enabled Admin count without printing secrets.

```powershell
dotnet run --project BrewAndBite.Web --launch-profile https -- --check-setup
```

Create a cart and choose online payment. Use Stripe's test card `4242 4242 4242 4242`, a future expiry, and any test CVC. Confirm the listener gets HTTP 200 and the order shows **Paid**. The order page and the Continue or check payment action also look up the stored Checkout Session with Stripe. A matching, paid test session updates the SQL payment even if the local listener missed the event. Keep webhooks configured so payments also update when a customer closes the page. Test cancellation by returning from Stripe and choosing **Cancel checkout** on the order page, then confirm that Stripe expiration releases stock and coupon usage. Stripe retries the signed webhook when the application returns an error. Dashboard-configured webhook endpoints use their own signing secret, separate from the CLI.

See [Stripe testing](https://docs.stripe.com/testing), [Checkout fulfillment](https://docs.stripe.com/checkout/fulfillment), and [Stripe webhooks](https://docs.stripe.com/webhooks).

## Google Maps and location

1. In a Google Cloud project with billing, enable Maps JavaScript API and Geocoding API. Create a browser key restricted to those APIs and to your website referrers. For local HTTPS testing, allow `https://localhost:7287/*`.
2. Create a JavaScript Map ID for Advanced Markers. A demo Map ID is used if you configure a browser key and omit the Map ID.
3. Set the configuration below and restart. Select **Home delivery** in checkout to show the address field, location button, and Google Maps link. Google address search and reverse geocoding use the browser key. The Google Maps link can open a typed address or saved coordinates independently.

```powershell
dotnet user-secrets set 'Maps:BrowserKey' '<referrer-restricted-browser-key>' --project BrewAndBite.Web
dotnet user-secrets set 'Maps:MapId' '<javascript-map-id>' --project BrewAndBite.Web
```

The customer can type an address directly, search the address on the configured map, or ask the browser for permission to use their current location. Move the marker to adjust the delivery point. The checkout displays the reverse-geocoded address so the customer can confirm it when placing the order. **Choose a pin on the map** opens the interactive OpenStreetMap view without a Google key. Click the map, drag the marker, or move the map and use its center as the pin. Enter the street address separately. If Google Maps is unavailable, the OpenStreetMap pin and written address remain usable. Tiles are served by [OpenStreetMap](https://operations.osmfoundation.org/policies/tiles/) when the map is opened. Staff can open the saved location or street address in Google Maps.

See [Google Maps draggable markers](https://developers.google.com/maps/documentation/javascript/advanced-markers/draggable-markers), [geocoding](https://developers.google.com/maps/documentation/javascript/geocoding), and [API key restrictions](https://developers.google.com/maps/api-security-best-practices).
