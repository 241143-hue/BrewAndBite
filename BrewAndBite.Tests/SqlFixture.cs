using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using BrewAndBite.Web.Models;
using BrewAndBite.Web.Repositories;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace BrewAndBite.Tests;

public sealed class SqlFactAttribute : FactAttribute
{
    public SqlFactAttribute()
    {
        if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("BREW_TEST_SQL")))
            Skip="Set BREW_TEST_SQL to a test SQL Server connection with CREATE DATABASE permission.";
    }
}

public sealed class BrowserFactAttribute : FactAttribute
{
    public BrowserFactAttribute()
    {
        if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("BREW_TEST_SQL")) ||
           string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("BREW_TEST_BROWSER")))
            Skip="Set BREW_TEST_SQL and BREW_TEST_BROWSER to run browser tests.";
    }
}

public sealed class AuthEmulatorFactAttribute : FactAttribute
{
    public AuthEmulatorFactAttribute()
    {
        if(new[]{"BREW_TEST_SQL","BREW_TEST_BROWSER","FIREBASE_AUTH_EMULATOR_HOST"}
            .Any(key=>string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(key))))
            Skip="Set BREW_TEST_SQL, BREW_TEST_BROWSER, and FIREBASE_AUTH_EMULATOR_HOST to run Firebase browser tests.";
    }
}

public sealed class SqlFixture : IAsyncLifetime
{
    private readonly string name="BrewAndBite_Test_"+Guid.NewGuid().ToString("N");
    private string? master;
    internal const string WebhookSecret="whsec_local_integration_fixture";
    internal string Connection {get;private set;}="";
    public IConfiguration Config {get;private set;}=default!;
    public SqlStore Store=>new(Config);

    public async Task InitializeAsync()
    {
        var source=Environment.GetEnvironmentVariable("BREW_TEST_SQL");
        if(string.IsNullOrWhiteSpace(source)) return;
        var connection=new SqlConnectionStringBuilder(source){InitialCatalog="master"};
        master=connection.ConnectionString;
        connection.InitialCatalog=name;
        Connection=connection.ConnectionString;
        Config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["ConnectionStrings:Cafe"]=Connection,
            ["Stripe:WebhookSecret"]=WebhookSecret
        }).Build();
        await using var sql=new SqlConnection(master);
        await sql.OpenAsync();
        foreach(var file in new[]{"001-schema.sql","002-seed.sql","003-expanded-menu.sql"})
        {
            var path=Path.Combine(AppContext.BaseDirectory,"Database",file);
            var script=(await File.ReadAllTextAsync(path)).Replace("BrewAndBiteDB",name,StringComparison.Ordinal);
            foreach(var batch in Regex.Split(script,@"^GO\s*$",RegexOptions.Multiline|RegexOptions.IgnoreCase))
            {
                if(string.IsNullOrWhiteSpace(batch)) continue;
                await using var command=new SqlCommand(batch,sql);
                await command.ExecuteNonQueryAsync();
            }
        }
    }

    public TestSite Site() => new(Connection);

    public async Task<Account> Account(string role="Customer")
    {
        var uid=Guid.NewGuid().ToString("N");
        var account=await new AccountRepository(Store).SignIn(uid,$"{uid}@example.test",$"Local {role}");
        if(role=="Customer") return account;
        await Provision(uid,role);
        return account with {Role=role};
    }

    public async Task Provision(string uid,string? role)
    {
        await using var sql=new SqlConnection(Connection);
        await sql.OpenAsync();
        await using var cmd=new SqlCommand("EXEC dbo.ProvisionRole @uid,@role",sql);
        cmd.Parameters.AddWithValue("uid",uid);
        cmd.Parameters.Add("role",System.Data.SqlDbType.VarChar,20).Value=(object?)role ?? DBNull.Value;
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        if(master is null) return;
        await using var sql=new SqlConnection(master);
        await sql.OpenAsync();
        await using var command=new SqlCommand($"""
            IF DB_ID('{name}') IS NOT NULL
            BEGIN
                ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE [{name}];
            END
            """,sql);
        await command.ExecuteNonQueryAsync();
    }
}

public sealed class TestSite(string connection,bool FirebaseEmulator=false,bool CheckoutConfigured=false) : WebApplicationFactory<Program>
{
    public const string DemoProject="demo-brew-and-bite";
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_,config)=>config.AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["ConnectionStrings:Cafe"]=connection,
            ["Firebase:ApiKey"]=FirebaseEmulator?"fake-api-key":"",
            ["Firebase:ProjectId"]=FirebaseEmulator?DemoProject:"",
            ["Firebase:AuthDomain"]=FirebaseEmulator?DemoProject+".firebaseapp.com":"",
            ["Firebase:AppId"]=FirebaseEmulator?"1:1:web:brew":"",
            ["Stripe:WebhookSecret"]=SqlFixture.WebhookSecret,
            ["Stripe:SecretKey"]=CheckoutConfigured?"sk_test_ui_only_fixture":"",
            ["Maps:BrowserKey"]=CheckoutConfigured?"fixture-browser-key":""
        }));
    }

    public string Cookie(Account account)
    {
        var options=Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(CookieAuthenticationDefaults.AuthenticationScheme);
        var expires=DateTimeOffset.UtcNow.AddHours(1);
        var identity=new ClaimsIdentity([
            new(ClaimTypes.Name,account.Name),
            new(ClaimTypes.NameIdentifier,account.Id.ToString()),
            new(ClaimTypes.Role,account.Role),
            new("brew:expires",expires.ToUnixTimeSeconds().ToString())
        ],CookieAuthenticationDefaults.AuthenticationScheme);
        return options.TicketDataFormat.Protect(new AuthenticationTicket(new ClaimsPrincipal(identity),
            new AuthenticationProperties{IssuedUtc=DateTimeOffset.UtcNow,ExpiresUtc=expires},CookieAuthenticationDefaults.AuthenticationScheme));
    }

    public HttpClient Client(Account? account=null)
    {
        var client=CreateClient(new WebApplicationFactoryClientOptions{BaseAddress=new Uri("https://localhost"),AllowAutoRedirect=false});
        if(account is not null) client.DefaultRequestHeaders.Add("Cookie","__Host-brew-session="+Cookie(account));
        return client;
    }

    public static X509Certificate2 Certificate()
    {
        using var key=RSA.Create(2048);
        var request=new CertificateRequest("CN=localhost",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        var san=new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection {new Oid("1.3.6.1.5.5.7.3.1")},false));
        using var generated=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddDays(1));
        return X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pkcs12),null);
    }
}
