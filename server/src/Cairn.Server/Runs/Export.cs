using System.IO.Compression;
using System.Text;
using Cairn.Server.Data;
using Cairn.Server.Files;
using Cairn.V1;
using Google.Protobuf;
using Microsoft.EntityFrameworkCore;

namespace Cairn.Server.Runs;

/// <summary>Everything a user stores, as one zip: their files under the names they had, the trash included, and <c>runs.json</c>, which says what is what.</summary>
public sealed class Export(IDbContextFactory<CairnDb> databases, RunReader reader, IFileStore files)
{
    private static readonly JsonFormatter Json = new(JsonFormatter.Settings.Default.WithIndentation());

    public async Task WriteAsync(Guid user, Stream output, CancellationToken cancel)
    {
        // The list first, so that the zip is whole even if runs change while it is written: a file that is gone by then is left out.
        var all = new List<Run>();
        for (long after = 0; ;)
        {
            var part = await reader.ChangesAsync(user, after, int.MaxValue, cancel);
            all.AddRange(part.Changes.Where(c => c.WhatCase == Change.WhatOneofCase.Run).Select(c => c.Run));
            after = part.NextAfter;
            if (!part.More) break;
        }
        await using var zip = await ZipArchive.CreateAsync(output, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8, cancel);
        var list = new StringBuilder("[\n");
        foreach (var run in all) list.Append(list.Length > 2 ? ",\n" : "").Append(Json.Format(run));
        await using (var entry = await zip.CreateEntry("runs.json").OpenAsync(cancel)) await entry.WriteAsync(Encoding.UTF8.GetBytes(list.Append("\n]\n").ToString()), cancel);

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var run in all.OrderBy(r => r.Facts?.StartTime))
        {
            string folder = run.TrashTime != null ? "trash/" : "";
            foreach (var tape in run.Tapes) await AddAsync(folder + "tapes/", tape.FileName, tape.File.Sha256);
            if (run.RunFile != null) await AddAsync(folder + "history/", run.RunFile.FileName, run.RunFile.File.Sha256);
        }

        async Task AddAsync(string folder, string name, string sha256)
        {
            if (!FileHash.TryParse(sha256, out var hash)) return;
            await using var bytes = files.Open(hash);
            if (bytes == null) return;
            // Two computers can have used one name.
            string unique = folder + name;
            for (int i = 2; !names.Add(unique); i++) unique = $"{folder}{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}";
            // Tapes are compressed already.
            await using var entry = await zip.CreateEntry(unique, name.EndsWith(".run", StringComparison.Ordinal) ? CompressionLevel.Fastest : CompressionLevel.NoCompression).OpenAsync(cancel);
            await bytes.CopyToAsync(entry, cancel);
        }
    }

    /// <summary>For the host's command: a user by their ID, or by a name only one has.</summary>
    public async Task<Guid?> FindUserAsync(string text, CancellationToken cancel)
    {
        await using var db = await databases.CreateDbContextAsync(cancel);
        if (Guid.TryParse(text, out var id)) return await db.Users.AnyAsync(u => u.UserId == id, cancel) ? id : null;
        var found = await db.Users.Where(u => u.DisplayName == text).Select(u => u.UserId).Take(2).ToListAsync(cancel);
        return found.Count == 1 ? found[0] : null;
    }
}
