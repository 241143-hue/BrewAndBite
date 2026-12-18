using BrewAndBite.Web.Models;
using BrewAndBite.Web.Repositories;
using FirebaseAdmin;
using FirebaseAdmin.Auth;
using Google.Apis.Auth.OAuth2;

namespace BrewAndBite.Web.Services;

public sealed class FirebaseSession(FirebaseAuthSettings settings,AccountRepository accounts,ILogger<FirebaseSession> logger)
{
    private static readonly SemaphoreSlim Initialization=new(1,1);

    public async Task Register(string token,string? name,string? phone)
    {
        var fullName=CafeRules.Required(name,100,"your full name");
        var contact=CafeRules.Phone(phone,true);
        var (identity,email,verified)=await Verify(token);
        if(verified) throw new CafeException("This account is already verified. Sign in to continue.");
        await accounts.Register(identity.Uid,email,fullName,contact);
    }

    public async Task<Account> Exchange(string token)
    {
        var (identity,email,verified)=await Verify(token);
        var name=identity.Claims.TryGetValue("name",out var value) && value is string display && !string.IsNullOrWhiteSpace(display)
            ? display.Trim() : email.Split('@')[0];
        var account=await accounts.SignIn(identity.Uid,email,name[..Math.Min(name.Length,100)]);
        if(!verified && account.Role is ("Admin" or "Staff"))
            throw new PrivilegedEmailVerificationRequiredException();
        return account;
    }

    private async Task<(FirebaseToken Identity,string Email,bool Verified)> Verify(string token)
    {
        if(!settings.Ready) throw new CafeException("Account services are unavailable. Please try again later.");
        FirebaseApp app;
        try
        {
            app=await GetApp();
        }
        catch(Exception ex) when(ex is InvalidOperationException or IOException or UnauthorizedAccessException or
            FormatException or System.Security.Cryptography.CryptographicException or Newtonsoft.Json.JsonException)
        {
            logger.LogError(ex,"Firebase Admin initialization failed.");
            throw new CafeException("The server could not load its Firebase sign-in credentials. Please contact the site administrator.");
        }
        FirebaseToken identity;
        try
        {
            identity=await FirebaseAuth.GetAuth(app).VerifyIdTokenAsync(token,checkRevoked:true);
        }
        catch(FirebaseAuthException ex)
        {
            logger.LogDebug("Firebase ID token verification failed with {Code}.",ex.AuthErrorCode);
            throw new CafeException("Your sign-in expired or could not be verified. Sign in again.");
        }
        if(!identity.Claims.TryGetValue("email",out var raw) || raw is not string email || email.Length is 0 or >320)
            throw new CafeException("Your Firebase account needs a valid email address.");
        var verified=identity.Claims.TryGetValue("email_verified",out var value) && value is true;
        return (identity,email,verified);
    }

    private async Task<FirebaseApp> GetApp()
    {
        await Initialization.WaitAsync();
        try
        {
            if(FirebaseApp.DefaultInstance is { } existing) return existing;
            GoogleCredential credential;
            if(settings.EmulatorUrl is not null)
            {
                credential=GoogleCredential.FromAccessToken("owner");
            }
            else if(settings.CredentialsPath is { Length:>0 } path)
            {
                await using var file=File.OpenRead(path);
                var serviceAccount=ServiceAccountCredential.FromServiceAccountData(file);
                if(!string.Equals(serviceAccount.ProjectId,settings.ProjectId,StringComparison.Ordinal))
                    throw new InvalidOperationException("The Firebase service account must match Firebase:ProjectId.");
                credential=GoogleCredential.FromServiceAccountCredential(serviceAccount);
            }
            else
            {
                credential=await GoogleCredential.GetApplicationDefaultAsync();
            }

            return FirebaseApp.Create(new AppOptions { Credential=credential, ProjectId=settings.ProjectId });
        }
        finally
        {
            Initialization.Release();
        }
    }
}

public sealed class PrivilegedEmailVerificationRequiredException()
    : Exception("Verify your email before signing in as Admin or Staff.");
