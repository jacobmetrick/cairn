using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Cairn.Server.SignIn;

/// <summary>The sign-in provider: the section <c>Cairn:SignIn</c>. Any OpenID Connect provider does, by these settings alone (design 6.2).</summary>
public sealed class SignInOptions
{
    /// <summary>The provider's address, such as <c>https://auth.example.com</c>. Empty: nobody can sign in.</summary>
    public string Provider { get; set; } = "";
    public string ClientId { get; set; } = "cairn";
    public string ClientSecret { get; set; } = "";

    /// <summary>What to ask the provider for, separated by spaces. Keycloak, for one, refuses <c>groups</c> unless the host made it.</summary>
    public string Scopes { get; set; } = "openid profile groups";

    /// <summary>A user is an admin if this claim has this value.</summary>
    public string AdminClaim { get; set; } = "groups";
    public string AdminValue { get; set; } = "cairn-admins";

    /// <summary>Who may use the server: users whose claim has the value. An empty value lets in everyone the provider does.</summary>
    public string UserClaim { get; set; } = "groups";
    public string UserValue { get; set; } = "";

    /// <summary>
    /// The provider's logout page, for "Use another account", if it doesn't announce one itself (Authelia). <c>{return}</c> becomes the address to come back to.
    /// </summary>
    public string LogoutUrl { get; set; } = "";

    [Range(1, 60)] public int MinutesToSignIn { get; set; } = 10;

    public bool IsSetUp => Provider.Length > 0;

    /// <summary>What is wrong with the settings, or null.</summary>
    public string? Problem(CairnOptions server)
    {
        if (!IsSetUp) return null;
        if (ClientId.Length == 0 || ClientSecret.Length == 0) return "Cairn:SignIn needs a ClientId and a ClientSecret.";
        if (!Uri.TryCreate(server.PublicUrl, UriKind.Absolute, out var own) || own.AbsolutePath != "/") return "Cairn:PublicUrl must be the server's address as players see it, such as https://cairn.example.com, without a path.";
        if (!Uri.TryCreate(Provider, UriKind.Absolute, out var provider)) return "Cairn:SignIn:Provider must be the provider's address, such as https://auth.example.com.";
        if (!server.AllowHttp && (own.Scheme != Uri.UriSchemeHttps || provider.Scheme != Uri.UriSchemeHttps)) return "Signing in needs HTTPS, for the server's address and the provider's. Cairn:AllowHttp turns that off, for testing only.";
        if (LogoutUrl.Length > 0)
        {
            string sample = LogoutUrl.Replace("{return}", "https://example.invalid/");
            if (!Uri.TryCreate(sample, UriKind.Absolute, out var logout) || (logout.Scheme != Uri.UriSchemeHttps && !(server.AllowHttp && logout.Scheme == Uri.UriSchemeHttp)))
                return "Cairn:SignIn:LogoutUrl must be an https address, such as https://auth.example.com/logout?rd={return}.";
        }
        return null;
    }
}

/// <summary>Stops the start when the sign-in settings don't fit together, and says why.</summary>
internal sealed class SignInCheck : IValidateOptions<CairnOptions>
{
    public ValidateOptionsResult Validate(string? name, CairnOptions options) => options.SignIn.Problem(options) is { } problem ? ValidateOptionsResult.Fail(problem) : ValidateOptionsResult.Success;
}
