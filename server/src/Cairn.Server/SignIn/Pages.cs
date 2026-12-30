using System.Security.Cryptography;
using System.Text.Encodings.Web;
using Cairn.Server.Protocol;
using Cairn.V1;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Cairn.Server.Data;

namespace Cairn.Server.SignIn;

/// <summary>The server's only web pages: "Connect this computer?", and what came of it. No scripts, and nothing from elsewhere.</summary>
internal static class Pages
{
    private const string Path = "/connect";

    public static void Map(WebApplication app)
    {
        app.MapGet(Path, AskAsync).AddEndpointFilter(ShowErrorsAsync);
        app.MapPost(Path, AnswerAsync).AddEndpointFilter(ShowErrorsAsync);
    }

    /// <summary>A person sees a page, not a blank screen, whatever goes wrong, and the log says what it was.</summary>
    private static async ValueTask<object?> ShowErrorsAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        try { return await next(context); }
        catch (Exception e) when (!http.RequestAborted.IsCancellationRequested)
        {
            http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(Pages)).LogError(e, "The sign-in page failed");
            return Page(http, 500, "Something went wrong", "<p>Please try again in a moment. If it stays like this, tell the server's host: its log says more.</p>");
        }
    }

    private static async Task<IResult> AskAsync(HttpContext http, SignIns signIns, CairnOptions options, RequestLimits limits, IAntiforgery forgery, string? code)
    {
        if (!options.SignIn.IsSetUp) return Page(http, 404, "Sign-in is not set up", "<p>This server has no sign-in provider yet. Its host can add one.</p>");
        if (!limits.Allow(http, "connect")) return TooMany(http);
        // The code stays in the address while the person signs in, so that they come back to the same question.
        var signedIn = await http.AuthenticateAsync(Provider.Web);
        if (!signedIn.Succeeded) return Results.Challenge(new AuthenticationProperties { RedirectUri = code == null ? Path : $"{Path}?code={Uri.EscapeDataString(code)}" }, [Provider.Oidc]);
        var person = Person.Of(signedIn.Principal, options.SignIn);
        if (string.IsNullOrWhiteSpace(code)) return EnterCode(http, person, null);
        if (await signIns.FindAsync(code, http.RequestAborted) is not { } signIn) return EnterCode(http, person, "This code is not valid, or not any more. Start again in the game or the tool, or check for a typing mistake.");
        return Question(http, forgery, person, signIn);
    }

    private static async Task<IResult> AnswerAsync(HttpContext http, SignIns signIns, CairnOptions options, RequestLimits limits, IAntiforgery forgery)
    {
        if (!options.SignIn.IsSetUp) return Results.NotFound();
        if (!limits.Allow(http, "connect")) return TooMany(http);
        var signedIn = await http.AuthenticateAsync(Provider.Web);
        if (signedIn.Succeeded) http.User = signedIn.Principal; // the form's own secret is tied to the person
        if (!signedIn.Succeeded || !await forgery.IsRequestValidAsync(http)) return Page(http, 400, "Please try again", "<p>The page was open for too long. Go back to the game or the tool and start again.</p>");
        var form = await http.Request.ReadFormAsync(http.RequestAborted);
        string code = form["code"].ToString();
        var person = Person.Of(signedIn.Principal, options.SignIn);
        if (form["do"] == "other")
        {
            string clean = new(code.Where(c => char.IsAsciiLetterOrDigit(c) || c == '-').Take(16).ToArray());
            return await Provider.SignOutAsync(http, clean.Length == 0 ? Path : $"{Path}?code={Uri.EscapeDataString(clean)}");
        }
        if (await signIns.FindAsync(code, http.RequestAborted) is not { } signIn) return EnterCode(http, person, "This code is not valid any more. Start again in the game or the tool.");
        if (form["do"] != "connect")
        {
            await signIns.RefuseAsync(signIn, http.RequestAborted);
            return Page(http, 200, "Cancelled", "<p>Nothing was connected. You can close this page.</p>");
        }
        return await signIns.ApproveAsync(signIn, person, form["admin"] == "yes", http.RequestAborted)
            ? Page(http, 200, "Connected", $"<p>{Text(What(signIn))} on {Text(signIn.ComputerName)} is connected as <b>{Text(person.Name)}</b>. You can close this page and go back.</p>")
            : Page(http, 403, "Not allowed", $"<p>You are signed in as <b>{Text(person.Name)}</b>, who may not use this server, or not with these rights, or the code was just used. Its host can change the first two.</p>");
    }

    private static IResult Question(HttpContext http, IAntiforgery forgery, Person person, SignInRow signIn)
    {
        var secret = forgery.GetAndStoreTokens(http);
        string rights = string.Concat(signIn.Rights.Select(r => (Right)r).Where(r => r != Right.Admin).Select(r => $"<li>{Text(Says(r))}</li>"));
        string profile = signIn.ProfileLabel.Length > 0 ? $"<tr><th>Profile</th><td>{Text(signIn.ProfileLabel)}</td></tr>" : "";
        // A link somebody sent was started where they are.
        string elsewhere = signIn.StartedFrom == RequestLimits.Who(http) ? "" : "<p class=\"problem\" id=\"elsewhere\"><b>This was started from another internet address than yours.</b> That is normal if you opened this page on another device, such as a phone. If you didn't start it, cancel.</p>";
        string admin = person.IsAdmin && signIn.Rights.Contains((short)Right.Admin)
            ? "<p class=\"problem\"><label><input type=\"checkbox\" name=\"admin\" value=\"yes\" id=\"admin\"> <b>Also let it manage this whole server and its users, for one day.</b></label> Tick this only if you started <code>cairn-cli login --admin</code> just now.</p>" : "";
        return Page(http, 200, "Connect this computer?", $"""
            {elsewhere}
            <table>
            <tr><th>Program</th><td>{Text(What(signIn))} {Text(signIn.ClientVersion)}</td></tr>
            <tr><th>Computer</th><td>calls itself “{Text(signIn.ComputerName)}”</td></tr>
            {profile}
            <tr><th>You are</th><td><b id="who">{Text(person.Name)}</b></td></tr>
            </table>
            <p>It will be able to:</p><ul>{rights}</ul>
            <p class="code" id="code">{Text(SignIns.Shown(signIn.UserCode))}</p>
            <p><b>Connect only if you just started this yourself</b> and see the same code there. Did somebody send you this link? Then cancel.</p>
            <form method="post" action="{Path}">
            <input type="hidden" name="code" value="{Text(signIn.UserCode)}"><input type="hidden" name="{Text(secret.FormFieldName)}" value="{Text(secret.RequestToken!)}">
            {admin}
            <button name="do" value="connect" id="connect" class="main">Connect</button> <button name="do" value="cancel" id="cancel">Cancel</button>
            <p><button name="do" value="other" id="other" class="link">Use another account</button><br><small>This signs you out at your sign-in provider, so also on other sites that use it.</small></p>
            </form>
            """);
    }

    private static IResult EnterCode(HttpContext http, Person person, string? problem) => Page(http, problem == null ? 200 : 404, "Connect a computer", $"""
        {(problem == null ? "" : $"<p class=\"problem\" id=\"problem\">{Text(problem)}</p>")}
        <p>You are signed in as <b id="who">{Text(person.Name)}</b>. Type the code that the game or the tool shows:</p>
        <form method="get" action="{Path}"><input name="code" id="enter" autocomplete="off" autocapitalize="characters" spellcheck="false" maxlength="20" size="12" required autofocus aria-label="Code"> <button class="main" id="next">Next</button></form>
        """);

    private static IResult TooMany(HttpContext http)
    {
        http.Response.Headers.RetryAfter = RequestLimits.Seconds.ToString();
        return Page(http, 429, "Too many tries", "<p>Wait a minute, then try again.</p>");
    }

    /// <summary>The provider sent the person back with an error.</summary>
    public static Task Failed(HttpContext http) => Page(http, 400, "Signing in didn't work", "<p>The sign-in provider refused, or it took too long. Go back to the game or the tool and start again.</p>").ExecuteAsync(http);

    private static string What(SignInRow signIn) => signIn.ClientName switch { "cairn-sync" => "Cairn Sync", _ => signIn.ClientName };

    private static string Says(Right right) => right switch
    {
        Right.Runs => "read and upload your runs, and put them in the trash",
        Right.Purge => "delete your runs for good",
        Right.Tokens => "connect and disconnect your computers and programs",
        Right.Links => "make public links to your tapes, which anybody can open, and withdraw them",
        _ => right.ToString(),
    };

    private static string Text(string text) => HtmlEncoder.Default.Encode(text);

    private const string Style = """
        :root{color-scheme:light dark}body{font:1rem/1.5 system-ui,sans-serif;max-width:32rem;margin:3rem auto;padding:0 1rem}h1{font-size:1.5rem}th{text-align:left;padding-right:1.5rem;font-weight:normal;opacity:.75;vertical-align:top}
        .code{font:bold 2rem ui-monospace,monospace;letter-spacing:.1em;margin:.5rem 0}.problem{border-left:4px solid #c33;padding-left:.75rem}input[type=checkbox]{padding:0}button,input{font:inherit;padding:.5rem 1rem}.main{font-weight:bold}.link{background:none;border:0;padding:0;text-decoration:underline;cursor:pointer}
        """;

    private static IResult Page(HttpContext http, int status, string title, string body)
    {
        string nonce = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var headers = http.Response.Headers;
        headers.CacheControl = "no-store";
        // No page of another site can show this one in a frame and trick somebody into pressing Connect.
        headers.ContentSecurityPolicy = $"default-src 'none'; style-src 'nonce-{nonce}'; frame-ancestors 'none'; base-uri 'none'";
        headers.XFrameOptions = "DENY";
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "no-referrer"; // the address holds the code
        string server = Text(http.RequestServices.GetRequiredService<CairnOptions>().DisplayName);
        return Results.Content($"<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><title>{Text(title)} · {server}</title><style nonce=\"{nonce}\">{Style}</style></head><body><h1>{Text(title)}</h1>{body}<hr><small>{server}</small></body></html>", "text/html; charset=utf-8", null, status);
    }
}
