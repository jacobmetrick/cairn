using Cairn.Server.Data;
using Cairn.Server.Protocol;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace Cairn.Server.Files;

/// <summary>Files as users see them: only their own, and nothing tells them that somebody else has one (design 4.4).</summary>
public sealed class UserFiles(IDbContextFactory<CairnDb> databases, IFileStore store, OneAtATime turns, CairnOptions options, TimeProvider clock)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>Takes in one file. Sending it again only renews its day, even with full storage.</summary>
    public async Task ReceiveAsync(Guid user, FileHash hash, HttpRequest request, CancellationToken cancel)
    {
        using var turn = await turns.UploadAsync(user, cancel);
        request.HttpContext.Features.GetRequiredFeature<IHttpMaxRequestBodySizeFeature>().MaxRequestBodySize = options.Limits.MaxFileBytes;
        await using var db = await databases.CreateDbContextAsync(cancel);
        if (await RenewAsync(db, user, hash, cancel))
        {
            await TakeRestAsync(request, cancel);
            return;
        }

        if (request.ContentLength is not long length) throw CairnError.LengthMissing();
        if (length > options.Limits.MaxFileBytes) throw CairnError.FileTooBig(options.Limits.MaxFileBytes);
        // A first look, to refuse before the bytes are sent. What counts is the one under the lock below.
        await CheckSpaceAsync(db, user, length, cancel);

        using var file = await store.ReceiveAsync(request.Body, cancel);
        if (file.Hash.Text != hash.Text) throw CairnError.WrongHash();

        await using var change = await db.Database.BeginTransactionAsync(cancel);
        // The user's row: two uploads at once can't pass the limit together. Then the file: the clean-up can't remove it meanwhile.
        await db.Database.ExecuteSqlAsync($"select 1 from users where user_id = {user} for update", cancel);
        if (await RenewAsync(db, user, hash, cancel))
        {
            await change.CommitAsync(cancel); // sent twice at once, and the other was faster
            return;
        }
        await CheckSpaceAsync(db, user, file.Size, cancel);
        await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock({hash.LockNumber})", cancel);
        store.Keep(file);
        var now = Now;
        await db.Database.ExecuteSqlAsync($"insert into files (sha256, size_bytes, created_at) values ({hash.Bytes}, {file.Size}, {now}) on conflict do nothing", cancel);
        await db.Database.ExecuteSqlAsync($"insert into user_files (user_id, sha256, sent_at) values ({user}, {hash.Bytes}, {now})", cancel);
        await change.CommitAsync(cancel);
    }

    /// <summary>Reads what is left of an upload whose bytes aren't needed. Hanging up instead would reach the client as a broken connection, not as the answer.
    /// So also for one that is too large, as long as it is not much too large.</summary>
    public async Task TakeRestAsync(HttpRequest request, CancellationToken cancel)
    {
        if (request.ContentLength is not long length || length > 4 * Math.Min(options.Limits.MaxFileBytes, long.MaxValue / 4)) return;
        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } most && most.MaxRequestBodySize < length) most.MaxRequestBodySize = length;
        else if (length > options.Limits.MaxFileBytes) return;
        await request.Body.CopyToAsync(Stream.Null, cancel);
    }

    /// <summary>Null: this user has no such file.</summary>
    public async Task<Stream?> OpenAsync(Guid user, FileHash hash, CancellationToken cancel)
    {
        await using var db = await databases.CreateDbContextAsync(cancel);
        if (!await db.UserFiles.AnyAsync(f => f.UserId == user && f.Sha256 == hash.Bytes, cancel)) return null;
        return store.Open(hash) ?? throw new FileNotFoundException("The database lists a file that is not in the data folder.");
    }

    private async Task<bool> RenewAsync(CairnDb db, Guid user, FileHash hash, CancellationToken cancel)
    {
        var now = Now;
        return await db.UserFiles.Where(f => f.UserId == user && f.Sha256 == hash.Bytes).ExecuteUpdateAsync(s => s.SetProperty(f => f.SentAt, now), cancel) > 0;
    }

    private async Task CheckSpaceAsync(CairnDb db, Guid user, long more, CancellationToken cancel)
    {
        long limit = await db.Users.Where(u => u.UserId == user).Select(u => u.LimitBytes).SingleAsync(cancel) ?? options.Limits.DefaultUserBytes;
        if (await UsedAsync(db, user, cancel) + Math.Max(more, LeastBytes) > limit) throw CairnError.StorageFull();
    }

    /// <summary>What the smallest file takes on the disk. Counted so, a million tiny ones can't fill it unnoticed.</summary>
    public const long LeastBytes = 4096;

    /// <summary>Everything a user stores. A file that others store too counts in full.</summary>
    public static Task<long> UsedAsync(CairnDb db, Guid user, CancellationToken cancel) =>
        db.UserFiles.Where(f => f.UserId == user).Join(db.Files, f => f.Sha256, f => f.Sha256, (_, f) => f.SizeBytes < LeastBytes ? LeastBytes : f.SizeBytes).SumAsync(cancel);
}
