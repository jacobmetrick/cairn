using Cairn.Server.Data;
using Cairn.Server.Files;
using Cairn.Server.Protocol;
using Cairn.Server.Runs;
using Cairn.V1;
using Google.Protobuf.WellKnownTypes;
using Microsoft.EntityFrameworkCore;

namespace Cairn.Server.Accounts;

/// <summary>What an admin does (design 7). Nothing here shows what a user's runs hold.</summary>
public sealed class Administration(IDbContextFactory<CairnDb> databases, RunStore runs, CleanUp cleanUp, CairnOptions options)
{
    private int Page(int asked) => Math.Clamp(asked <= 0 ? 50 : asked, 1, options.Limits.MaxPageSize);

    /// <summary>These lists are short, so a page token is just how many came before.</summary>
    private static int Before(string token) => token.Length == 0 ? 0 : int.TryParse(token, out int n) && n is >= 0 and <= 10_000_000 ? n : throw CairnError.BadRequest("This page token doesn't belong to this list.");

    public async Task<ListUsersResponse> ListAsync(ListUsersRequest request, CancellationToken cancel)
    {
        int size = Page(request.PageSize), before = Before(request.PageToken);
        await using var db = await databases.CreateDbContextAsync(cancel);
        var users = await Show(db, db.Users.OrderBy(u => u.CreatedAt).ThenBy(u => u.UserId).Skip(before).Take(size + 1)).ToListAsync(cancel);
        return new ListUsersResponse { Users = { users.Take(size).Select(Shown) }, NextPageToken = users.Count > size ? (before + size).ToString() : "" };
    }

    public async Task<AdminUser?> GetAsync(string user, CancellationToken cancel)
    {
        if (!Guid.TryParse(user, out var id)) return null;
        await using var db = await databases.CreateDbContextAsync(cancel);
        return await Show(db, db.Users.Where(u => u.UserId == id)).SingleOrDefaultAsync(cancel) is { } row ? Shown(row) : null;
    }

    public async Task<bool> SetLimitAsync(string user, long? bytes, CancellationToken cancel)
    {
        if (bytes < 0) throw CairnError.BadRequest("A limit can't be negative.");
        await using var db = await databases.CreateDbContextAsync(cancel);
        return Guid.TryParse(user, out var id) && await db.Users.Where(u => u.UserId == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.LimitBytes, bytes), cancel) > 0;
    }

    public async Task<bool> BlockAsync(string user, bool blocked, CancellationToken cancel)
    {
        if (!Guid.TryParse(user, out var id)) return false;
        await using var db = await databases.CreateDbContextAsync(cancel);
        await using var change = await db.Database.BeginTransactionAsync(cancel);
        // Lock the user's row so a concurrent PollSignIn cannot issue a token after tokens are ended.
        await db.Database.ExecuteSqlAsync($"select 1 from users where user_id = {id} for update", cancel);
        if (await db.Users.Where(u => u.UserId == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Blocked, blocked), cancel) == 0) return false;
        if (blocked) await EndAllAsync(db, id, cancel);
        await change.CommitAsync(cancel);
        return true;
    }

    public async Task<int?> RevokeTokensAsync(string user, CancellationToken cancel)
    {
        if (!Guid.TryParse(user, out var id)) return null;
        await using var db = await databases.CreateDbContextAsync(cancel);
        await using var change = await db.Database.BeginTransactionAsync(cancel);
        await db.Database.ExecuteSqlAsync($"select 1 from users where user_id = {id} for update", cancel);
        if (!await db.Users.AnyAsync(u => u.UserId == id, cancel)) return null;
        int ended = await EndAllAsync(db, id, cancel);
        await change.CommitAsync(cancel);
        return ended;
    }

    /// <summary>Sign-ins that were approved but not collected yet too: they would still become tokens.</summary>
    private static async Task<int> EndAllAsync(CairnDb db, Guid user, CancellationToken cancel)
    {
        await db.SignIns.Where(s => s.UserId == user).ExecuteDeleteAsync(cancel);
        return await db.Tokens.Where(t => t.UserId == user).ExecuteDeleteAsync(cancel);
    }

    /// <summary>Removes a user with everything they stored. Their tokens go first, so that nothing new comes in meanwhile.</summary>
    public async Task<bool> RemoveAsync(string user, string confirm, CancellationToken cancel)
    {
        await using var db = await databases.CreateDbContextAsync(cancel);
        if (!Guid.TryParse(user, out var id) || await db.Users.Where(u => u.UserId == id).Select(u => u.DisplayName).SingleOrDefaultAsync(cancel) is not { } name) return false;
        if (name != confirm) throw CairnError.BadRequest("The name doesn't match. Nothing was removed.");
        await db.Users.Where(u => u.UserId == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Blocked, true), cancel);
        await EndAllAsync(db, id, cancel);
        // One by one, as a user would: teammates' clients hear that the seats are gone.
        await runs.PurgeAsync(id, await db.Runs.Where(r => r.UserId == id).Select(r => r.RunId.ToString()).ToListAsync(cancel), cancel);
        var left = await db.UserFiles.Where(f => f.UserId == id).Select(f => f.Sha256).ToListAsync(cancel);
        await db.Users.Where(u => u.UserId == id).ExecuteDeleteAsync(cancel);
        await cleanUp.DeleteUnusedAsync(left, cancel);
        return true;
    }

    public async Task<ListUploadProblemsResponse> ProblemsAsync(ListUploadProblemsRequest request, CancellationToken cancel)
    {
        int size = Page(request.PageSize), before = Before(request.PageToken);
        await using var db = await databases.CreateDbContextAsync(cancel);
        var refused = db.UploadProblems.Select(p => new { p.UserId, p.At, p.Sha256, p.SizeBytes, p.Reason, p.Message });
        var unread = db.Tapes.Where(t => t.State == (short)TapeState.NotReadYet).Select(t => new { t.UserId, At = t.UploadedAt, Sha256 = (byte[]?)t.Sha256, SizeBytes = (long?)db.Files.Where(f => f.Sha256 == t.Sha256).Select(f => f.SizeBytes).Single(), Reason = "ADDED_NOT_READ", Message = "" });
        var found = await refused.Concat(unread).OrderByDescending(p => p.At).ThenBy(p => p.Sha256).Skip(before).Take(size + 1)
            .Join(db.Users, p => p.UserId, u => u.UserId, (p, u) => new { Problem = p, u.DisplayName }).OrderByDescending(p => p.Problem.At).ThenBy(p => p.Problem.Sha256).ToListAsync(cancel);
        return new ListUploadProblemsResponse
        {
            Problems =
            {
                found.Take(size).Select(p => new UploadProblem
                {
                    User = new User { UserId = p.Problem.UserId.ToString(), DisplayName = p.DisplayName }, Time = Time(p.Problem.At), Sha256 = p.Problem.Sha256 == null ? "" : Convert.ToHexStringLower(p.Problem.Sha256),
                    SizeBytes = p.Problem.SizeBytes ?? 0, Reason = p.Problem.Reason, Message = p.Problem.Message,
                }),
            },
            NextPageToken = found.Count > size ? (before + size).ToString() : "",
        };
    }

    private sealed record Row(UserRow User, long Used, long Trash, int Runs, int Tokens);

    private static IQueryable<Row> Show(CairnDb db, IQueryable<UserRow> users) => users.Select(u => new Row(u,
        db.UserFiles.Where(f => f.UserId == u.UserId).Join(db.Files, f => f.Sha256, f => f.Sha256, (_, f) => f.SizeBytes < UserFiles.LeastBytes ? UserFiles.LeastBytes : f.SizeBytes).Sum(),
        db.Tapes.Where(t => t.UserId == u.UserId && db.Runs.Any(r => r.RunId == t.RunId && r.TrashedAt != null)).Join(db.Files, t => t.Sha256, f => f.Sha256, (_, f) => f.SizeBytes < UserFiles.LeastBytes ? UserFiles.LeastBytes : f.SizeBytes).Sum()
        + db.RunFiles.Where(t => t.UserId == u.UserId && db.Runs.Any(r => r.RunId == t.RunId && r.TrashedAt != null)).Join(db.Files, t => t.Sha256, f => f.Sha256, (_, f) => f.SizeBytes < UserFiles.LeastBytes ? UserFiles.LeastBytes : f.SizeBytes).Sum(),
        db.Runs.Count(r => r.UserId == u.UserId), db.Tokens.Count(t => t.UserId == u.UserId)));

    private AdminUser Shown(Row row) => new()
    {
        User = new User { UserId = row.User.UserId.ToString(), DisplayName = row.User.DisplayName },
        Storage = new Storage { UsedBytes = row.Used, TrashBytes = row.Trash, LimitBytes = row.User.LimitBytes ?? options.Limits.DefaultUserBytes },
        OwnLimit = row.User.LimitBytes != null, RunCount = row.Runs, TokenCount = row.Tokens, Blocked = row.User.Blocked, Admin = row.User.IsAdmin,
        CreateTime = Time(row.User.CreatedAt), LastSignInTime = row.User.LastSignInAt is { } last ? Time(last) : null,
    };

    private static Timestamp Time(DateTime utc) => Timestamp.FromDateTime(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
}
