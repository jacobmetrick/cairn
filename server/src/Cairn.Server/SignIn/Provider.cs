using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace Cairn.Server.SignIn;

/// <summary>
/// The server as a client of the sign-in provider, with ASP.NET Core's own OpenID Connect (code flow with PKCE). What phase 0 found out is in
/// docs/design/server-design/claude-server-phase0-results.md, 0.2.
/// </summary>
internal static class Provider
{
    /// <summary>The browser's cookie while a person connects something. It opens nothing but the page that asks.</summary>
    public const string Web = "web";
    public const string Oidc = "oidc";
    public const string Callback = "/signin-oidc", SignedOutCallback = "/signout-callback-oidc";

    public static void Add(IServiceCollection services)
    {
        services.AddAntiforgery(o => o.Cookie.Name = "cairn-form");
        // The keys for the cookies live as long as the server runs. After a restart people sign in again, and no key lies on the disk.
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        services.AddAuthentication(Web).AddCookie(Web, o =>
        {
            o.Cookie.Name = "cairn-web";
            o.Cookie.Path = "/";
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.ExpireTimeSpan = TimeSpan.FromMinutes(20);
            o.SlidingExpiration = false;
        }).AddOpenIdConnect(Oidc, _ => { });
        services.AddOptions<OpenIdConnectOptions>(Oidc).Configure<CairnOptions>((o, server) =>
        {
            var set = server.SignIn;
            o.SignInScheme = Web;
            // Without a provider the handler is never asked, but it checks its settings with every request.
            o.Authority = set.IsSetUp ? set.Provider : "https://provider.invalid";
            o.ClientId = set.ClientId.Length > 0 ? set.ClientId : "cairn";
            o.ClientSecret = set.ClientSecret;
            o.RequireHttpsMetadata = !server.AllowHttp;
            o.ResponseType = "code";
            o.ResponseMode = "query";
            o.UsePkce = true;
            o.MapInboundClaims = false;
            o.GetClaimsFromUserInfoEndpoint = true;
            o.SaveTokens = true; // the provider's standard sign-out wants its own token back
            o.CallbackPath = Callback;
            o.SignedOutCallbackPath = SignedOutCallback;
            o.Scope.Clear();
            foreach (string scope in set.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries)) o.Scope.Add(scope);
            o.ClaimActions.Remove("iss"); // the handler would drop it, and with the ID it says who somebody is
            foreach (string claim in new[] { set.AdminClaim, set.UserClaim }.Distinct().Where(c => c.Length > 0)) o.ClaimActions.MapJsonKey(claim, claim);
            foreach (string claim in new[] { "name", "preferred_username" }) o.ClaimActions.MapUniqueJsonKey(claim, claim);
            o.CorrelationCookie.SameSite = o.NonceCookie.SameSite = SameSiteMode.Lax;
            o.CorrelationCookie.SecurePolicy = o.NonceCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            o.Events.OnRedirectToIdentityProvider = c =>
            {
                if (c.Properties.Items.TryGetValue("prompt", out string? prompt)) c.ProtocolMessage.Prompt = prompt;
                return Task.CompletedTask;
            };
            o.Events.OnRemoteFailure = c =>
            {
                c.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(Provider)).LogWarning("A sign-in at the provider failed: {Why}", c.Failure?.Message);
                c.HandleResponse();
                return Pages.Failed(c.HttpContext);
            };
        });
    }

    /// <summary>Signs out at the provider, so that somebody else can sign in: asked only for a new login, providers want the same person again.</summary>
    public static async Task<IResult> SignOutAsync(HttpContext http, string back)
    {
        var server = http.RequestServices.GetRequiredService<CairnOptions>();
        var oidc = http.RequestServices.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>().Get(Oidc);
        var after = new AuthenticationProperties { RedirectUri = back };
        var provider = await oidc.ConfigurationManager!.GetConfigurationAsync(http.RequestAborted);
        if (!string.IsNullOrEmpty(provider.EndSessionEndpoint)) return Results.SignOut(after, [Oidc, Web]);
        await http.SignOutAsync(Web);
        if (server.SignIn.LogoutUrl.Length > 0) return Results.Redirect(server.SignIn.LogoutUrl.Replace("{return}", Uri.EscapeDataString(server.PublicUrl.TrimEnd('/') + back)));
        after.Items["prompt"] = "login";
        return Results.Challenge(after, [Oidc]);
    }
}
