using System.Text.Json;
using System.Text.Json.Nodes;
using Cairn.Mods;
using Godot;

namespace CairnSync;

/// <summary>
/// The way in for Cairn's other mods (Cairn History), which find it by name, as neither mod needs the other (docs/SYNC-DOOR.md). Only types that every mod knows. What it says is in the
/// player's language, and never holds the server's address or a token.
/// <para><b>Released mods call this:</b> keep the names, the types and what they mean. Something new raises <see cref="Version"/>.</para>
/// </summary>
public static class SyncDoor
{
    /// <summary>0: this Cairn Sync does not run on this game.</summary>
    public static int Version => Syncing.Syncer != null ? 1 : 0;

    /// <summary>
    /// The runs that the server has of the profile's user: <c>[{"run":"…","start":1765400000,"seed":"…","copy":true,"starred":false,"note":"","agreed_starred":false,"agreed_note":"","on_server":true,
    /// "tapes":[{"name":"SEED_CHARACTER_IRONCLAD_1_1765400000.cairn","here":true,"computer":"PC","seat":0,"shareable":true}]}]</c>. <c>copy</c>: <see cref="RunFile"/> has the game's run file, as the
    /// game here doesn't. <c>agreed_…</c>: what both sides last said of it (<see cref="RunMarks.Merge"/>). <c>name</c>: the tape's file, where Cairn Playback finds it once it is <c>here</c>.
    /// Null: the profile isn't connected. On any thread.
    /// </summary>
    /// <param name="profile">The game's name of its folder, such as <c>modded/profile1</c>.</param>
    public static string? Runs(string profile) => Of(profile) is { } c && Syncing.Syncer.CopiesOf(c.UserId) is { } copies ? copies.Describe().ToJsonString() : null;

    /// <summary>The game's run file of a run with a <c>copy</c>, as the game wrote it. Null: it isn't there any more. On any thread.</summary>
    public static byte[]? RunFile(string profile, string run) => Of(profile) is { } c ? Syncing.Syncer.CopiesOf(c.UserId)?.RunFile(run) : null;

    /// <summary>Asks the server for what is new, and sends stars and notes that are. Returns at once.</summary>
    public static void Look() => Syncing.Syncer.Look();

    /// <summary>These stars and notes of the server were taken over: <c>[{"run":"…","starred":true,"note":"…"}]</c>. On any thread.</summary>
    public static void Agree(string profile, string taken)
    {
        if (Of(profile) is not { } c || Syncing.Syncer.CopiesOf(c.UserId) is not { } copies) return;
        try
        {
            using var document = JsonDocument.Parse(taken);
            copies.Agree(document.RootElement.EnumerateArray().Select(t => (t.GetProperty("run").GetString()!, new RunMark(t.GetProperty("starred").GetBoolean(), t.GetProperty("note").GetString()!))).ToList());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ModEntry.LogError($"What was agreed on could not be kept: {e.GetType().Name}"); }
    }

    /// <summary>Fetches a run's tapes that aren't <c>here</c>.</summary>
    /// <param name="done">Called on the game's thread with null when they are, else with why not.</param>
    public static void Fetch(string profile, string run, Action<string?> done) =>
        Start(profile, done, async c => await Syncing.Syncer.FetchAsync(c, run, CancellationToken.None).ConfigureAwait(false) is { } problem ? Texts.Get(problem, "") : null, why => why);

    /// <summary>The public link of a tape: the one it has, or a new one.</summary>
    /// <param name="tape">Its <c>name</c>.</param>
    /// <param name="done">Called on the game's thread with the address, or null and why there is none.</param>
    public static void Link(string profile, string run, string tape, Action<string?, string?> done) =>
        Start(profile, r => done(r.Url, r.Problem is { } key ? Texts.Get(key, "") : null), c => Syncing.Syncer.LinkAsync(c, run, tape, Syncer.LinkWish.Make, CancellationToken.None), why => (null, why));

    /// <summary>The public link that a tape has. Makes none.</summary>
    /// <param name="done">Called on the game's thread with the address, with null twice if there is no link, or with null and why it isn't known.</param>
    public static void LinkOf(string profile, string run, string tape, Action<string?, string?> done) =>
        Start(profile, r => done(r.Url, r.Problem is { } key ? Texts.Get(key, "") : null), c => Syncing.Syncer.LinkAsync(c, run, tape, Syncer.LinkWish.See, CancellationToken.None), why => (null, why));

    /// <summary>Withdraws all links to a tape. They stop working at once.</summary>
    /// <param name="done">Called on the game's thread with null when that is done, else with why not.</param>
    public static void EndLinks(string profile, string run, string tape, Action<string?> done) =>
        Start(profile, r => done(r.Problem is { } key ? Texts.Get(key, "") : null), c => Syncing.Syncer.LinkAsync(c, run, tape, Syncer.LinkWish.End, CancellationToken.None), why => (null, why));

    private static event Action? Listeners;

    /// <summary>Calls back on the game's thread when <see cref="Runs"/> says something else than before, a few times a second at the most.</summary>
    public static void Listen(Action changed) => Listeners += changed;
    public static void Unlisten(Action changed) => Listeners -= changed;

    private static int _telling;

    /// <summary>Called on any thread, and for each few files while many arrive.</summary>
    internal static void Tell()
    {
        if (Interlocked.Exchange(ref _telling, 1) != 0) return;
        Callable.From(() => ((SceneTree)Engine.GetMainLoop()).CreateTimer(0.5).Timeout += () =>
        {
            _telling = 0;
            foreach (var listener in Listeners?.GetInvocationList().Cast<Action>() ?? [])
                try { listener(); }
                catch (Exception ex) { ModEntry.LogError($"The door: {ex.GetType().Name}"); }
        }).CallDeferred();
    }

    private static Connection? Of(string profile) => Syncing.Syncer != null && GameProfile.FromFolder(profile) is { } its ? Syncing.Connections.Of(its) : null;

    /// <summary>Does something at the server, not on the game's thread, and answers on it.</summary>
    private static void Start<T>(string profile, Action<T?> done, Func<Connection, Task<T?>> ask, Func<string, T?> no)
    {
        if (Of(profile) is not { } connection || connection.Ended) { done(no(Texts.Get("sync.ended"))); return; }
        _ = Task.Run(async () =>
        {
            T? answer;
            try { answer = await ask(connection).ConfigureAwait(false); }
            catch (Exception ex) { ModEntry.LogError($"The door: {ex.GetType().Name}"); answer = no(Texts.Get("now.failed")); }
            Callable.From(() =>
            {
                try { done(answer); }
                catch (Exception ex) { ModEntry.LogError($"The door: {ex.GetType().Name}"); }
            }).CallDeferred();
        });
    }
}
