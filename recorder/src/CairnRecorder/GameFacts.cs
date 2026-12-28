using System.Text;
using Cairn.Tape;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Debug;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Timeline;

namespace CairnRecorder;

/// <summary>Reads the facts the recorder writes from the running game (ported from cairn-old-spgn GameFacts).</summary>
internal static class GameFacts
{
    public const string RecorderName = "cairn-recorder";
    public static string RecorderVersion => typeof(GameFacts).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    public static string GameVersion => ReleaseInfoManager.Instance?.ReleaseInfo?.Version ?? "UNKNOWN";

    public static string GitCommit => ReleaseInfoManager.Instance?.ReleaseInfo?.Commit ?? "UNKNOWN";

    public static List<(string Id, string Version)> LoadedMods() => ModManager.GetLoadedMods()
        .Select(m => (m.manifest?.id ?? "unknown", m.manifest?.version ?? "unknown"))
        .ToList();

    public static bool IsMultiplayer(RunState state) =>
        RunManager.Instance.NetService?.Type != NetGameType.Singleplayer || state.Players.Count > 1;

    /// <summary>This machine is a co-op run's client: the run it continues is the host's save.</summary>
    public static bool IsJoiner => RunManager.Instance.NetService?.Type == NetGameType.Client;

    /// <summary>The player whose anchors are written: the local player, or the first player.</summary>
    public static Player? AnchorPlayer(RunState state)
    {
        try { return LocalContext.GetMe(state) ?? state.Players.FirstOrDefault(); }
        catch { return state.Players.FirstOrDefault(); }
    }

    public static ulong LocalOwner(RunState state) => AnchorPlayer(state)?.NetId ?? 0;

    public static RunKey Key(RunState state) => new(state.Rng.StringSeed ?? "NOSEED", RunStartTime() ?? 0,
        state.Players.Count > 0 ? state.Players[0].Character.Id.ToString() : "", (int)state.GameMode);

    /// <summary>
    /// The header (format/spec.md 5.2, registry section 1), everything known at recording start.
    /// <paramref name="capabilities"/> are the flags this session promises (registry 6), <paramref name="playerName"/> the name the player typed
    /// for their tapes, or null (spec 5.16).
    /// </summary>
    public static CborValue Header(RunState state, int? startsMidRunFloor, IReadOnlyList<int> capabilities, ModInventorySnapshot inventory,
        TMap? declaredConfig, string? playerName)
    {
        var h = CborValue.NewMap();
        h.Set(1, state.Rng.StringSeed ?? "");
        h.Set(2, GameVersion);
        h.Set(3, CborValue.Arr(LoadedMods().Select(m => CborValue.Arr(CborValue.Str(m.Id), CborValue.Str(m.Version))).ToArray()));
        h.Set(5, RunParams(state));
        h.Set(6, CborValue.Arr(CborValue.Str(RecorderName), CborValue.Str(RecorderVersion)));
        h.Set(8, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        h.Set(10, IsMultiplayer(state));
        h.Set(100, (long)ModelIdSerializationCache.Hash);
        h.Set(101, GitCommit);
        h.Set(103, "net:" + GameVersion);
        try
        {
            var unlocks = state.UnlockState.ToSerializable();
            var unlocked = unlocks.UnlockedEpochs.ToHashSet();
            var seen = unlocks.EncountersSeen.Select(id => id.ToString()).ToHashSet();
            var locked = EpochModel.AllEpochIds.Where(id => !unlocked.Contains(id)).ToList();
            var unseen = ModelDb.AllEncounters.Select(e => e.Id.ToString()).Where(id => !seen.Contains(id)).ToList();
            if (locked.Count > 0) h.Set(104, Records.Texts(locked));
            if (unseen.Count > 0) h.Set(105, Records.Texts(unseen));
            if (unlocks.NumberOfRuns == 0) h.Set(106, true);
        }
        catch (Exception ex) { ModEntry.LogError($"Could not read the unlock state (left out of the header): {ex.Message}"); }
        h.Set(110, NetIdTableText());
        if (PlayerUnlocks(state) is { } pu) h.Set(120, pu);
        if (Build() is { } build) h.Set(122, build);
        if (inventory.Inventory.Count > 0) h.Set(130, Cbor.From(ModBuildInfo.ListToCbor(inventory.Inventory)));
        if (inventory.Unattributed.Count > 0) h.Set(131, Cbor.From(inventory.Unattributed.Select(u => (object?)u.ToCbor()).ToList()));
        if (ConsoleState(state) is { } console) h.Set(133, console);
        h.Set(140, 1);
        h.Set(141, Records.Ints(capabilities.Select(c => (long)c)));
        h.Set(142, LocalOwner(state));
        if (startsMidRunFloor is { } floor) h.Set(143, floor);
        if (declaredConfig != null) h.Set(145, Cbor.From(declaredConfig));
        // A run Cairn Playback drives (a re-record): the replayed run's start beside this one's (spec 5.13).
        if (PlaybackLink.Replayed is { } replayed)
            h.Set(ReplayedRun.HeaderKey, new ReplayedRun { StartTime = replayed.StartTime, TapeName = replayed.Tape }.ToCbor());
        if (PlayerName.ToCbor(playerName) is { } name) h.Set(PlayerName.HeaderKey, name);
        return h;
    }

    /// <summary>
    /// The game's save profile that is open, or null (logged). From the folder the game itself names for it, not from its "running
    /// modded" flag: any loaded mod sets that, this one included, while a mod can have the game keep its saves in the other set.
    /// </summary>
    public static Cairn.Mods.GameProfile? OpenProfile() => Cairn.Mods.GameProfile.Read(
        () => UserDataPathProvider.GetProfileDir(SaveManager.Instance.CurrentProfileId), ModEntry.LogError);

    private static CborValue RunParams(RunState state)
    {
        var p = CborValue.NewMap();
        p.Set(1, Records.Texts(state.Players.Select(pl => pl.Character.Id.ToString())));
        p.Set(2, state.AscensionLevel);
        p.Set(3, (int)state.GameMode); // as the running game numbers them: 3 is Custom before v0.113, Dread since (format spec 5.15)
        p.Set(4, Records.Texts(state.Modifiers.Select(m => m.Id.ToString())));
        p.Set(5, RunManager.Instance.DailyTime.HasValue || state.GameMode == GameMode.Daily);
        p.Set(6, state.Players.Count);
        p.Set(7, Cairn.Mods.CustomRun.Is(state));
        var props = state.Modifiers.Select(ModifierProps).ToList();
        if (props.Any(x => x != null)) p.Set(8, CborValue.Arr(props.Select(x => x == null ? CborValue.NewMap() : Cbor.From(x.ToCbor())).ToArray()));
        if (RunStartTime() is { } start) p.Set(9, start);
        if (Acts(state) is { Count: > 0 } acts) p.Set(10, Records.Texts(acts));
        return p;
    }

    /// <summary>The platform (Godot's <c>OS.GetName()</c>) and <c>main_assembly_hash</c> (registry header 122).</summary>
    public static CborValue? Build()
    {
        var m = CborValue.NewMap();
        try { m.Set(1, Godot.OS.GetName()); }
        catch (Exception ex) { ModEntry.LogError($"Could not read the platform (left out): {ex.Message}"); }
        try { if (ReleaseInfoManager.Instance?.ReleaseInfo?.MainAssemblyHash is { } hash) m.Set(2, (long)hash); }
        catch (Exception ex) { ModEntry.LogError($"Could not read the main assembly hash (left out): {ex.Message}"); }
        return m.Pairs.Count == 0 ? null : m;
    }

    /// <summary>The run's act model IDs in order; null when they cannot be read.</summary>
    public static List<string>? Acts(RunState state)
    {
        try { return state.Acts.Select(a => a.Id.ToString()).ToList(); }
        catch (Exception ex)
        {
            ModEntry.LogError($"Could not read the run's acts (left out): {ex.Message}");
            return null;
        }
    }

    /// <summary>The run's start time, <c>RunManager._startTime</c> (private in v0.114.0); null when not set.</summary>
    public static long? RunStartTime()
    {
        try { return Traverse.Create(RunManager.Instance).Field("_startTime").GetValue() is long t && t > 0 ? t : null; }
        catch (Exception ex)
        {
            ModEntry.LogError($"Could not read the run's start time (left out): {ex.Message}");
            return null;
        }
    }

    /// <summary>The full-console setting and the run's "used a debug command" flag (registry header 133), by name.</summary>
    public static CborValue? ConsoleState(RunState state)
    {
        var m = CborValue.NewMap();
        try
        {
            if (Traverse.Create(AccessTools.TypeByName("MegaCrit.Sts2.Core.Saves.SaveManager")).Property("Instance").Property("SettingsSave")
                    .Property("FullConsole").GetValue() is bool full) m.Set(1, full);
        }
        catch (Exception ex) { ModEntry.LogError($"Could not read the full-console setting (left out): {ex.Message}"); }
        try
        {
            if (Traverse.Create(state).Property("ExtraFields").Property("UsedDebugCommand").GetValue() is bool used) m.Set(2, used);
        }
        catch (Exception ex) { ModEntry.LogError($"Could not read the run's debug flag (left out): {ex.Message}"); }
        return m.Pairs.Count == 0 ? null : m;
    }

    /// <summary>The mod inventory and unattributed patches (E13 part A); empty when they cannot be read.</summary>
    public static ModInventorySnapshot ModInventory()
    {
        try
        {
            var (inv, un) = ModBuilds.Read();
            return new ModInventorySnapshot(inv, un);
        }
        catch (Exception ex)
        {
            ModEntry.LogError($"Could not read the mod inventory (left out): {ex.Message}");
            return new ModInventorySnapshot(new List<ModBuildInfo>(), new List<UnattributedPatches>());
        }
    }

    /// <summary>A modifier's saved settings, as the game writes them into the run save (E10); null when none.</summary>
    public static ModifierPropsInfo? ModifierProps(ModifierModel modifier)
    {
        try
        {
            if (modifier.ToSerializable().Props is not { } saved) return null;
            return ModifierPropsInfo.FromGroups(
                saved.ints?.Select(p => (p.name, p.value)),
                saved.bools?.Select(p => (p.name, p.value)),
                saved.strings?.Select(p => (p.name, (string?)p.value)),
                saved.intArrays?.Select(p => (p.name, (int[]?)p.value)),
                saved.modelIds?.Select(p => (p.name, (string?)p.value?.ToString())),
                (saved.cards?.Select(p => p.name) ?? []).Concat(saved.cardArrays?.Select(p => p.name) ?? []));
        }
        catch (Exception ex)
        {
            ModEntry.LogError($"Could not read the settings of modifier {modifier.Id} (left out): {ex.Message}");
            return null;
        }
    }

    /// <summary>Each player's own unlocks (registry header 120), keyed by net ID; null when none could be read.</summary>
    public static CborValue? PlayerUnlocks(RunState state)
    {
        var m = CborValue.NewMap();
        foreach (var player in state.Players)
        {
            try
            {
                var u = player.UnlockState.ToSerializable();
                m.Pairs.Add(new(CborValue.UInt(player.NetId), CborValue.NewMap()
                    .Set(1, Records.Texts(u.UnlockedEpochs))
                    .Set(2, Records.Texts(u.EncountersSeen.Select(id => id.ToString())))
                    .Set(3, u.NumberOfRuns)));
            }
            catch (Exception ex) { ModEntry.LogError($"Could not read a player's unlock state (left out): {ex.Message}"); }
        }
        return m.Pairs.Count == 0 ? null : m;
    }

    /// <summary>The content-ID vocabulary as text (registry header 110, SPGN's NetIdTable key 2).</summary>
    public static string NetIdTableText()
    {
        var sb = new StringBuilder(1 << 16);
        sb.Append("# ").Append(RecorderName).Append(' ').Append(RecorderVersion).Append(" net-id table\n");
        sb.Append("# game_version=").Append(GameVersion).Append('\n');
        sb.Append("# hash=0x").Append(ModelIdSerializationCache.Hash.ToString("X8")).Append('\n');
        sb.Append("# entry_id_bits=").Append(ModelIdSerializationCache.EntryIdBitSize)
            .Append(" max_entry_id=").Append(ModelIdSerializationCache.MaxEntryId).Append('\n');
        sb.Append("# category_id_bits=").Append(ModelIdSerializationCache.CategoryIdBitSize)
            .Append(" max_category_id=").Append(ModelIdSerializationCache.MaxCategoryId).Append('\n');
        sb.Append("# epoch_id_bits=").Append(ModelIdSerializationCache.EpochIdBitSize)
            .Append(" max_epoch_id=").Append(ModelIdSerializationCache.MaxEpochId).Append('\n');
        Section(sb, "CATEGORIES", ModelIdSerializationCache.MaxCategoryId, ModelIdSerializationCache.GetCategoryForNetId);
        Section(sb, "ENTRIES", ModelIdSerializationCache.MaxEntryId, ModelIdSerializationCache.GetEntryForNetId);
        Section(sb, "EPOCHS", ModelIdSerializationCache.MaxEpochId, ModelIdSerializationCache.GetEpochIdForNetId);
        return sb.ToString();
    }

    private static void Section(StringBuilder sb, string title, int maxId, Func<int, string> name)
    {
        sb.Append('\n').Append(title).Append('\n');
        for (int i = 0; i <= maxId; i++) sb.Append(i).Append(" : ").Append(name(i)).Append('\n');
    }

    public static Dictionary<int, long> RunRng(RunState state) =>
        state.Rng.ToSerializable().Rngs.ToDictionary(kv => (int)kv.Key, kv => (long)kv.Value.counter);

    public static Dictionary<ulong, IReadOnlyDictionary<int, long>> PlayerRng(RunState state) =>
        state.Players.ToDictionary(p => p.NetId,
            p => (IReadOnlyDictionary<int, long>)p.PlayerRng.ToSerializable().Rngs.ToDictionary(kv => (int)kv.Key, kv => (long)kv.Value.counter));

    public static CborValue StateAnchor(Player player, bool includeRelics)
    {
        var relics = player.Relics;
        return Records.StateAnchor(player.Creature.CurrentHp, player.Creature.MaxHp, player.Gold, DeckChecksum(player),
            player.Potions.Where(p => p != null).Select(p => p.Id.ToString()).ToList(), relics.Count,
            includeRelics ? relics.Select(r => r.Id.ToString()).ToList() : null);
    }

    /// <summary>Every player's state anchor (boundary key 12); null in single player, whose key 9 is the only one.</summary>
    public static Dictionary<ulong, CborValue>? PlayerStates(RunState state, bool includeRelics)
    {
        if (state.Players.Count < 2) return null;
        return state.Players.ToDictionary(p => p.NetId, p => StateAnchor(p, includeRelics));
    }

    /// <summary>CRC-32C of the sorted deck lines <c>ID:upgrade:enchantment:amount</c> (SPGN core 8.1).</summary>
    public static uint DeckChecksum(Player player)
    {
        var lines = player.Deck.Cards
            .Select(c => $"{c.Id}:{c.CurrentUpgradeLevel}:{c.Enchantment?.Id.ToString() ?? "-"}:{(c.Enchantment == null ? 0 : c.Enchantment.Amount)}")
            .ToList();
        lines.Sort(string.CompareOrdinal);
        return Crc32C.Compute(Encoding.UTF8.GetBytes(string.Join("\n", lines)));
    }

    public static string RoomName(RunState state) => state.CurrentRoom?.GetType().Name ?? "";

    public static string? CurrentEventId(RunState state)
    {
        try { return state.CurrentRoom is EventRoom room ? room.CanonicalEvent.Id.ToString() : null; }
        catch { return null; }
    }

    public static List<string>? CurrentRestOptions(RunState state)
    {
        try
        {
            if (state.CurrentRoom is not RestSiteRoom room || room.Options is not { Count: > 0 } options) return null;
            return options.Select(o => o.OptionId).ToList();
        }
        catch { return null; }
    }

    /// <summary>The localization key of the event page on screen, written with choices made inside events.</summary>
    public static string? CurrentEventPage(RunState state)
    {
        try
        {
            if (state.CurrentRoom is not EventRoom) return null;
            return RunManager.Instance.EventSynchronizer.GetLocalEvent()?.Description?.LocEntryKey;
        }
        catch { return null; }
    }
}

internal sealed record ModInventorySnapshot(List<ModBuildInfo> Inventory, List<UnattributedPatches> Unattributed);
