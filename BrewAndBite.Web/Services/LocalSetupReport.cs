using BrewAndBite.Web.Repositories;
using Microsoft.Data.SqlClient;

namespace BrewAndBite.Web.Services;

public static class LocalSetupReport
{
    public static async Task WriteAsync(IServiceProvider root,IConfiguration config,IWebHostEnvironment environment,TextWriter output)
    {
        using var scope=root.CreateScope();
        var services=scope.ServiceProvider;
        var stripe=services.GetRequiredService<StripeCheckout>();
        var firebase=services.GetRequiredService<FirebaseAuthSettings>();

        await output.WriteLineAsync($"Environment: {environment.EnvironmentName}");
        await output.WriteLineAsync($"Stripe test checkout: {stripe.ConfigurationProblem ?? "Configuration present. Test a Checkout session and webhook to verify the provider."}");
        await output.WriteLineAsync(string.IsNullOrWhiteSpace(config["Maps:BrowserKey"])
            ? "Google Maps: Maps:BrowserKey is missing. Checkout can use OpenStreetMap for pin placement."
            : "Google Maps: Browser key present. Test the embedded map and address search in checkout.");
        await output.WriteLineAsync(firebase.Ready ? "Firebase web sign-in: Configuration present." : "Firebase web sign-in: Configuration incomplete.");
        var credentialFile=string.IsNullOrWhiteSpace(firebase.CredentialsPath)
            ? Environment.GetEnvironmentVariable("GOOGLE_APPLICATION_CREDENTIALS") : firebase.CredentialsPath;
        var defaultFile=OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"gcloud","application_default_credentials.json")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".config","gcloud","application_default_credentials.json");
        if(firebase.EmulatorUrl is not null)
            await output.WriteLineAsync("Firebase Admin: Local demo emulator configured.");
        else if(!string.IsNullOrWhiteSpace(credentialFile))
            await output.WriteLineAsync(File.Exists(credentialFile) ? "Firebase Admin: Credential file found." : "Firebase Admin: The configured credential file could not be opened.");
        else
            await output.WriteLineAsync(File.Exists(defaultFile)
                ? "Firebase Admin: Local Application Default Credentials file found."
                : "Firebase Admin: No credential file was found locally. Configure Firebase:CredentialsPath in project user secrets or set GOOGLE_APPLICATION_CREDENTIALS.");

        try
        {
            await using var connection=await services.GetRequiredService<SqlStore>().Open();
            var administrators=await connection.Scalar<int>("""
                SELECT COUNT(*) FROM dbo.UserRoles ur JOIN dbo.Roles r ON r.Id=ur.RoleId
                JOIN dbo.Users u ON u.Id=ur.UserId WHERE r.Name='Admin' AND u.Enabled=1
                """);
            await output.WriteLineAsync($"SQL Server: Connected. Enabled Admin accounts: {administrators}.");
        }
        catch(SqlException ex)
        {
            await output.WriteLineAsync($"SQL Server: Database check failed (SQL error {ex.Number}). Check the instance, schema, and credentials.");
        }
        catch(InvalidOperationException)
        {
            await output.WriteLineAsync("SQL Server: Configure ConnectionStrings:Cafe before running the setup check.");
        }
    }
}
