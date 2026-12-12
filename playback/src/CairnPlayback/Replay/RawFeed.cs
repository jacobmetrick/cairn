using System.Collections;
using System.Reflection;
using CairnPlayback.Core;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>
/// The raw feed (design 6, `--cairn-feed=raw`): the local player's out-of-combat inputs replayed from their RawInput
/// records (kind 18), each decoded with the game's own <c>Deserialize</c> and handed to the game's local entry point,
/// where <see cref="RawFeedPlan"/> pairs them with the meaning-level records (elsewhere those still drive the replay).
/// Actions and choices are fed from their recorded bytes in both modes (forms 0 and 1). The local methods do the game's
/// part of an input but not the screen's, so each delivery does what the screen's own handler adds around the call:
/// <list type="bullet">
/// <item>reward taken (<c>RewardSelectedMessage</c>: set ID, index): the reward at that index of the local player's
/// rewards set with that ID, through its button when the rewards screen shows it (the button's handler calls
/// <c>RewardsSetSynchronizer.SelectLocalReward</c> and tells the screen, which removes the button and closes when the
/// set is done); with no button, <c>SelectLocalReward</c> itself;</item>
/// <item>reward set skipped: <c>SkipLocalRewardsSet</c>, and the screen showing the set leaves the overlay stack, as the
/// screen's own skip does;</item>
/// <item>shop (<c>MerchantEntryPurchasedMessage</c>: entry ID): <c>MerchantSynchronizer.PurchaseLocalEntry</c>, once the
/// previous purchase is over (as the meaning-level driving);</item>
/// <item>event option (index): <c>EventSynchronizer.ChooseLocalOption</c> once the options are shown, and for an event
/// that is not shared the layout's options cleared, as <c>NEventRoom.OptionButtonClicked</c> does;</item>
/// <item>rest site option (index): <c>RestSiteSynchronizer.ChooseLocalOption</c>, with the room's options disabled
/// first and <c>AfterSelectingOption</c> after, as <c>NRestSiteButton</c> does;</item>
/// <item>chest opened: the room's chest, whose handler calls <c>TreasureRoom.DoNormalRewards</c>
/// (<c>OneOffSynchronizer.DoLocalTreasureRoomRewards</c>): calling that alone leaves the chest closed, and the pick
/// after it would open it (and pay its gold) again.</item>
/// </list>
/// </summary>
internal static class RawFeed
{
    public const string Argument = "--cairn-feed";

    /// <summary>True when the check was started with <c>--cairn-feed=raw</c>.</summary>
    public static bool Requested =>
        OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs()).Any(a => a == Argument + "=raw");

    // ---------------------------------------------------------------- decoding

    /// <summary>Decodes a RawInput's message with the game's own serializer. Call inside a <see cref="TapeIdScope"/>.</summary>
    public static (INetMessage? Message, string? Error) Decode(RawInputRecord record)
    {
        if (record.Form != 2) return (null, $"form {record.Form} (a RawInput holds form 2)");
        if (!TapeDecoder.MessageTypesByName.TryGetValue(record.TypeName, out var type))
            return (null, $"this game build has no message type {record.TypeName}");
        try
        {
            var message = (INetMessage)Activator.CreateInstance(type)!;
            var reader = new PacketReader();
            reader.Reset(record.Payload);
            message.Deserialize(reader);
            int leftover = record.Payload.Length * 8 - reader.BitPosition;
            if (leftover < 0) return (null, $"read {-leftover} bits past the end of the payload");
            if (leftover >= 8) return (null, $"{leftover} bits left unread (the message's layout changed?)");
            return (message, null);
        }
        catch (Exception ex)
        {
            return (null, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    // ---------------------------------------------------------------- feeding

    public static async Task<bool> FeedAsync(ReplayController c, ReplayStep step, RawInputRecord record, INetMessage message)
    {
        string at = $"#{record.Index} step {step.Number}";
        switch (message)
        {
            case RewardSelectedMessage m: return await RewardAsync(c, step, at, m.setId, m.rewardIndex);
            case RewardSetSkippedMessage m: return await SkipAsync(c, step, at, m.setId);
            case MerchantEntryPurchasedMessage m: return await PurchaseAsync(c, step, at, m.id);
            case OptionIndexChosenMessage { type: OptionIndexType.RestSite } m: return await RestAsync(c, step, at, (int)m.optionIndex);
            case OptionIndexChosenMessage m: return await EventAsync(c, step, at, (int)m.optionIndex, shared: false);
            case VotedForSharedEventOptionMessage m: return await EventAsync(c, step, at, (int)m.optionIndex, shared: true);
            case TreasureChestOpenedMessage:
                c.Log.Line($"{at}: raw TreasureChestOpenedMessage: the room's chest");
                await UiDriver.OpenTreasureChestAsync(c);
                return true;
            default:
                c.Diverge(step, record.TypeName, "the raw feed has no local entry point for this message");
                return false;
        }
    }

    private const BindingFlags Inst = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    /// <summary>The local player's open rewards sets, bottom to top (the synchronizer's stack).</summary>
    private static List<RewardsSet> LocalRewardSets()
    {
        var result = new List<RewardsSet>();
        var sync = RunManager.Instance.RewardsSetSynchronizer;
        var state = RunManager.Instance.DebugOnlyGetState();
        if (state == null || ReplayController.Me is not { } me) return result;
        int slot = state.GetPlayerSlotIndex(me);
        if (sync.GetType().GetField("_rewardStates", Inst)?.GetValue(sync) is not IList states || slot < 0 || slot >= states.Count) return result;
        var playerState = states[slot]!;
        if (playerState.GetType().GetField("rewardsStack", Inst)?.GetValue(playerState) is not IList stack) return result;
        foreach (var entry in stack)
            if (entry?.GetType().GetField("set", Inst)?.GetValue(entry) is RewardsSet set) result.Add(set);
        return result;
    }

    private static RewardsSet? TopSet(int setId) => LocalRewardSets().LastOrDefault() is { } top && top.Id == setId ? top : null;

    private static async Task<bool> RewardAsync(ReplayController c, ReplayStep step, string at, int setId, int index)
    {
        c.SetWaiting($"Waiting for rewards set {setId}");
        RewardsSet? set = null;
        bool Ready() => (set = TopSet(setId)) != null && !RunManager.Instance.ActionExecutor.IsRunning
            && !(NOverlayStack.Instance?.Peek() is NRewardsScreen s && !RewardButtonsIdle(s));
        if (!await c.WaitUntilAsync(Ready, 20))
        {
            var open = string.Join(", ", LocalRewardSets().Select(x => x.Id));
            c.Diverge(step, "rewards", $"the tape takes reward {index} of set {setId}, but the open sets are [{open}]");
            return false;
        }
        if (index < 0 || index >= set!.Rewards.Count)
        {
            c.Diverge(step, "rewards", $"set {setId} has {set!.Rewards.Count} rewards, the tape takes reward {index}");
            return false;
        }
        var reward = set.Rewards[index];
        var button = NOverlayStack.Instance?.Peek() is NRewardsScreen screen
            ? UiDriver.FindAll<NRewardButton>(screen).FirstOrDefault(b => GodotObject.IsInstanceValid(b) && b.Reward == reward && b.IsEnabled && b.IsVisibleInTree())
            : null;
        c.Log.Line($"{at}: raw reward {index} of set {setId} ({reward.GetType().Name})" + (button != null ? " through its button" : " (SelectLocalReward)"));
        if (button != null) button.ForceClick();
        else _ = TaskHelper.RunSafely(RunManager.Instance.RewardsSetSynchronizer.SelectLocalReward(reward));
        return true;
    }

    private static bool RewardButtonsIdle(NRewardsScreen screen) =>
        UiDriver.FindAll<NRewardButton>(screen).All(b => !GodotObject.IsInstanceValid(b) || b.IsQueuedForDeletion() || b.IsEnabled);

    private static async Task<bool> SkipAsync(ReplayController c, ReplayStep step, string at, int setId)
    {
        c.SetWaiting($"Waiting for rewards set {setId} to skip");
        if (!await c.WaitUntilAsync(() => TopSet(setId) != null && !RunManager.Instance.ActionExecutor.IsRunning, 10))
        {
            var open = string.Join(", ", LocalRewardSets().Select(x => x.Id));
            c.Diverge(step, "rewards", $"the tape skips set {setId}, but the open sets are [{open}]");
            return false;
        }
        var set = TopSet(setId)!;
        var screen = NOverlayStack.Instance?.Peek() is NRewardsScreen s && RewardScreen.SetOf(s) == set ? s : null;
        c.Log.Line($"{at}: raw skip of rewards set {setId}" + (screen != null ? " (its screen closed)" : ""));
        RunManager.Instance.RewardsSetSynchronizer.SkipLocalRewardsSet();
        if (screen != null) NOverlayStack.Instance!.Remove(screen);
        return true;
    }

    private static async Task<bool> PurchaseAsync(ReplayController c, ReplayStep step, string at, uint id)
    {
        c.SetWaiting($"Waiting for the shop (entry {id})");
        MegaCrit.Sts2.Core.Entities.Merchant.MerchantInventory? inventory = null;
        if (!await c.WaitUntilAsync(() => (inventory = UiDriver.Inventory()) != null, 15))
        {
            c.Diverge(step, "shop", "the game is not in a shop");
            return false;
        }
        if (!await c.WaitUntilAsync(() => !RunManager.Instance.ActionExecutor.IsRunning, 10)) { c.Diverge(step, "shop", "the game stayed busy"); return false; }
        if (!await UiDriver.WaitForPurchaseSlotAsync(c, step)) return false;
        var entry = inventory!.AllEntries.FirstOrDefault(e => GameBuild.EntryId(e) == id);
        if (entry == null || !entry.IsStocked)
        {
            c.Diverge(step, "shop", entry == null ? $"the shop has no entry {id}" : $"entry {id} is sold out");
            return false;
        }
        c.Log.Line($"{at}: raw purchase of entry {id} ({entry.GetType().Name}, {entry.Cost} gold)");
        _ = TaskHelper.RunSafely(GameBuild.PurchaseLocal(entry));
        return true;
    }

    private static async Task<bool> EventAsync(ReplayController c, ReplayStep step, string at, int index, bool shared)
    {
        c.SetWaiting($"Waiting for event option {index}");
        // Ancient events (Neow) show dialogue before their options; the options are there once a button shows them.
        // Polled every frame: UiDriver.FindAll, not the layout's OptionButtons (GetChildren; see RestAsync).
        bool Shown() => NEventRoom.Instance?.Layout is { } layout
            && UiDriver.FindAll<NEventOptionButton>(layout).Any(b => b.IsVisibleInTree() && b.IsEnabled)
            && !RunManager.Instance.ActionExecutor.IsRunning;
        var deadline = Time.GetTicksMsec() + 20000;
        while (!Shown() && Time.GetTicksMsec() < deadline)
        {
            foreach (var layout in UiDriver.FindAll<NAncientEventLayout>(NRun.Instance))
            {
                var hitbox = layout.GetNodeOrNull<MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl>("%DialogueHitbox");
                if (hitbox != null && GodotObject.IsInstanceValid(hitbox) && hitbox.IsEnabled && hitbox.IsVisibleInTree()) hitbox.ForceClick();
            }
            await c.SleepAsync(0.1);
        }
        if (!Shown())
        {
            c.Diverge(step, "event", $"no event options are shown for the tape's option {index}");
            return false;
        }
        var sync = RunManager.Instance.EventSynchronizer;
        var options = sync.GetLocalEvent().CurrentOptions;
        if (index < 0 || index >= options.Count)
        {
            c.Diverge(step, "event", $"the event offers {options.Count} options, the tape chose {index}");
            return false;
        }
        c.Log.Line($"{at}: raw event option {index} ({options[index].TextKey})" + (shared ? ", a shared event's vote" : ""));
        if (!sync.IsShared) NEventRoom.Instance?.Layout?.ClearOptions();
        sync.ChooseLocalOption(index);
        return true;
    }

    private static async Task<bool> RestAsync(ReplayController c, ReplayStep step, string at, int index)
    {
        c.SetWaiting($"Waiting for rest site option {index}");
        // The options' buttons all enabled, nothing running. Polled every frame, so walked with UiDriver.FindAll, never
        // GetChildren (RoomScreens.Idle): each GetChildren leaves a Godot array to the finalizer, and a long check run
        // crashed in GodotObject.Dispose from Finalize (0xC0000005, after 3 of 17 raw-fed tapes).
        bool Ready()
        {
            if (NRestSiteRoom.Instance is not { } r || RunManager.Instance.ActionExecutor.IsRunning || NOverlayStack.Instance?.Peek() != null) return false;
            var buttons = UiDriver.FindAll<MegaCrit.Sts2.Core.Nodes.RestSite.NRestSiteButton>(r).Where(b => !b.IsQueuedForDeletion()).ToList();
            return buttons.Count > 0 && buttons.All(b => b.IsEnabled);
        }
        if (!await c.WaitUntilAsync(Ready, 15))
        {
            c.Diverge(step, "rest site", $"the rest site's options are not available for the tape's option {index}");
            return false;
        }
        var room = NRestSiteRoom.Instance!;
        var options = RunManager.Instance.RestSiteSynchronizer.GetLocalOptions();
        if (index < 0 || index >= options.Count)
        {
            c.Diverge(step, "rest site", $"the rest site offers {options.Count} options, the tape chose {index}");
            return false;
        }
        var option = options[index];
        c.Log.Line($"{at}: raw rest option {index} ({option.OptionId})");
        _ = TaskHelper.RunSafely(ChooseRestAsync(room, option, index));
        return true;
    }

    private static async Task ChooseRestAsync(NRestSiteRoom room, MegaCrit.Sts2.Core.Entities.RestSite.RestSiteOption option, int index)
    {
        room.DisableOptions();
        bool success = await RunManager.Instance.RestSiteSynchronizer.ChooseLocalOption(index);
        if (!GodotObject.IsInstanceValid(room)) return;
        if (success) room.AfterSelectingOption(option);
        else room.EnableOptions();
    }
}
