using System.Collections;
using System.Reflection;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;
using CairnPlayback.Core;
using RewardType = CairnPlayback.Core.RewardType;
using CrystalSphereMinigame = MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent.CrystalSphereMinigame;
using CrystalSphereItem = MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent.CrystalSphereItem;

namespace CairnPlayback;

/// <summary>
/// Watching a co-op tape as a player other than the one who recorded it (<c>docs/SEAT-CHOICE.md</c>). Ported from
/// cairn-old-spgn <c>CoopView.cs</c> (its Playback 0.8.0, "Viewing another player" in its <c>docs/COOP-PLAN.md</c>). The
/// replay plays host as the watched player, so two kinds of record change hands:
/// <list type="bullet">
/// <item>The recording player's out-of-combat decisions are on the tape as their own records (event and rest options,
/// reward claims, purchases, a Crystal Sphere's cells), not as messages. They are sent as the messages that player's game
/// sent a host, with the live reward-set ID, rest-option index and shop entry ID.</item>
/// <item>The watched player's event options, shared-event votes, chest openings and Crystal Sphere are on the tape only
/// as that player's messages. They are performed on the game's screens, as the recording player's own are.</item>
/// </list>
/// Combat is the same for every player: actions, choices, resumes and hook actions go through the teammates' paths.
/// </summary>
internal static class CoopView
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static RunLocation Location => RunManager.Instance.RunLocationTargetedBuffer.CurrentLocation;

    // ------------------------------------------------------------ the recording player's decisions as messages

    public static async Task<bool> SendRecordingPlayersDecisionAsync(ReplayController c, ReplayStep step, ReplayHostService host)
    {
        switch (step.Record)
        {
            case AuxRecord { AuxType: AuxRecord.EventOption } aux:
                return EventOption(c, step, host, aux);
            case OpenedRecord opened:
                return await OpenAsync(c, step, host, opened);
            case RewardClaimRecord claim:
                return await RewardClaimAsync(c, step, host, claim);
            case AuxRecord { AuxType: AuxRecord.CrystalSphereClick } click:
                return await CrystalSphereClickAsync(c, step, host, click);
            default:
                c.Diverge(step, step.Record.Describe(),
                    $"this decision of {c.PlayerLabel(ReplayScript.OwnerOf(step.Record) ?? 0)} sent no message a host could be handed; watch the tape as that player, or do it by hand and press Skip");
                return false;
        }
    }

    // A Crystal Sphere is played on its owner's screen only. Every game builds each player's sphere from the event's
    // RNG, so the host has the recording player's sphere too, but keeps no reference to it: the event creates it as a
    // local and, for a player who is not local, does not wait for it. The constructor patch below keeps the last one
    // built for each player.
    private static readonly Dictionary<ulong, CrystalSphereMinigame> Spheres = new();
    private static readonly FieldInfo? SphereRevealed = typeof(CrystalSphereMinigame).GetField("_revealed", Any);
    private static readonly FieldInfo? SphereCompletion = typeof(CrystalSphereMinigame).GetField("_completionSource", Any);

    internal static void SphereBuilt(CrystalSphereMinigame sphere)
    {
        if (GameBuild.SphereOwner(sphere) is { } owner) Spheres[owner.NetId] = sphere;
    }

    /// <summary>
    /// One of the recording player's Crystal Sphere divinations, applied to their sphere on the host. After the last one,
    /// the items it uncovered go out as their <c>CrystalSphereRewardsMessage</c>, as their game sent when they finished.
    /// </summary>
    private static async Task<bool> CrystalSphereClickAsync(ReplayController c, ReplayStep step, ReplayHostService host, AuxRecord click)
    {
        var parts = click.DataText?.Split(',');
        if (parts is not { Length: 2 } || !int.TryParse(parts[0], out int x) || !int.TryParse(parts[1], out int y))
        {
            c.Diverge(step, "Crystal Sphere", $"cannot read the recorded cell \"{click.DataText}\"");
            return false;
        }
        string who = c.PlayerLabel(click.Owner);
        c.SetWaiting($"Waiting for {who}'s Crystal Sphere");
        if (!await c.WaitUntilAsync(() => Spheres.TryGetValue(click.Owner, out var s) && s.DivinationCount > 0, 15))
        {
            c.Diverge(step, "Crystal Sphere", $"{who} has no Crystal Sphere divination available");
            return false;
        }
        var sphere = Spheres[click.Owner];
        if (Enum.TryParse<CrystalSphereMinigame.CrystalSphereToolType>(click.Data2Text, out var tool))
            sphere.SetTool(tool);
        if (x < 0 || y < 0 || x >= sphere.GridSize.X || y >= sphere.GridSize.Y)
        {
            c.Diverge(step, "Crystal Sphere", $"cell {x},{y} is not on the board");
            return false;
        }
        c.Log.Line($"#{click.Index} step {step.Number}: {who}'s Crystal Sphere {sphere.CrystalSphereTool} divination at {x},{y}");
        await sphere.CellClicked(sphere.cells[x, y]);
        if (!sphere.IsFinished) return true;
        var revealed = SphereRevealed?.GetValue(sphere) as List<CrystalSphereItem> ?? new List<CrystalSphereItem>();
        c.Log.Line($"#{click.Index} step {step.Number}: {who} finishes the Crystal Sphere with {revealed.Count} item(s)");
        host.Deliver(new CrystalSphereRewardsMessage { Location = Location, rewards = revealed.Select(r => r.ToSerializable()).ToList() }, click.Owner);
        return true;
    }

    /// <summary>What the recording player opened, as the message their game sent before anything it asked or did.</summary>
    private static async Task<bool> OpenAsync(ReplayController c, ReplayStep step, ReplayHostService host, OpenedRecord opened)
    {
        switch (opened.What)
        {
            case OpenedWhat.Shop: return await PurchaseAsync(c, step, host, opened);
            case OpenedWhat.Rest: return await RestOptionAsync(c, step, host, opened);
            case OpenedWhat.Reward: return await SelectRewardAsync(c, step, host, opened.Owner, opened.RewardType, null, opened.SetId, opened.Position, wait: false);
            case OpenedWhat.Chest:
                c.Log.Line($"#{step.Record.Index} step {step.Number}: {c.PlayerLabel(opened.Owner)} opens their chest");
                host.Deliver(new TreasureChestOpenedMessage { Location = Location }, opened.Owner);
                return true;
            default:
                c.Diverge(step, opened.Describe(), "this Cairn Playback does not know how to open it");
                return false;
        }
    }

    /// <summary>
    /// The watched player's Crystal Sphere: their clicks never left their machine, so the tape has only the items they
    /// uncovered (their <c>CrystalSphereRewardsMessage</c>). Those become the local sphere's result, and the game offers
    /// them as it does when the sphere is finished; the board on screen does not show the clicks.
    /// </summary>
    private static async Task<bool> FinishLocalSphereAsync(ReplayController c, ReplayStep step, CrystalSphereRewardsMessage message)
    {
        ulong me = ReplayController.Me?.NetId ?? 0;
        c.SetWaiting("Waiting for the Crystal Sphere");
        if (!await c.WaitUntilAsync(() => Spheres.TryGetValue(me, out var s) && !s.IsFinished, 15))
        {
            c.Diverge(step, "Crystal Sphere", "the game has no Crystal Sphere open");
            return false;
        }
        var sphere = Spheres[me];
        if (SphereRevealed?.GetValue(sphere) is not List<CrystalSphereItem> revealed
            || SphereCompletion?.GetValue(sphere) is not TaskCompletionSource completion
            || GameBuild.SphereOwner(sphere) is not { } owner)
        {
            c.Diverge(step, "Crystal Sphere", "this game build's Crystal Sphere cannot be finished from the tape");
            return false;
        }
        revealed.Clear();
        revealed.AddRange(message.rewards.Select(r => CrystalSphereItem.FromSerializable(r, owner)));
        c.Log.Line($"#{step.Record.Index} step {step.Number}: Crystal Sphere finished with the {revealed.Count} recorded item(s)");
        completion.TrySetResult();
        return true;
    }

    private static readonly FieldInfo? PageIndex = typeof(MegaCrit.Sts2.Core.Multiplayer.Game.EventSynchronizer).GetField("_pageIndex", Any);

    /// <summary>The step is a vote in a shared event that came after its page was over, the player's second there
    /// (<see cref="ReplayScript.IsLateVote"/>): the recording's game ignored it, and so does the replay. The page now up can have
    /// an option at the same place.</summary>
    internal static bool IsLateVote(ReplayController c, ReplayStep step)
    {
        if (ReplayHostService.Current == null || c.Cursor >= c.Script.Steps.Count || !ReferenceEquals(c.Script.Steps[c.Cursor].Record, step.Record)) return false;
        var sync = RunManager.Instance.EventSynchronizer;
        try { if (!sync.IsShared) return false; }
        catch (InvalidOperationException) { return false; }   // no event
        if (PageIndex?.GetValue(sync) is not uint live || !c.Script.IsLateVote(c.Cursor, live, c.SharedVotePage)) return false;
        c.Log.Line($"#{step.Record.Index} step {step.Number}: {c.PlayerLabel(ReplayScript.OwnerOf(step.Record) ?? 0)} voted again after the vote was decided: ignored, as the game did.");
        return true;
    }

    /// <summary>An event option: <c>OptionIndexChosenMessage</c>, or a vote in a shared event.</summary>
    private static bool EventOption(ReplayController c, ReplayStep step, ReplayHostService host, AuxRecord aux)
    {
        string key = aux.Data2Text?.Split('|')[0] ?? "";
        // An ancient's dialogue lines are clicked on each player's own screen; nothing is sent for them.
        if (key.Contains(".dialogue.", StringComparison.Ordinal))
        {
            c.Log.Line($"#{aux.Index} step {step.Number}: {c.PlayerLabel(aux.Owner)} reads dialogue {key} (nothing to send)");
            return true;
        }
        if (aux.OptionIndex is not { } index)
        {
            c.Diverge(step, "event option", "the record has no option index");
            return false;
        }
        var sync = RunManager.Instance.EventSynchronizer;
        bool shared;
        try { shared = sync.IsShared; }
        catch (InvalidOperationException)
        {
            c.Diverge(step, "event option", "no event is in progress");
            return false;
        }
        if (shared)
        {
            if (IsLateVote(c, step)) return true;
            uint page = PageIndex?.GetValue(sync) as uint? ?? 0;
            c.Log.Line($"#{aux.Index} step {step.Number}: {c.PlayerLabel(aux.Owner)} votes for {key} (option {index}, page {page})");
            host.Deliver(new VotedForSharedEventOptionMessage { optionIndex = (uint)index, pageIndex = page, location = Location }, aux.Owner);
        }
        else
        {
            c.Log.Line($"#{aux.Index} step {step.Number}: {c.PlayerLabel(aux.Owner)} chooses {key} (option {index})");
            host.Deliver(new OptionIndexChosenMessage { type = OptionIndexType.Event, optionIndex = (uint)index, location = Location }, aux.Owner);
        }
        return true;
    }

    /// <summary>
    /// The room is left while another player is watched: the recording player's own skip of their unused rest-site options
    /// is on no record (their game sent it), and the game waits for every player's rest site before it goes on. Sent once
    /// the options they did choose in this room are done (0.37.0; 780RCDWGJ94Z floor 4, where both players skipped).
    /// </summary>
    internal static async Task SkipRecordingPlayersRestAsync(ReplayController c, ReplayHostService host, ulong owner)
    {
        await AwaitRestOptionsDoneAsync(c, owner);
        if (RunManager.Instance.RestSiteSynchronizer.GetOptionsForPlayer(owner).Count == 0) return;
        c.Log.Line($"{c.PlayerLabel(owner)} leaves the rest site with options unused: skipped, as their game did.");
        host.Deliver(new RestSiteSkippedMessage { Location = Location }, owner);
    }

    /// <summary>
    /// Waits until the rest-site options the tape has of this player in this room, up to the current step, are done in the
    /// game. A tape writes an option once it is done, so what comes after it found its effect (780RCDWGJ94Z, 9DW7SEPGPVPS: the
    /// room left right after a Smith, the card not upgraded yet).
    /// </summary>
    internal static async Task AwaitRestOptionsDoneAsync(ReplayController c, ulong owner)
    {
        int chosen = 0;
        for (int i = Math.Min(c.Cursor, c.Script.Steps.Count - 1); i >= 0; i--)
        {
            var s = c.Script.Steps[i];
            if (s.Role is StepRole.Discarded or StepRole.ResumeEcho) continue;
            if (s.Record is BoundaryRecord { Type: BoundaryType.RoomEnter }) break;
            if (s.Record is AuxRecord { AuxType: AuxRecord.RestOption } aux && aux.Owner == owner) chosen++;
        }
        int Done() => RunManager.Instance.DebugOnlyGetState()?.CurrentMapPointHistoryEntry?.GetEntry(owner).RestSiteChoices.Count ?? 0;
        if (Done() >= chosen) return;
        c.SetWaiting($"Waiting for {c.PlayerLabel(owner)}'s rest site option to finish");
        // An option can offer rewards (a Heal with Dream Catcher or Tiny Mailbox) and is done once the player has left their screen.
        // What they took comes before this on the tape, so what is still there they left (0.50.0; every skipped one waited 10 s).
        NRewardsScreen? Left() => owner == ReplayController.Me?.NetId && NOverlayStack.Instance?.Peek() is NRewardsScreen up
            && UiDriver.CanLeave(up) ? up : null;
        await c.WaitUntilAsync(() => Done() >= chosen || Left() != null, 10);
        if (Done() >= chosen || Left() is not { } rewards) return;
        c.Log.Line("Leaving the rest site option's rewards: the rest was skipped.");
        UiDriver.Leave(rewards);
        await c.WaitUntilAsync(() => Done() >= chosen, 10);
    }

    /// <summary>A rest-site option, by its index among that player's options.</summary>
    private static async Task<bool> RestOptionAsync(ReplayController c, ReplayStep step, ReplayHostService host, OpenedRecord opened)
    {
        string option = opened.Which;
        var sync = RunManager.Instance.RestSiteSynchronizer;
        int Index()
        {
            var options = sync.GetOptionsForPlayer(opened.Owner);
            for (int i = 0; i < options.Count; i++) if (options[i].OptionId == option) return i;
            return -1;
        }
        c.SetWaiting($"Waiting for {c.PlayerLabel(opened.Owner)}'s rest site option {option}");
        if (!await c.WaitUntilAsync(() => Index() >= 0, 15))
        {
            c.Diverge(step, "rest site", $"{c.PlayerLabel(opened.Owner)} has no rest option {option}");
            return false;
        }
        int index = Index();
        c.Log.Line($"#{opened.Index} step {step.Number}: {c.PlayerLabel(opened.Owner)} chooses rest option {option} (option {index})");
        host.Deliver(new OptionIndexChosenMessage { type = OptionIndexType.RestSite, optionIndex = (uint)index, location = Location }, opened.Owner);
        return true;
    }

    private static readonly MethodInfo? RewardStateFor =
        typeof(MegaCrit.Sts2.Core.Multiplayer.Game.RewardsSetSynchronizer).GetMethod("GetRewardStateForPlayer", Any);

    /// <summary>The rewards set the player is looking at (the top of their stack in the game's synchronizer), or null.</summary>
    internal static RewardsSet? CurrentRewardsSet(Player player)
    {
        try
        {
            var state = RewardStateFor?.Invoke(RunManager.Instance.RewardsSetSynchronizer, new object[] { player });
            if (state?.GetType().GetField("rewardsStack", Any)?.GetValue(state) is not IList stack || stack.Count == 0) return null;
            var top = stack[stack.Count - 1];
            return top?.GetType().GetField("set", Any)?.GetValue(top) as RewardsSet;
        }
        catch { return null; }
    }

    // The sets themselves, not their IDs: a resume starts the IDs at 0 again (0.40.9).
    private static readonly HashSet<RewardsSet> SkippedSets = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// A reward claim of the recording player's: a gold, potion, relic or special-card reward taken, or a skipped reward,
    /// which is the player leaving the set (<c>RewardSetSkippedMessage</c>, once per set). A tape has one such record for each
    /// reward left behind, one right after the other: the first left the set, and the others find it gone (0.40.9; each waited
    /// 10 s for rewards that had closed).
    /// </summary>
    private static async Task<bool> RewardClaimAsync(ReplayController c, ReplayStep step, ReplayHostService host, RewardClaimRecord claim)
    {
        ulong owner = claim.Owner ?? 0;
        if (!claim.Skipped) return await SelectRewardAsync(c, step, host, owner, claim.Type, claim.Model, claim.SetId, claim.Position, wait: true);
        string who = c.PlayerLabel(owner);
        var player = RunManager.Instance.DebugOnlyGetState()?.GetPlayer(owner);
        if (player != null && CurrentRewardsSet(player) == null && c.Cursor > 0 && c.Cursor <= c.Script.Steps.Count
            && c.Script.Steps[c.Cursor - 1].Record is RewardClaimRecord { Skipped: true } before && before.Owner == claim.Owner) return true;
        c.SetWaiting($"Waiting for {who}'s rewards");
        if (player == null || !await c.WaitUntilAsync(() => CurrentRewardsSet(player) != null, 10))
        {
            c.Log.Line($"#{claim.Index} step {step.Number}: {who} skips {claim.Type}, but has no rewards open (nothing to send)");
            return true;
        }
        var set = CurrentRewardsSet(player)!;
        if (!SkippedSets.Add(set)) return true;
        c.Log.Line($"#{claim.Index} step {step.Number}: {who} leaves rewards set {set.Id}");
        host.Deliver(new RewardSetSkippedMessage { setId = set.Id, location = Location }, owner);
        return true;
    }

    /// <summary>
    /// A reward selected by the recording player, as <c>RewardSelectedMessage</c>: the one at the recorded set and position
    /// while it is their current set and unselected, else the first unselected one of its kind there. With
    /// <paramref name="wait"/> it is waited for until taken, as it is taken asynchronously: a map vote right after could leave
    /// the room first (UKZK8EKNGQ67's joiner tape watched as the host in the old world). A reward that asks for a pick is
    /// waited for at its claim (<see cref="ReplayController.AwaitRewardTakenAsync"/>).
    /// </summary>
    private static async Task<bool> SelectRewardAsync(ReplayController c, ReplayStep step, ReplayHostService host, ulong owner, RewardType type,
        string? model, int? setId, int? position, bool wait)
    {
        string who = c.PlayerLabel(owner);
        if (RunManager.Instance.DebugOnlyGetState()?.GetPlayer(owner) is not { } player)
        {
            c.Diverge(step, "rewards", $"{who} is not in the replayed run");
            return false;
        }
        int Index()
        {
            if (CurrentRewardsSet(player) is not { } set) return -1;
            bool Is(int i) => !set.Rewards[i].SuccessfullySelected && UiDriver.Matches(set.Rewards[i], type, model);
            if (set.Id == setId && position is { } at && at >= 0 && at < set.Rewards.Count && Is(at)) return at;
            for (int i = 0; i < set.Rewards.Count; i++) if (Is(i)) return i;
            return -1;
        }
        c.SetWaiting($"Waiting for {who}'s {type} reward");
        if (!await c.WaitUntilAsync(() => Index() >= 0, 15))
        {
            var offered = CurrentRewardsSet(player)?.Rewards.Select(r => r.GetType().Name) ?? Array.Empty<string>();
            c.Diverge(step, "rewards", $"{who} has no {type} reward {model} to take (offered: {string.Join(", ", offered)})");
            return false;
        }
        var current = CurrentRewardsSet(player)!;
        int index = Index();
        c.Log.Line($"#{step.Record.Index} step {step.Number}: {who} {(wait ? "takes" : "opens")} {type} {model} (set {current.Id}, reward {index})");
        // A potion clicked with a full belt: the game leaves it on offer, so there is nothing to wait for (0.50.10; 5 s each before).
        bool refused = current.Rewards[index] is MegaCrit.Sts2.Core.Rewards.PotionReward && !player.HasOpenPotionSlots;
        if (refused) c.Log.Line($"#{step.Record.Index}: {who}'s potion belt is full; the potion stays on offer.");
        else c.RewardOpened(owner, current.Rewards[index]);
        host.Deliver(new RewardSelectedMessage { setId = current.Id, rewardIndex = index, location = Location }, owner);
        if (refused) return true;
        if (wait) await c.AwaitTeammatesRewardAsync(step, owner);
        return true;
    }

    /// <summary>The recording player's Lord's Parasol bought this while another player is watched. Their game alone buys where shops
    /// are not synchronized, and tells the others of each; elsewhere every game does.</summary>
    internal static void TeammateBoughtByItself(ReplayController c, ReplayStep step, ShopBuyRecord buy)
    {
        if (Cairn.Mods.GameHas.ShopSync || ReplayHostService.Current is not { } host || buy.Owner is not { } owner || owner != c.Script.RecordingPlayerId) return;
        if (RunManager.Instance.DebugOnlyGetState()?.GetPlayer(owner) is not { } player || Cairn.Mods.Shops.InventoryFor(player) is not { } stock
            || UiDriver.RecordedSlot(stock, buy) is not { } entry || !BuyersMessages.Deliver(host, entry, owner, free: true))
        {
            c.Diverge(step, "shop", $"{c.PlayerLabel(owner)}'s {buy.EntryKind} {buy.Model} is not in their shop", pause: false);
            return;
        }
        c.Log.Line($"#{buy.Index} step {step.Number}: {c.PlayerLabel(owner)}'s game bought by itself: {buy.EntryKind} {buy.Model}");
    }

    /// <summary>The purchase opened at this step was made: the tape has it before the buyer's next opening and the room's end.</summary>
    private static bool WentThrough(ReplayController c, ReplayStep step, OpenedRecord buy)
    {
        foreach (var s in c.Script.Steps.SkipWhile(s => !ReferenceEquals(s, step)).Skip(1))
            switch (s.Record)
            {
                case AuxRecord { AuxType: AuxRecord.ShopPurchase } made when made.Owner == buy.Owner && made.DataText == buy.Model: return true;
                case OpenedRecord next when next.Owner == buy.Owner: return false;
                case BoundaryRecord { Type: BoundaryType.RoomExit }: return false;
            }
        return false;
    }

    /// <summary>A purchase, as <c>MerchantEntryPurchasedMessage</c> with the entry's ID in that player's own shop.</summary>
    private static async Task<bool> PurchaseAsync(ReplayController c, ReplayStep step, ReplayHostService host, OpenedRecord buy)
    {
        ulong owner = buy.Owner;
        var player = RunManager.Instance.DebugOnlyGetState()?.GetPlayer(owner);
        string who = c.PlayerLabel(owner);
        MegaCrit.Sts2.Core.Entities.Merchant.MerchantEntry? entry = null;
        c.SetWaiting($"Waiting for {who}'s shop");
        bool found = player != null && await c.WaitUntilAsync(() =>
        {
            var inventory = Cairn.Mods.Shops.InventoryFor(player);
            entry = inventory == null ? null : buy.ShopKind != null ? UiDriver.FindEntry(inventory, buy)
                : GameBuild.BlitzEntries(inventory).FirstOrDefault(e => e.IsStocked && e.GetType().Name == buy.Which);
            return entry != null;
        }, 15);
        if (!found)
        {
            c.Diverge(step, "shop", $"{who} has no {buy.Which} {buy.Model} for sale");
            return false;
        }
        c.Log.Line($"#{buy.Index} step {step.Number}: {who} opens shop entry {buy.Which} {buy.Model}");
        if (!Cairn.Mods.GameHas.ShopSync && buy.ShopKind != ShopEntryKind.CardRemoval && !WentThrough(c, step, buy))
        {
            c.Log.Line($"#{buy.Index} step {step.Number}: it did not go through (no room for it), and their game told nobody.");
            return true;
        }
        if (ShopPurchases.Deliver(host, entry!, owner)) return true;
        c.Diverge(step, "shop", $"this game has no message for {who}'s purchase of {buy.Which} {buy.Model}");
        return false;
    }

    /// <summary>Forgets what was sent in an earlier replay.</summary>
    public static void Reset()
    {
        SkippedSets.Clear();
        Spheres.Clear();
    }

    // ------------------------------------------------------------ the watched player's own messages through the screens

    public static async Task<bool> PerformLocalMessageAsync(ReplayController c, ReplayStep step, NetMessageRecord record, DecodedMessage? decoded)
    {
        if (decoded is not { Ok: true, Message: { } message })
        {
            c.Diverge(step, record.TypeName, $"payload does not decode in this build: {decoded?.Error}");
            return false;
        }
        // Done before the recording game was in the shop: it stands right behind the entry, the shop may open a moment later.
        if (record.Deferred && !Cairn.Mods.GameHas.ShopSync && BuyersMessages.Is(message)) await c.WaitUntilAsync(() => UiDriver.Inventory() != null, 15);
        switch (message)
        {
            case var _ when GameBuild.IsLeavingRoom(message):
                // Leaving a rest site with options unused, or a shop: their game sends this by itself as they leave, and so does this one.
                return true;
            case OptionIndexChosenMessage chosen:
                return await UiDriver.ChooseEventOptionAsync(c, step, null, (int)chosen.optionIndex, null);
            case VotedForSharedEventOptionMessage when IsLateVote(c, step):
                return true;
            case VotedForSharedEventOptionMessage vote:
                return await UiDriver.ChooseEventOptionAsync(c, step, null, (int)vote.optionIndex, null);
            case CrystalSphereRewardsMessage sphere:
                return await FinishLocalSphereAsync(c, step, sphere);
            case var _ when !Cairn.Mods.GameHas.ShopSync && BuyersMessages.Is(message) && UiDriver.Inventory() != null:
                return await BuyersMessages.PerformAsync(c, step, message);
            default:
                c.Diverge(step, record.TypeName, "the replayer cannot perform this decision of the watched player yet; do it by hand and press Skip");
                return false;
        }
    }
}

/// <summary>Keeps each player's Crystal Sphere as it is built (see <see cref="CoopView"/>), during a replay only.</summary>
[HarmonyLib.HarmonyPatch(typeof(CrystalSphereMinigame), HarmonyLib.MethodType.Constructor,
    typeof(Player), typeof(MegaCrit.Sts2.Core.Random.Rng), typeof(int))]
internal static class CrystalSphereCapture
{
    [HarmonyLib.HarmonyPostfix]
    public static void Postfix(CrystalSphereMinigame __instance)
    {
        if (ReplayController.Active != null) CoopView.SphereBuilt(__instance);
    }
}

/// <summary>
/// The local player's game has said that they leave the rest site or shop, and the action that moves the party waits there for
/// every other player's word. Known by that action: a rest site is off the room stack by then, a shop is not.
/// </summary>
internal static class RoomLeaving
{
    private static readonly WeakReference<MegaCrit.Sts2.Core.GameActions.GameAction?> Move = new(null);

    public static void Said() => Move.SetTarget(RunManager.Instance.ActionExecutor.CurrentlyRunningAction);

    public static bool Waits => RunManager.Instance.ActionExecutor is { IsRunning: true, CurrentlyRunningAction: { } running }
        && Move.TryGetTarget(out var move) && ReferenceEquals(move, running);
}

/// <summary>The local player leaves a rest site: the recording player's skip goes with it when another player is watched.</summary>
[HarmonyLib.HarmonyPatch(typeof(MegaCrit.Sts2.Core.Multiplayer.Game.RestSiteSynchronizer), "BeforeLocalRestSiteExited")]
internal static class RecordingPlayersRestSkip
{
    private static void Postfix()
    {
        RoomLeaving.Said();
        if (ReplayHostService.Current is not { } host || ReplayController.Active is not { Script.ViewsAnotherPlayer: true } replay
            || replay.Script.RecordingPlayerId is not { } owner) return;
        MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(CoopView.SkipRecordingPlayersRestAsync(replay, host, owner));
    }
}
