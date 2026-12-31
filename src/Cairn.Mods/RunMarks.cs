#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Cairn.Mods
{
    /// <summary>What the player says of a run: a star and a note.</summary>
    public readonly record struct RunMark(bool Star, string Note)
    {
        public static readonly RunMark None = new(false, "");
        public bool IsEmpty => !Star && Note.Length == 0;
    }

    /// <summary>
    /// The stars and notes, which Cairn History keeps in <c>marks.json</c> in its own storage, by the run's start and seed: <c>{"1765400000|SEED":{"star":true,"note":"…"}}</c>. Cairn Sync only
    /// reads them, and keeps them in step with the server. Game-free.
    /// </summary>
    public static class RunMarks
    {
        public const string ModId = "CairnHistory", FileName = "marks.json";
        /// <summary>As many characters as the server takes.</summary>
        public const int LongestNote = 1000;

        public static string KeyOf(long start, string seed) => FormattableString.Invariant($"{start}|{seed}");

        /// <summary>Throws <see cref="JsonException"/> when it isn't such a file.</summary>
        public static Dictionary<string, RunMark> Read(ReadOnlySpan<byte> json)
        {
            var all = new Dictionary<string, RunMark>(StringComparer.Ordinal);
            var reader = new Utf8JsonReader(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip });
            using var document = JsonDocument.ParseValue(ref reader);
            if (document.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException("not an object");
            foreach (var its in document.RootElement.EnumerateObject())
            {
                if (its.Value.ValueKind != JsonValueKind.Object) continue;
                bool star = its.Value.TryGetProperty("star", out var s) && s.ValueKind == JsonValueKind.True;
                string note = its.Value.TryGetProperty("note", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : "";
                all[its.Name] = new RunMark(star, note);
            }
            return all;
        }

        /// <summary>Cairn History's, on any thread. Null: they can't be read now. Without a file <paramref name="there"/> is false.</summary>
        public static Dictionary<string, RunMark>? Read(IModFiles? history, out bool there)
        {
            there = false;
            if (history == null) return null;
            try
            {
                if (history.Read(FileName) is { } bytes) { there = true; return Read(bytes); }
                there = history.Exists(FileName);
                return there ? null : new Dictionary<string, RunMark>();
            }
            catch (Exception e) when (e is JsonException || e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException) { there = true; return null; }
        }

        /// <summary>
        /// What both sides should say, from what each says now and what they last agreed on: whichever changed wins. If both notes changed, nothing of either is lost.
        /// </summary>
        public static RunMark Merge(RunMark here, RunMark agreed, RunMark there) => new(
            here.Star != agreed.Star ? here.Star : there.Star,
            here.Note == there.Note || here.Note == agreed.Note ? there.Note : there.Note == agreed.Note ? here.Note : Both(here.Note, there.Note));

        private static string Both(string one, string other)
        {
            if (one.Contains(other, StringComparison.Ordinal)) return one;
            if (other.Contains(one, StringComparison.Ordinal)) return other;
            string both = one + "\n\n" + other;
            return both.Length <= LongestNote ? both : both[..LongestNote];
        }
    }
}
