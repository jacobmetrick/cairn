using System.Text.Json;
using Cairn.V1;

namespace Cairn.Server.Runs;

/// <summary>Reads the game's <c>.run</c> file as an upload (<see cref="RunSummary"/>). Player IDs in it are never kept or shown.</summary>
public static class RunFileInspector
{
    public static Inspected Inspect(byte[] file)
    {
        try
        {
            using var document = JsonDocument.Parse(file, new JsonDocumentOptions { MaxDepth = 64 });
            if (document.RootElement.ValueKind != JsonValueKind.Object) return new Inspected.Broken("This is not a run file.");
            if (RunSummary.Read(document.RootElement) is not { } run) return new Inspected.Broken("The file doesn't say which run it is of.");
            return new Inspected.ReadRunFile(new RunFacts
            {
                Seed = run.Seed, StartTime = run.StartTime, Characters = run.Characters, PlayerCount = run.Characters.Length, Ascension = run.Ascension,
                GameMode = run.Mode, Custom = run.Custom, GameVersion = run.GameVersion, Acts = run.Acts, Modifiers = run.Modifiers,
                Result = run.Outcome switch { RunOutcome.Victory => RunResult.Victory, RunOutcome.Abandoned => RunResult.Abandoned, _ => RunResult.Defeat },
                Floor = run.Floor, RunTimeSeconds = run.RunTimeSeconds,
            });
        }
        catch (JsonException) { return new Inspected.Broken("This is not a run file."); }
        catch (Exception e) when (e is not OutOfMemoryException) { return new Inspected.Broken($"The run file can't be read ({e.GetType().Name})."); }
    }
}
