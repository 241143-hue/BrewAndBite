namespace BrewAndBite.Web.Services;

public sealed class FirebaseAuthSettings(IConfiguration config, IWebHostEnvironment environment)
{
    public string? ApiKey => config["Firebase:ApiKey"];
    public string? AuthDomain => config["Firebase:AuthDomain"];
    public string? ProjectId => config["Firebase:ProjectId"];
    public string? AppId => config["Firebase:AppId"];
    internal string? CredentialsPath => config["Firebase:CredentialsPath"]?.Trim();
    private static string? EmulatorHost => Environment.GetEnvironmentVariable("FIREBASE_AUTH_EMULATOR_HOST");
    public string? EmulatorUrl => environment.IsDevelopment()
        && ProjectId?.StartsWith("demo-",StringComparison.Ordinal)==true
        && Uri.TryCreate($"http://{EmulatorHost}",UriKind.Absolute,out var emulator)
        && emulator.IsLoopback && emulator.Port>0 && emulator.AbsolutePath=="/"
        && string.IsNullOrEmpty(emulator.UserInfo+emulator.Query+emulator.Fragment)
            ? emulator.GetLeftPart(UriPartial.Authority) : null;
    public bool Ready => new[]{ApiKey,AuthDomain,ProjectId,AppId}.All(value=>!string.IsNullOrWhiteSpace(value))
        && (string.IsNullOrWhiteSpace(EmulatorHost) || EmulatorUrl is not null);
    public IReadOnlyDictionary<string,object?> BrowserAttributes => new Dictionary<string,object?>
    {
        ["data-api"]=ApiKey, ["data-domain"]=AuthDomain, ["data-project"]=ProjectId,
        ["data-app"]=AppId, ["data-emulator"]=EmulatorUrl
    };

    public bool GoogleEnabled => config.GetValue<bool>("Firebase:GoogleEnabled");
}
