using System.Globalization;
using CairnPlayback.Core;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;

namespace CairnPlayback;

/// <summary>
/// Unattended check: start the game with <c>--cairn-check PATHS</c> (a <c>.cairn</c> tape or a folder of them, several
/// separated by <c>;</c>), usually with Godot's <c>--headless</c>. From the main menu, each tape is copied into
/// Playback's folder and seeked to each target of <c>--cairn-check-seek=SPEC</c> (floors, <c>last</c> or <c>all</c>,
/// comma-separated; default <c>all</c>, every room checkpoint), back to the main menu between seeks, then the game
/// quits. Results: one line per seek in <c>cairn-playback/checks/check-TIME.txt</c> in the old Playback's layout
/// (<see cref="CheckLine"/>; sts2-envs TESTING.md 8.1 contract 2), and the seek measure in
/// <c>checks/seek-TIME.tsv</c>. Replaying the records after a seek is the next step of design 11.3; until then a check
/// is a seek check.
/// </summary>
internal static class CheckRun
{
    public const string Argument = "--cairn-check";
    public const string SeekArgument = "--cairn-check-seek";

    private static Queue<(string Path, string Target)>? _queue;
    private static string? _output, _measure;
    private static readonly System.Diagnostics.Stopwatch Started = new();
    private static int _total, _clean;
    private static bool _done;

    private static List<string> Args() => OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs()).ToList();

    private static string? RequestedPaths()
    {
        var args = Args();
        int i = args.IndexOf(Argument);
        if (i >= 0 && i + 1 < args.Count) return args[i + 1];
        return args.FirstOrDefault(a => a.StartsWith(Argument + "=", StringComparison.Ordinal))?[(Argument.Length + 1)..];
    }

    private static string SeekSpec() =>
        Args().FirstOrDefault(a => a.StartsWith(SeekArgument + "=", StringComparison.Ordinal))?[(SeekArgument.Length + 1)..].Trim('"')
        ?? SeekTargets.All;

    /// <summary>Called whenever the main menu is ready: starts the check once, then its next seek.</summary>
    public static void OnMainMenu()
    {
        PlaybackStatus.Driving = false;
        if (_done) return;
        if (_queue == null)
        {
            if (RequestedPaths() is not { Length: > 0 } paths) return;
            string dir = WorkDir.Sub("checks");
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            _output = Path.Combine(dir, $"check-{stamp}.txt");
            _measure = Path.Combine(dir, $"seek-{stamp}.tsv");
            string spec = SeekSpec();
            var files = Files(paths).ToList();
            _queue = new Queue<(string, string)>(Targets(files, spec));
            _total = _queue.Count;
            Started.Start();
            Write($"Cairn Playback {ModEntry.BuildLabel} check of {files.Count} tape(s), {_total} seek(s) ({SeekArgument}={spec}) from {paths}; seek by checkpoint, then back to the main menu.");
            Write(CheckLine.Columns);
            File.AppendAllText(_measure, "tape\tfloor\ttarget\tseconds\tresult\trecord\troom\topen_ms\tsave_ms\tsetup_ms\tloadrun_ms\tready_ms" + System.Environment.NewLine);
        }
        // From a fresh frame: the main menu is still being built.
        Callable.From(() => { TaskHelper.RunSafely(NextAsync()); }).CallDeferred();
    }

    /// <summary>Each tape's seeks. <c>all</c> opens the tape (a copy) to list its floors; a floor or <c>last</c> does
    /// not, so the first seek of a launch still opens its tape cold.</summary>
    private static IEnumerable<(string, string)> Targets(List<string> files, string spec)
    {
        foreach (string file in files)
        {
            foreach (string part in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!part.Equals(SeekTargets.All, StringComparison.OrdinalIgnoreCase)) { yield return (file, part); continue; }
                List<int>? floors = null;
                try { floors = PlaybackTape.Open(WorkDir.CopyTape(file)).Floors.ToList(); }
                catch (Exception ex) { Write(CheckLine.Format("refused", "-", null, Path.GetFileName(file), $"the tape could not be read: {ex.Message}", "-")); }
                if (floors != null) foreach (int f in floors) yield return (file, f.ToString(CultureInfo.InvariantCulture));
            }
        }
    }

    private static IEnumerable<string> Files(string paths)
    {
        foreach (string raw in paths.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string path = raw.Trim('"');
            if (Directory.Exists(path))
                foreach (string f in Directory.EnumerateFiles(path, "*.cairn").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                    yield return f;
            else if (File.Exists(path)) yield return path;
            else Write(CheckLine.Format("missing", "-", null, path, "no such file or folder", "-"));
        }
    }

    private static async Task NextAsync()
    {
        if (_queue == null) return;
        if (_queue.Count == 0)
        {
            Write($"Done: {_clean} of {_total} seek(s) clean, in {Started.Elapsed.TotalSeconds:0.0} s.");
            _queue = null;
            _done = true;
            ((SceneTree)Engine.GetMainLoop()).Quit();
            return;
        }
        var (file, target) = _queue.Dequeue();
        string name = Path.GetFileName(file);
        double waited = await MenuSettle.WaitOnceAsync();
        if (waited > 0.05) ModEntry.Log($"check: settled {waited:0.0} s at the main menu before the first seek ({MenuSettle.Argument})");
        SeekResult r;
        try
        {
            string copy = WorkDir.CopyTape(file);
            r = await Seek.RunAsync(copy, target, ModEntry.Log);
        }
        catch (Exception ex)
        {
            r = new SeekResult { Result = "refused", Detail = ex.Message };
            ModEntry.LogError(ex.ToString());
        }
        if (r.Result == "clean") _clean++;
        string label = r.Floor > 0 ? CheckLine.SeekLabel(name, r.Floor) : $"{name} at {target}";
        Write(CheckLine.Format(r.Result, "-", r.Result == "refused" ? null : r.Seconds, label, r.Detail, "-"));
        Measure(file, target, r);
        if (MegaCrit.Sts2.Core.Runs.RunManager.Instance.DebugOnlyGetState() != null)
        {
            // The next seek starts from the main menu, which calls OnMainMenu again.
            Callable.From(() => { TaskHelper.RunSafely(NGame.Instance!.ReturnToMainMenu()); }).CallDeferred();
            return;
        }
        PlaybackStatus.Driving = false;
        await NextAsync();
    }

    private static void Measure(string file, string target, SeekResult r)
    {
        if (_measure == null) return;
        string F(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);
        string line = string.Join("\t", Path.GetFileNameWithoutExtension(file), r.Floor, target, r.Seconds.ToString("0.000", CultureInfo.InvariantCulture),
            r.Result, r.Record, r.Room, F(r.OpenMs), F(r.ReadSaveMs), F(r.SetUpMs), F(r.LoadRunMs), F(r.ReadyMs));
        try { File.AppendAllText(_measure, line + System.Environment.NewLine); }
        catch (IOException) { }
    }

    private static void Write(string line)
    {
        ModEntry.Log("check: " + line);
        if (_output == null) return;
        try { File.AppendAllText(_output, line + System.Environment.NewLine); }
        catch (IOException) { }
    }
}

/// <summary>The main menu is ready: an unattended check goes on from here.</summary>
[HarmonyPatch(typeof(NMainMenu), nameof(NMainMenu._Ready))]
internal static class MainMenuReady
{
    [HarmonyPostfix]
    public static void Postfix() => CheckRun.OnMainMenu();
}
