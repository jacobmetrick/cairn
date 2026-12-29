using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Cairn.Server.Tests.Postgres;

/// <summary>
/// A small OpenID Connect provider for tests. Like Authelia, it gives groups only at the user info address, and asked for a new login (<c>prompt=login</c>) it
/// wants the same person again. The browser says who is at the keyboard with the cookie <c>who</c>. Real providers are tested with the whole setup (deploy/test).
/// </summary>
internal sealed class TestProvider : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "test" };
    private readonly ConcurrentDictionary<string, (string User, string Nonce, string Challenge)> _codes = new();
    private readonly ConcurrentDictionary<string, string> _tokens = new();

    public string Address => _app.Urls.Single();
    public Dictionary<string, string[]> Groups { get; } = new() { ["alice"] = ["cairn-admins", "cairn-users"], ["bob"] = ["cairn-users"] };
    public bool AnnouncesSignOut { get; init; } = true;

    private TestProvider()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _app = builder.Build();
        _app.MapGet("/.well-known/openid-configuration", () =>
        {
            var about = new Dictionary<string, object> { ["issuer"] = Address, ["authorization_endpoint"] = Address + "/authorize", ["token_endpoint"] = Address + "/token", ["userinfo_endpoint"] = Address + "/userinfo", ["jwks_uri"] = Address + "/keys" };
            if (AnnouncesSignOut) about["end_session_endpoint"] = Address + "/logout";
            return Results.Json(about);
        });
        _app.MapGet("/keys", () =>
        {
            var p = _key.Rsa.ExportParameters(false);
            return Results.Json(new { keys = new[] { new { kty = "RSA", kid = "test", use = "sig", alg = "RS256", n = Base64UrlEncoder.Encode(p.Modulus), e = Base64UrlEncoder.Encode(p.Exponent) } } });
        });
        _app.MapGet("/authorize", (HttpContext http) =>
        {
            var q = http.Request.Query;
            // Whoever signed in last stays signed in here until they sign out.
            string user = http.Request.Cookies["session"] ?? http.Request.Cookies["who"] ?? "nobody";
            string back = q["redirect_uri"].ToString();
            if (user == "nobody") return Results.Redirect($"{back}?error=access_denied&state={Uri.EscapeDataString(q["state"]!)}");
            http.Response.Cookies.Append("session", user);
            string code = Guid.NewGuid().ToString("N");
            _codes[code] = (user, q["nonce"]!, q["code_challenge"]!);
            return Results.Redirect($"{back}?code={code}&state={Uri.EscapeDataString(q["state"]!)}");
        });
        _app.MapPost("/token", async (HttpContext http) =>
        {
            var form = await http.Request.ReadFormAsync();
            if (!_codes.TryRemove(form["code"].ToString(), out var code) || form["client_secret"] != "secret" || Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"].ToString()))) != code.Challenge) return Results.Json(new { error = "invalid_grant" }, statusCode: 400);
            string access = Guid.NewGuid().ToString("N");
            _tokens[access] = code.User;
            string id = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = Address, Audience = "cairn", Expires = DateTime.UtcNow.AddMinutes(5), SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256), Claims = new Dictionary<string, object> { ["sub"] = "id-" + code.User, ["nonce"] = code.Nonce },
            });
            return Results.Json(new { access_token = access, id_token = id, token_type = "Bearer", expires_in = 300 });
        });
        _app.MapGet("/userinfo", (HttpContext http) => _tokens.TryGetValue(http.Request.Headers.Authorization.ToString().Replace("Bearer ", ""), out string? user)
            ? Results.Json(new { sub = "id-" + user, name = char.ToUpperInvariant(user[0]) + user[1..], groups = Groups[user] }) : Results.StatusCode(401));
        _app.MapGet("/logout", (HttpContext http, string? post_logout_redirect_uri, string? state, string? rd) =>
        {
            http.Response.Cookies.Delete("session");
            return Results.Redirect(rd ?? $"{post_logout_redirect_uri}?state={Uri.EscapeDataString(state ?? "")}");
        });
    }

    public static async Task<TestProvider> StartAsync(bool announcesSignOut = true)
    {
        var provider = new TestProvider { AnnouncesSignOut = announcesSignOut };
        await provider._app.StartAsync();
        return provider;
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}
