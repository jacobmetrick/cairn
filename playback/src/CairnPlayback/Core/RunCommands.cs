using System.Text;

namespace CairnPlayback.Core;

/// <summary>
/// Which console commands of a tape may run (docs/design/reports-and-sharing.md 6.1 row 1). A tape can come from anyone,
/// and the game's <c>DevConsole.ProcessNetCommand</c> runs whatever line it is given, so what the tape says of a command
/// (kind 15 key 6) is never asked: the running game's own command must be networked, declared by the game itself, and
/// one of <see cref="Names"/>. Game-free: the game's side of the question is <see cref="Live"/>.
/// </summary>
public static class RunCommands
{
    /// <summary>The game's networked commands (v0.114 and v0.115): each changes the run and nothing outside it (no
    /// profile, no file, no Steam call of their own). A new one in a later build is not run until it was read and added here.</summary>
    public static readonly IReadOnlySet<string> Names = new HashSet<string>(StringComparer.Ordinal)
    {
        "act", "afflict", "ancient", "block", "card", "damage", "die", "draw", "enchant", "energy", "event", "fight",
        "godmode", "gold", "heal", "kill", "potion", "power", "relic", "remove_card", "room", "stars", "travel",
        "upgrade", "win",
    };

    /// <summary>Real lines are a name, an ID and a number or two.</summary>
    public const int MaxLine = 300;

    /// <summary>The running game's command of a name: whether the game itself declares it, and its <c>IsNetworked</c>.</summary>
    public readonly record struct Live(bool OfGame, bool Networked);

    /// <summary>The command's name as the game reads it from a line (<c>DevConsole.ProcessCommandInternal</c>).</summary>
    public static string NameOf(string line) => line.Split(' ')[0].ToLowerInvariant();

    /// <summary>Why <paramref name="line"/> must not run, or null when it may.</summary>
    public static string? WhyNot(string? line, Func<string, Live?> lookup)
    {
        if (string.IsNullOrWhiteSpace(line)) return "it is empty";
        if (line.Length > MaxLine) return $"it is {line.Length} characters long";
        string name = NameOf(line);
        if (!Names.Contains(name)) return "it is not one of the game's own commands that change the run";
        if (lookup(name) is not { } live) return "this game's console has no such command";
        if (!live.OfGame) return "a mod has put its own command in its place";
        return live.Networked ? null : "this game does not count it as one that changes the run";
    }
}
