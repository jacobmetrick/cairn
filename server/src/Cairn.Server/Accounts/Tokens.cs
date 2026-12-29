using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Cairn.Server.Data;
using Cairn.V1;
using Google.Protobuf.WellKnownTypes;
using Microsoft.EntityFrameworkCore;

namespace Cairn.Server.Accounts;

/// <summary>Makes and checks tokens (design 6.3). They are random, and only their hash is stored: a copy of the database opens nothing.</summary>
public sealed class Tokens(IDbContextFactory<CairnDb> databases, TimeProvider clock)
{
    public const string Prefix = "cairn_";
    public static readonly TimeSpan IdleLife = TimeSpan.FromDays(90);
    /// <summary>Admin rights are asked for anew each day, so that somebody who is no admin any more at the provider isn't one here for long.</summary>
    public static readonly TimeSpan AdminLife = TimeSpan.FromDays(1);

    /// <summary>The last use is written at most this often, so that reading runs doesn't write each time.</summary>
    private static readonly TimeSpan UseStep = TimeSpan.FromHours(1);

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    private static string NewToken() => Prefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>The caller a token stands for, or null: unknown, revoked, ended, or its user is blocked.</summary>
    public async Task<Caller?> FindAsync(string token, CancellationToken cancel)
    {
        if (!token.StartsWith(Prefix, StringComparison.Ordinal) || token.Length > 100) return null;
        byte[] hash = Hash(token);
        var now = Now;
        await using var db = await databases.CreateDbContextAsync(cancel);
        var found = await db.Tokens.Where(t => t.TokenHash == hash && t.ExpiresAt > now && !t.User!.Blocked)
            .Select(t => new { t.TokenId, t.UserId, t.ComputerId, t.Rights, AdminUntil = t.User!.IsAdmin ? t.AdminUntil : null, t.LastUsedAt }).SingleOrDefaultAsync(cancel);
        if (found == null) return null;
        if (now - found.LastUsedAt >= UseStep)
            await db.Tokens.Where(t => t.TokenId == found.TokenId).ExecuteUpdateAsync(s => s.SetProperty(t => t.LastUsedAt, now).SetProperty(t => t.ExpiresAt, now + IdleLife), cancel);
        return new Caller(found.UserId, found.TokenId, found.ComputerId, Rights(found.Rights, found.AdminUntil, now).ToHashSet());
    }

    /// <summary>A token's rights now: the admin right ends by itself, the others stay.</summary>
    private static IEnumerable<Right> Rights(short[] rights, DateTime? adminUntil, DateTime now) =>
        rights.Select(r => (Right)r).Where(r => r != Right.Admin || adminUntil > now);

    /// <summary>A personal token, for scripts. The caller has checked that the user may give these rights.</summary>
    public async Task<(string Token, TokenInfo Info)> CreatePersonalAsync(Guid user, string name, IEnumerable<Right> rights, CancellationToken cancel)
    {
        string token = NewToken();
        var now = Now;
        var row = new TokenRow
        {
            TokenId = Guid.NewGuid(), UserId = user, TokenHash = Hash(token), PersonalName = name,
            Rights = rights.Distinct().Order().Select(r => (short)r).ToArray(), CreatedAt = now, LastUsedAt = now, ExpiresAt = now + IdleLife,
        };
        await using var db = await databases.CreateDbContextAsync(cancel);
        db.Tokens.Add(row);
        await db.SaveChangesAsync(cancel);
        return (token, Describe(row, now));
    }

    /// <summary>The token of an approved sign-in. It takes the place of an older one of the same program, computer and profile.</summary>
    public async Task<(string Token, TokenInfo Info)> CreateForClientAsync(CairnDb db, Guid user, SignInRow signIn, CancellationToken cancel)
    {
        string token = NewToken();
        var now = Now;
        await db.Database.ExecuteSqlAsync($"insert into computers (user_id, computer_id, name) values ({user}, {signIn.ComputerId}, {signIn.ComputerName}) on conflict (user_id, computer_id) do update set name = excluded.name", cancel);
        await db.Tokens.Where(t => t.UserId == user && t.ComputerId == signIn.ComputerId && t.ClientName == signIn.ClientName && t.ProfileKey == signIn.ProfileKey).ExecuteDeleteAsync(cancel);
        var row = new TokenRow
        {
            TokenId = Guid.NewGuid(), UserId = user, TokenHash = Hash(token), ClientName = signIn.ClientName, ClientVersion = signIn.ClientVersion, ComputerId = signIn.ComputerId, ProfileKey = signIn.ProfileKey, ProfileLabel = signIn.ProfileLabel,
            Rights = signIn.Rights, AdminUntil = signIn.Rights.Contains((short)Right.Admin) ? now + AdminLife : null, CreatedAt = now, LastUsedAt = now, ExpiresAt = now + IdleLife,
        };
        db.Tokens.Add(row);
        await db.SaveChangesAsync(cancel);
        row.Computer = new ComputerRow { UserId = user, ComputerId = signIn.ComputerId, Name = signIn.ComputerName };
        return (token, Describe(row, now));
    }

    public async Task<IReadOnlyList<TokenInfo>> ListAsync(Guid user, CancellationToken cancel)
    {
        var now = Now;
        await using var db = await databases.CreateDbContextAsync(cancel);
        var rows = await db.Tokens.Include(t => t.Computer).Where(t => t.UserId == user && t.ExpiresAt > now).OrderByDescending(t => t.CreatedAt).ThenBy(t => t.TokenId).ToListAsync(cancel);
        return rows.ConvertAll(r => Describe(r, now));
    }

    public async Task<TokenInfo?> GetAsync(Guid user, Guid token, CancellationToken cancel)
    {
        await using var db = await databases.CreateDbContextAsync(cancel);
        return await db.Tokens.Include(t => t.Computer).SingleOrDefaultAsync(t => t.UserId == user && t.TokenId == token, cancel) is { } row ? Describe(row, Now) : null;
    }

    /// <summary>False: this user has no such token.</summary>
    public async Task<bool> RevokeAsync(Guid user, Guid token, CancellationToken cancel)
    {
        await using var db = await databases.CreateDbContextAsync(cancel);
        return await db.Tokens.Where(t => t.UserId == user && t.TokenId == token).ExecuteDeleteAsync(cancel) > 0;
    }

    private static TokenInfo Describe(TokenRow row, DateTime now)
    {
        var info = new TokenInfo
        {
            TokenId = row.TokenId.ToString(), Name = row.PersonalName ?? "", ProfileLabel = row.ProfileLabel ?? "",
            CreateTime = Time(row.CreatedAt), LastUsedTime = Time(row.LastUsedAt), ExpireTime = Time(row.ExpiresAt),
            Rights = { Rights(row.Rights, row.AdminUntil, now) },
        };
        if (row.ClientName != null) info.Client = new V1.Client { Name = row.ClientName, Version = row.ClientVersion ?? "" };
        if (row.Computer != null) info.Computer = new Computer { Id = row.Computer.ComputerId, Name = row.Computer.Name };
        if (row.AdminUntil > now) info.AdminUntilTime = Time(row.AdminUntil.Value);
        return info;
    }

    private static Timestamp Time(DateTime utc) => Timestamp.FromDateTime(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
}
