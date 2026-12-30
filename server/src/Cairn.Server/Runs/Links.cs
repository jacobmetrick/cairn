using System.Buffers.Text;
using System.Security.Cryptography;
using Cairn.Server.Data;
using Cairn.Server.Files;
using Cairn.Server.Protocol;
using Cairn.V1;
using Google.Protobuf.WellKnownTypes;
using Microsoft.EntityFrameworkCore;

namespace Cairn.Server.Runs;

/// <summary>
/// Public links (design 12.1): an address that anybody can open without signing in, for one tape. Whoever has it sees the tape and nothing else, neither whose it
/// is nor the run's <c>.run</c>, which holds account IDs. Whether a link works is looked up at each request, so withdrawing it works at once.
/// </summary>
public sealed class Links(IDbContextFactory<CairnDb> databases, IFileStore files, CairnOptions options, TimeProvider clock)
{
    /// <summary>The name in <c>GetInfo</c>'s features.</summary>
    public const string Feature = "links";
    public const string Path = "/s";

    /// <summary>Enough for anybody, and lists stay short.</summary>
    internal const int MostPerUser = 1000;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>The host can switch them off. Without the address players see, there is none to give out.</summary>
    public bool On => options.PublicLinks && options.PublicUrl.Length > 0;

    public async Task<Link> CreateAsync(Guid user, string tape, DateTime? expires, CancellationToken cancel)
    {
        if (!On) throw CairnError.NotShareable("This server's host has switched public links off.");
        var now = Now;
        if (expires <= now) throw CairnError.BadRequest("A link can't end in the past.");
        Guid id = Guid.TryParse(tape, out var parsed) ? parsed : Guid.Empty;
        await using var db = await databases.CreateDbContextAsync(cancel);
        await using var change = await db.Database.BeginTransactionAsync(cancel);
        await db.Database.ExecuteSqlAsync($"select 1 from users where user_id = {user} for update", cancel); // so that many calls at once can't pass the limit
        var found = await db.Tapes.Where(t => t.UserId == user && t.TapeId == id)
            .Select(t => new { t.TapeId, t.RunId, t.FileName, t.State, t.WithoutAccountIds, Trash = db.Runs.Any(r => r.RunId == t.RunId && r.TrashedAt != null) }).SingleOrDefaultAsync(cancel)
            ?? throw CairnError.NotFound("There is no such tape.");
        if (found.Trash) throw CairnError.NotShareable("The run is in the trash.");
        if (found.State != (short)TapeState.Read) throw CairnError.NotShareable("The tape is from a newer Recorder than this server knows, so it can't tell whether the tape holds account IDs.");
        if (!found.WithoutAccountIds) throw CairnError.NotShareable("The tape is from an old Recorder and may hold the players' account IDs.");
        if (await db.Links.CountAsync(l => l.UserId == user && (l.ExpiresAt == null || l.ExpiresAt > now), cancel) >= MostPerUser) throw CairnError.NotShareable($"You have {MostPerUser} links already. Withdraw some first.");
        var row = new LinkRow { LinkId = Guid.NewGuid(), UserId = user, TapeId = found.TapeId, Token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16)), CreatedAt = now, ExpiresAt = expires };
        db.Links.Add(row);
        await db.SaveChangesAsync(cancel);
        await change.CommitAsync(cancel);
        return Describe(row, found.RunId, found.FileName);
    }

    /// <summary>Those that haven't ended, newest first. Also the ones that don't work now, as their run is in the trash.</summary>
    public async Task<List<Link>> ListAsync(Guid user, CancellationToken cancel)
    {
        var now = Now;
        await using var db = await databases.CreateDbContextAsync(cancel);
        var rows = await db.Links.Where(l => l.UserId == user && (l.ExpiresAt == null || l.ExpiresAt > now)).OrderByDescending(l => l.CreatedAt).ThenBy(l => l.LinkId)
            .Join(db.Tapes, l => l.TapeId, t => t.TapeId, (l, t) => new { Link = l, t.RunId, t.FileName }).ToListAsync(cancel);
        return rows.ConvertAll(r => Describe(r.Link, r.RunId, r.FileName));
    }

    /// <summary>False: this user has no such link.</summary>
    public async Task<bool> WithdrawAsync(Guid user, string link, CancellationToken cancel)
    {
        if (!Guid.TryParse(link, out var id)) return false;
        await using var db = await databases.CreateDbContextAsync(cancel);
        return await db.Links.Where(l => l.UserId == user && l.LinkId == id).ExecuteDeleteAsync(cancel) > 0;
    }

    /// <summary>The tape behind an address, for anybody. Null: there is no such link, or it doesn't work now. Which of these, nobody is told.</summary>
    public async Task<(Stream Bytes, string FileName)?> OpenAsync(string token, CancellationToken cancel)
    {
        if (!On || token.Length is 0 or > 64) return null;
        var now = Now;
        await using var db = await databases.CreateDbContextAsync(cancel);
        var found = await db.Links.Where(l => l.Token == token && (l.ExpiresAt == null || l.ExpiresAt > now) && db.Users.Any(u => u.UserId == l.UserId && !u.Blocked))
            // As it is now, not as it was when the link was made.
            .Join(db.Tapes.Where(t => t.State == (short)TapeState.Read && t.WithoutAccountIds && db.Runs.Any(r => r.RunId == t.RunId && r.TrashedAt == null)), l => l.TapeId, t => t.TapeId, (l, t) => new { t.Sha256, t.FileName })
            .SingleOrDefaultAsync(cancel);
        return found != null && files.Open(new FileHash(found.Sha256)) is { } bytes ? (bytes, found.FileName) : null;
    }

    /// <summary>The file's name is only for people and for the program that saves it. The token alone decides.</summary>
    private Link Describe(LinkRow row, Guid run, string fileName) => new()
    {
        LinkId = row.LinkId.ToString(), TapeId = row.TapeId.ToString(), RunId = run.ToString(), Url = $"{options.PublicUrl.TrimEnd('/')}{Path}/{row.Token}/{Uri.EscapeDataString(fileName)}",
        CreateTime = Time(row.CreatedAt), ExpireTime = row.ExpiresAt is { } end ? Time(end) : null,
    };

    private static Timestamp Time(DateTime utc) => Timestamp.FromDateTime(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
}
