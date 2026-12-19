using System.Reflection;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;
using Godot;

namespace CairnPlayback;

/// <summary>

/// elements of every array, written back later into the same instances. Godot objects, delegates, tasks, reflection,
/// threading, logging and localization types and canonical (immutable) models are neither walked nor written. Ported
/// from cairn-old-spgn <c>UndoMeasure.cs</c> (c32aeabb; its UNDO-VIA-SIMULATOR.md §8.2: 3,897 of 3,897 write-backs
/// exact), written after reading UndoAndRedo's description of its in-place memento (luojiesi/SLS2Mods, no license: idea
/// only, no code taken).
/// </summary>
internal sealed class Memento
{
    /// <summary>The game's state checksum of the run as it is now (what the tape's checksum records hold).</summary>
    internal static uint LiveChecksum()
    {
        var rm = RunManager.Instance;
        var state = MegaCrit.Sts2.Core.Entities.Multiplayer.NetFullCombatState.FromRun(rm.DebugOnlyGetState()!, null);
        return rm.ChecksumTracker.GenerateChecksum(state);
    }

    private readonly List<(object Target, FieldInfo[] Fields, object?[] Values)> _objects = new();
    private readonly List<(Array Target, Array Copy)> _arrays = new();
    public int Objects => _objects.Count;
    public int Arrays => _arrays.Count;
    public long EstimatedBytes { get; private set; }
    public uint Checksum { get; private init; }
    public int Record { get; set; }
    /// <summary>Where the copy was taken (<see cref="FightCopies"/>): in a fight, or on a room's screen outside it.</summary>
    public CopyKind Kind { get; set; }
    /// <summary>What of the room's screen was noted with the copy (<see cref="RoomScreens.Screen"/>; for a copy on a
    /// rewards screen, that screen's node), or null.</summary>
    public object? Screen { get; set; }
    /// <summary>What lasts of the fight's look, for a fight copy.</summary>
    public LastingLook.Scene? Scene { get; set; }
    /// <summary>The replay's own state at the copy (<see cref="ReplayController.Mark"/>).</summary>
    public object? Mark { get; set; }
    /// <summary>Where the fight's turn loop waited at a fight copy (<see cref="FightCopies.TurnStage"/>), or null.</summary>
    public string? Turn { get; set; }
    /// <summary>A fight copy taken before a turn's first decision (<see cref="FightTurns"/>): kept longest under the budget.</summary>
    public bool TurnStart { get; set; }

    private static readonly Dictionary<Type, FieldInfo[]> FieldCache = new();
    private static readonly Dictionary<Type, bool> SkipCache = new();
    private static readonly HashSet<object> Seen = new(ReferenceEqualityComparer.Instance);
    private static readonly Stack<object> Pending = new();
    private static readonly PropertyInfo? IsMutable = typeof(AbstractModel).GetProperty("IsMutable");

    /// <summary>The roots of a copy. <paramref name="rooms"/>: also the synchronizers of the rooms outside a fight (an
    /// event's state, a rest site's options, a shop's stock, rewards offered by a room), for copies taken there (§8.21).</summary>
    public static object?[] Roots(bool rooms = false)
    {
        var rm = RunManager.Instance;
        var roots = new List<object?> { rm.DebugOnlyGetState(), CombatManager.Instance,
            MegaCrit.Sts2.Core.GameActions.Multiplayer.NetCombatCardDb.Instance };
        foreach (string name in new[] { "ActionQueueSet", "ActionExecutor", "ActionQueueSynchronizer", "PlayerChoiceSynchronizer",
                     "RewardsSetSynchronizer", "ChecksumTracker", "CombatReplayWriter" })
            roots.Add(typeof(RunManager).GetProperty(name)?.GetValue(rm));
        if (rooms)
            foreach (string name in new[] { "EventSynchronizer", "RestSiteSynchronizer", "MerchantSynchronizer", "RewardSynchronizer",
                         "OneOffSynchronizer", "TreasureRoomRelicSynchronizer" })
                roots.Add(typeof(RunManager).GetProperty(name)?.GetValue(rm));
        return roots.ToArray();
    }

    private static bool IsLeaf(Type t) => t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal)
        || t == typeof(DateTime) || t == typeof(DateTimeOffset) || t == typeof(TimeSpan) || t == typeof(Guid);

    private static bool Skip(Type t)
    {
        if (SkipCache.TryGetValue(t, out bool s)) return s;
        string ns = t.Namespace ?? "";
        s = typeof(GodotObject).IsAssignableFrom(t) || typeof(Delegate).IsAssignableFrom(t) || typeof(Task).IsAssignableFrom(t)
            || typeof(MemberInfo).IsAssignableFrom(t) || typeof(CancellationTokenSource).IsAssignableFrom(t)
            || t == typeof(CancellationToken) || t == typeof(ModelId) || t == typeof(ModelDb)
            || ns.StartsWith("System.Threading") || ns.StartsWith("System.Reflection") || ns.StartsWith("System.Runtime")
            || ns.StartsWith("Godot") || ns.StartsWith("MegaCrit.Sts2.Core.Logging")
            // Localized text is not state, but a model's dynamic variables are (ImpaledPower's HitCounter, card values).
            || (ns.StartsWith("MegaCrit.Sts2.Core.Localization") && !ns.StartsWith("MegaCrit.Sts2.Core.Localization.DynamicVars"))
            || t.Name.Contains("Logger") || t.Name.Contains("TaskCompletionSource") || t.Name is "PacketWriter" or "PacketReader";
        return SkipCache[t] = s;
    }

    private static FieldInfo[] FieldsOf(Type t)
    {
        if (FieldCache.TryGetValue(t, out var f)) return f;
        var list = new List<FieldInfo>();
        for (var c = t; c != null && c != typeof(object); c = c.BaseType)
            foreach (var fi in c.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                if (!Skip(fi.FieldType)) list.Add(fi);
        return FieldCache[t] = list.ToArray();
    }

    private static void Push(object? o)
    {
        if (o == null) return;
        var t = o.GetType();
        if (IsLeaf(t) || Skip(t)) return;
        if (t.IsValueType) { foreach (var fi in FieldsOf(t)) Push(fi.GetValue(o)); return; } // a boxed struct
        if (o is AbstractModel m && IsMutable?.GetValue(m) is false) return; // canonical: immutable
        if (Seen.Add(o)) Pending.Push(o);
    }

    public static Memento Capture(object?[] roots, uint checksum)
    {
        var m = new Memento { Checksum = checksum };
        Seen.Clear();
        Pending.Clear();
        foreach (var r in roots) Push(r);
        long bytes = 0;
        while (Pending.Count > 0)
        {
            object o = Pending.Pop();
            if (o is Array arr)
            {
                var copy = (Array)arr.Clone();
                m._arrays.Add((arr, copy));
                var et = arr.GetType().GetElementType()!;
                bytes += 32 + (et.IsPrimitive ? Buffer.ByteLength(arr) : (et.IsValueType ? 16L : 8L) * arr.Length);
                if (!IsLeaf(et)) foreach (var e in arr) Push(e);
                continue;
            }
            var fields = FieldsOf(o.GetType());
            var values = new object?[fields.Length];
            for (int i = 0; i < fields.Length; i++)
            {
                object? v = values[i] = fields[i].GetValue(o);
                if (v != null && v.GetType().IsValueType) bytes += 24;
                Push(v);
            }
            bytes += 32 + 8L * fields.Length;
            m._objects.Add((o, fields, values));
            foreach (var sf in SourcesOf(o.GetType()))
                if (sf.GetValue(o) is { } source) m._sources.Add((o, sf, Completed(source)));
        }
        m.EstimatedBytes = bytes;
        Seen.Clear();
        return m;
    }

    // A completion source (TaskCompletionSource) is not copied: the code awaiting it can't be put back. Each one the copy
    // passes is noted with whether it had completed.
    private readonly List<(object Target, FieldInfo Field, bool Completed)> _sources = new();
    private static readonly Dictionary<Type, FieldInfo[]> SourceCache = new();

    private static FieldInfo[] SourcesOf(Type t)
    {
        if (SourceCache.TryGetValue(t, out var f)) return f;
        var list = new List<FieldInfo>();
        for (var c = t; c != null && c != typeof(object); c = c.BaseType)
            foreach (var fi in c.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                if (fi.FieldType.Name.StartsWith("TaskCompletionSource") && fi.FieldType.Namespace == "System.Threading.Tasks") list.Add(fi);
        return SourceCache[t] = list.ToArray();
    }

    private static bool Completed(object source) => source.GetType().GetProperty("Task")?.GetValue(source) is Task { IsCompleted: true };

    /// <summary>
    /// After a write-back: a completion source that was open when the copy was taken and has completed since gets a new
    /// one, so the decision after the copy can complete it again (completing one twice throws: a rewards set's, a rest
    /// site's). Whatever awaited the old one has gone on already. Returns how many were replaced.
    /// </summary>
    public int RenewSources()
    {
        int n = 0;
        foreach (var (target, field, completed) in _sources)
        {
            if (completed || field.GetValue(target) is not { } now || !Completed(now)) continue;
            try { field.SetValue(target, Activator.CreateInstance(now.GetType())); n++; }
            catch (Exception) { }
        }
        return n;
    }

    /// <summary>Writes the copy back into the same instances; returns how many writes failed.</summary>
    public int Restore()
    {
        int errors = 0;
        foreach (var (target, fields, values) in _objects)
            for (int i = 0; i < fields.Length; i++)
            {
                try { fields[i].SetValue(target, values[i]); }
                catch (Exception) { errors++; }
            }
        foreach (var (target, copy) in _arrays)
        {
            try { Array.Copy(copy, target, copy.Length); }
            catch (Exception) { errors++; }
        }
        return errors;
    }
}
