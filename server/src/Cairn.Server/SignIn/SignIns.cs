using System.Buffers.Text;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Cairn.Server.Accounts;
using Cairn.Server.Data;
using Cairn.Server.Protocol;
using Cairn.Server.Runs;
using Cairn.V1;
using Microsoft.EntityFrameworkCore;

namespace Cairn.Server.SignIn;

/// <summary>
/// Sign-ins under way (design 6.1): a client starts one and polls, a person approves it in the browser, the client gets its token once. The poll
/// secret is stored as a hash, and the code for people says nothing by itself: it only finds the page that asks.
/// </summary>
public sealed class SignIns(IDbContextFactory<CairnDb> databases, Tokens tokens, CairnOptions options, TimeProvider clock)
{
    public const int PollSeconds = 2;

    /// <summary>Letters that can't be mistaken for each other or make words (RFC 8628, 6.1): eight of them are 25 billion codes.</summary>
    private const string CodeLetters = "BCDFGHJKLMNPQRSTVWXZ";

    private static readonly Right[] Known = [Right.Runs, Right.Purge, Right.Tokens, Right.Admin, Right.Links];

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private static byte[] Hash(string text) => SHA256.HashData(Encoding.UTF8.GetBytes(text));

    public async Task<StartSignInResponse> StartAsync(StartSignInRequest request, string from, CancellationToken cancel)
    {
        if (!options.SignIn.IsSetUp) throw CairnError.NoSignIn();
        var (client, computer) = (request.Client ?? new V1.Client(), request.Computer ?? new Computer());
        if (client.Name.Length is 0 or > 40 || !client.Name.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')) throw CairnError.BadRequest("The client needs a name of letters, digits and dashes.");
        if (computer.Id.Length is < 8 or > 100 || !computer.Id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')) throw CairnError.BadRequest("The computer needs an ID of 8 to 100 letters and digits.");
        if (request.ProfileKey.Length > 100) throw CairnError.BadRequest("The profile's key is too long.");
        var rights = request.Rights.Distinct().Order().ToArray();
        if (rights.Length == 0 || rights.Except(Known).Any()) throw CairnError.BadRequest("Ask for at least one right, and only for ones this server knows.");
        if (rights.All(r => r == Right.Admin)) throw CairnError.BadRequest("Ask for at least one right besides admin.");

        string secret = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var now = Now;
        await using var db = await databases.CreateDbContextAsync(cancel);
        await db.SignIns.Where(s => s.ExpiresAt < now).ExecuteDeleteAsync(cancel);
        var row = new SignInRow
        {
            PollSecretHash = Hash(secret), UserCode = NewCode(), ClientName = client.Name, ClientVersion = Plain.Text(client.Version, 40), ComputerId = computer.Id,
            ComputerName = Named(computer.Name, "a computer"), ProfileKey = Plain.Text(request.ProfileKey, 100), ProfileLabel = Plain.Text(request.ProfileLabel, 60),
            Rights = rights.Select(r => (short)r).ToArray(), State = (short)SignInState.Pending, StartedFrom = from, CreatedAt = now, ExpiresAt = now.AddMinutes(options.SignIn.MinutesToSignIn),
        };
        db.SignIns.Add(row);
        await db.SaveChangesAsync(cancel);
        string page = options.PublicUrl.TrimEnd('/') + "/connect";
        return new StartSignInResponse
        {
            UserCode = Shown(row.UserCode), SignInUrl = $"{page}?code={Shown(row.UserCode)}", ShortUrl = page, PollSecret = secret, ExpiresInSeconds = options.SignIn.MinutesToSignIn * 60, PollIntervalSeconds = PollSeconds,
        };
    }

    public async Task<PollSignInResponse> PollAsync(string secret, CancellationToken cancel)
    {
        byte[] hash = Hash(secret);
        var now = Now;
        await using var db = await databases.CreateDbContextAsync(cancel);
        var found = await db.SignIns.SingleOrDefaultAsync(s => s.PollSecretHash == hash && s.ExpiresAt > now, cancel);
        if (found == null) return new PollSignInResponse { State = SignInState.Expired };
        if (found.State == (short)SignInState.Pending) return new PollSignInResponse { State = SignInState.Pending };
        // Whoever deletes the row gets the token: two polls at once don't get two.
        // Lock the user's row first so BlockUser / RevokeTokens strictly serializes with token issuance.
        await using var change = await db.Database.BeginTransactionAsync(cancel);
        if (found.State == (short)SignInState.Done && found.UserId is { } user)
            await db.Database.ExecuteSqlAsync($"select 1 from users where user_id = {user} for update", cancel);
        if (await db.SignIns.Where(s => s.PollSecretHash == hash).ExecuteDeleteAsync(cancel) == 0) return new PollSignInResponse { State = SignInState.Expired };
        if (found.State != (short)SignInState.Done || found.UserId is not { } owner)
        {
            await change.CommitAsync(cancel);
            return new PollSignInResponse { State = SignInState.Refused };
        }
        var account = await db.Users.Where(u => u.UserId == owner).Select(u => new { u.DisplayName, u.Blocked }).SingleOrDefaultAsync(cancel);
        if (account == null || account.Blocked)
        {
            await change.CommitAsync(cancel);
            return new PollSignInResponse { State = SignInState.Refused };
        }
        var (token, info) = await tokens.CreateForClientAsync(db, owner, found, cancel);
        await change.CommitAsync(cancel);
        return new PollSignInResponse { State = SignInState.Done, Token = token, TokenInfo = info, User = new User { UserId = owner.ToString(), DisplayName = account.DisplayName } };
    }

    /// <summary>The sign-in a person's code stands for, while it waits for them. Null: wrong, used or too late.</summary>
    public async Task<SignInRow?> FindAsync(string? code, CancellationToken cancel)
    {
        string plain = new((code ?? "").ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());
        if (plain.Length != 8) return null;
        var now = Now;
        await using var db = await databases.CreateDbContextAsync(cancel);
        return await db.SignIns.SingleOrDefaultAsync(s => s.UserCode == plain && s.State == (short)SignInState.Pending && s.ExpiresAt > now, cancel);
    }

    /// <summary>The person pressed Connect. False: they may not use this server, and the client is told so.</summary>
    /// <param name="asAdmin">They also ticked that it may manage the server. Without that it gets its other rights.</param>
    public async Task<bool> ApproveAsync(SignInRow signIn, Person person, bool asAdmin, CancellationToken cancel)
    {
        var now = Now;
        await using var db = await databases.CreateDbContextAsync(cancel);
        await using var change = await db.Database.BeginTransactionAsync(cancel);
        bool allowed = person.MayUse;
        Guid? user = null;
        if (allowed)
        {
            await db.Database.ExecuteSqlAsync($"""
                insert into users (user_id, issuer, subject, display_name, is_admin, blocked, change_counter, created_at, last_sign_in_at)
                values ({Guid.NewGuid()}, {person.Issuer}, {person.Subject}, {person.Name}, {person.IsAdmin}, false, 0, {now}, {now})
                on conflict (issuer, subject) do update set display_name = excluded.display_name, is_admin = excluded.is_admin, last_sign_in_at = excluded.last_sign_in_at
                """, cancel);
            var row = await db.Users.SingleAsync(u => u.Issuer == person.Issuer && u.Subject == person.Subject, cancel);
            allowed = !row.Blocked;
            user = row.UserId;
        }
        short[] rights = signIn.Rights.Where(r => r != (short)Right.Admin || (person.IsAdmin && asAdmin)).ToArray();
        allowed = allowed && rights.Length > 0;
        // Somebody else may have answered at the same moment, or the code may just have expired.
        allowed = await FinishAsync(db, signIn, allowed ? SignInState.Done : SignInState.Refused, allowed ? user : null, rights, now, cancel) > 0 && allowed;
        await change.CommitAsync(cancel);
        return allowed;
    }

    public async Task RefuseAsync(SignInRow signIn, CancellationToken cancel)
    {
        await using var db = await databases.CreateDbContextAsync(cancel);
        await FinishAsync(db, signIn, SignInState.Refused, null, signIn.Rights, Now, cancel);
    }

    private static Task<int> FinishAsync(CairnDb db, SignInRow signIn, SignInState state, Guid? user, short[] rights, DateTime now, CancellationToken cancel) =>
        db.SignIns.Where(s => s.PollSecretHash == signIn.PollSecretHash && s.State == (short)SignInState.Pending && s.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.State, (short)state).SetProperty(r => r.UserId, user).SetProperty(r => r.Rights, rights), cancel);

    private static string NewCode() => RandomNumberGenerator.GetString(CodeLetters, 8);
    public static string Shown(string code) => code[..4] + "-" + code[4..];
    private static string Named(string name, string otherwise) => Plain.Text(name, 60) is { Length: > 0 } plain ? plain : otherwise;
}

/// <summary>Who signed in at the provider, from its claims. Recognised by the provider's address and the permanent ID there, never by a name.</summary>
public sealed record Person(string Issuer, string Subject, string Name, bool IsAdmin, bool MayUse)
{
    public static Person Of(ClaimsPrincipal claims, SignInOptions options)
    {
        bool Has(string claim, string value) => value.Length > 0 && claims.FindAll(claim).Any(c => c.Value == value);
        string? name = new[] { "name", "preferred_username" }.Select(c => Plain.Text(claims.FindFirst(c)?.Value, 60).Trim()).FirstOrDefault(n => n.Length > 0);
        return new Person(claims.FindFirst("iss")?.Value ?? throw new InvalidOperationException("The provider didn't say who it is."),
            claims.FindFirst("sub")?.Value ?? throw new InvalidOperationException("The provider didn't say who signed in."), name ?? "Player",
            Has(options.AdminClaim, options.AdminValue), options.UserValue.Length == 0 || Has(options.UserClaim, options.UserValue) || Has(options.AdminClaim, options.AdminValue));
    }
}
