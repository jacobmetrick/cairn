using System.Runtime.CompilerServices;
using Cairn.Tape;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Actions;
using MegaCrit.Sts2.Core.Entities.Models;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Entities.TreasureRelicPicking;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace CairnRecorder;

// Game events and hooks (Patches.cs): the meaning-level records, ported from cairn-old-spgn's RecordingSession.
internal sealed partial class RecordingSession
{
    private sealed record RngSnapshot(Dictionary<int, long> Run, Dictionary<ulong, IReadOnlyDictionary<int, long>> Players);

    private RngSnapshot? _wonRng;

    // Records the checkpoint being written brings along (mod state), written right after it.
    private readonly List<CborValue> _afterCheckpoint = new();

    private void OnRoomEntered() => WriteBoundary(BoundaryType.RoomEnter, includeRng: true);

    private void OnRoomExited() => WriteBoundary(BoundaryType.RoomExit, includeRng: false);

    private void OnActEntered() => WriteBoundary(BoundaryType.ActEnter, includeRng: true);

    private void OnCombatSetUp(CombatState combat)
    {
        _wonRng = null;
        WriteBoundary(BoundaryType.CombatStart, includeRng: true, combat?.Encounter?.Id.ToString());
    }

    /// <summary>
    /// A won combat, just before <c>CombatWon</c> (whose handlers may roll the rewards at once): the combat end's RNG
    /// counters are taken here, so they do not depend on the speed setting (the old recorder's reasoning, kept).
    /// </summary>
    public void OnCombatWinning() => Guarded("combat won", () => _wonRng = new RngSnapshot(GameFacts.RunRng(_state), GameFacts.PlayerRng(_state)));

    private void OnCombatEnded(CombatRoom _)
    {
        var rng = _wonRng;
        _wonRng = null;
        WriteBoundary(BoundaryType.CombatEnd, includeRng: true, rng: rng);
    }

    private void OnTurnStarted(CombatState _) => WriteBoundary(BoundaryType.TurnStart, includeRng: false);

    private void OnBeforeActionExecuted(GameAction action) => Guarded("action", () =>
    {
        // Also called when an action resumes after a player choice; record only its first start.
        if (action.State != GameActionState.WaitingForExecution) return;
        if (_onActionCancelled != null) action.BeforeCancelled -= _onActionCancelled;
        if (action.Id is { } id) _actionOwners[id] = action.OwnerId;
        if (!action.RecordableToReplay)
        {
            Emit(Records.MakeAux(Records.AuxHookAction, action.OwnerId, gameActionId: action.Id,
                hookId: (action as GenericHookGameAction)?.HookId, actionType: action.ActionType.ToString()));
            EmitEarlyResume(action);
            return;
        }
        INetAction net = action.ToNetAction();
        var bytes = Serialize(net);
        var input = TakeRequest(action);
        long? enqueued = action.Id is { } aid && _enqueuedAt.Remove(aid, out long at) ? at : null;
        Emit(Records.MakeAction(net.ToId(), action.OwnerId, bytes, net.GetType().Name, action.Id), input, input == null ? enqueued : null);
        CheckRoundTrip(net.GetType(), bytes);
        EmitEarlyResume(action);
    });

    /// <summary>Resumes that came before their action ran here (by its ID), with the ID the resume takes (1.21.2).</summary>
    private readonly Dictionary<uint, uint> _earlyResumes = new();

    private void EmitEarlyResume(GameAction action)
    {
        if (action.Id is not { } id || !_earlyResumes.Remove(id, out uint resumeId)) return;
        _actionOwners[resumeId] = action.OwnerId;
        Emit(Records.MakeAux(Records.AuxActionResumed, action.OwnerId, gameActionId: id));
    }

    /// <summary>The local player's request for this action, if it was theirs: the same object, or the oldest of its type.</summary>
    private TapeClock.Input? TakeRequest(GameAction action)
    {
        if (_requests.Count == 0 || action.OwnerId != GameFacts.LocalOwner(_state)) return null;
        int i = _requests.FindIndex(r => ReferenceEquals(r.Action, action));
        // On a co-op client the action comes back from the host as a new object of the same type.
        if (i < 0) i = _requests.FindIndex(r => r.Type == action.GetType());
        if (i < 0) return null;
        var input = _requests[i].Input;
        _requests.RemoveAt(i);
        return input;
    }

    /// <summary>
    /// The local player asked for an action (<c>ActionQueueSynchronizer.RequestEnqueue</c>: a card play, a potion, the
    /// end of the turn, a map move, a relic pick). On a co-op client the action reaches the queue only after the host's
    /// echo, so its input moment is taken here, not at the enqueue (spec 5.13).
    /// </summary>
    public void OnActionRequested(GameAction action) => Guarded("action request", () =>
    {
        // A request held during the enemies' turn is requested again at the player's turn; the first one is the input.
        if (_requests.Any(r => ReferenceEquals(r.Action, action))) return;
        if (_requests.Count >= 64) _requests.RemoveAt(0);
        _requests.Add((action, action.GetType(), _clock.TakeInput()));
    });

    /// <summary>
    /// An action finished. When it was the local player's or no player's (the game's own), the game is ready for the
    /// local player again; a teammate's does not wait on them.
    /// </summary>
    private void OnAfterActionExecuted(GameAction action) => Guarded("action finished", () =>
    {
        ulong owner = action.OwnerId;
        if (owner == GameFacts.LocalOwner(_state) || !_state.Players.Any(p => p.NetId == owner)) _clock.MarkReady();
    });

    /// <summary>A screen opened or closed, or the map opened for the next move: the game now waits on the local player.</summary>
    public void MarkReady() => Guarded("ready", () => _clock.MarkReady());

    /// <summary>An action paused for its owner's choice: a ready moment when the owner is the local player.</summary>
    public void OnChoiceOffered(ulong owner) => Guarded("choice offered", () =>
    {
        if (owner == GameFacts.LocalOwner(_state)) _clock.MarkReady();
    });

    /// <summary>The game's pause flag changed (<c>RunManager.IsPaused</c>, the pause menu).</summary>
    public void OnPausedChanged(bool paused) => Guarded("pause", () => _clock.SetPaused(paused));

    private void OnFocusChanged(bool focused) => Guarded("focus", () => _clock.SetUnfocused(!focused));

    /// <summary>
    /// <c>PlayerCmd.EndTurn</c> called before it changes anything. With no game action running, the local player's turn
    /// ends without an <c>EndPlayerTurnAction</c>, so no Action record holds it: an <c>end_turn</c> Aux does (spec 5.7).
    /// A call from inside an action (Void Form, a death, the end-turn action itself) replays with that action, and one
    /// that changes nothing (the turn already ended, a dead player) is skipped. Seen with a tool that ended every turn
    /// this way: the replay waited at the first turn for an end that the tape never held.
    /// </summary>
    public void RecordDirectEndTurn(Player player, bool canBackOut) => Guarded("direct end turn", () =>
    {
        if (player == null || !LocalContext.IsMe(player) || player.Creature.IsDead) return;
        var combat = CombatManager.Instance;
        if (!combat.IsInProgress || combat.IsPlayerReadyToEndTurn(player)) return;
        if (_executor?.CurrentlyRunningAction != null) return;
        Emit(Records.MakeEndTurn(player.NetId, player.PlayerCombatState?.TurnNumber ?? 0, canBackOut), _clock.TakeInput());
    });

    private void OnActionEnqueued(GameAction action) => Guarded("action enqueued", () =>
    {
        if (action.Id is { } id) _enqueuedAt[id] = _clock.NowMs;
        // An action that gets an ID and is cancelled before it runs (E18): only action_cancelled records its ID.
        _onActionCancelled ??= OnActionCancelled;
        action.BeforeCancelled += _onActionCancelled;
    });

    private void OnActionCancelled(GameAction action) => Guarded("action cancelled", () =>
    {
        if (_onActionCancelled != null) action.BeforeCancelled -= _onActionCancelled;
        if (action.Id is not { } id) return;
        _enqueuedAt.Remove(id);
        Emit(Records.MakeAux(Records.AuxActionCancelled, action.OwnerId, data: action.GetType().Name, gameActionId: id,
            actionType: action.ActionType.ToString()));
    });

    /// <summary>
    /// An action resumed after a player choice. The resume takes the next action ID (<c>ResumeActionWithoutSynchronizing</c>
    /// raises this event, then increments the counter). A choice reserved inside this action that no player made was
    /// settled by the game itself: its ChoiceReserved record (kind 21) goes first.
    /// <para>In co-op the host can be ahead: its resume of an action arrives while that action still waits to run here. Then the
    /// record is written right after the action's (1.21.2; before, it came first and named the local player).</para>
    /// </summary>
    private void OnActionResumed(uint actionId) => Guarded("action resumed", () =>
    {
        uint resumeId = RunManager.Instance.ActionQueueSet.NextActionId;
        foreach (var kv in _reserved.Where(kv => kv.Value == actionId).ToList())
        {
            _reserved.Remove(kv.Key);
            Emit(Records.MakeChoiceReserved(kv.Key.Owner, kv.Key.Id, actionId, resumeId));
        }
        if (!_actionOwners.TryGetValue(actionId, out var owner))
        {
            _earlyResumes[actionId] = resumeId;
            return;
        }
        // The action goes on under the new ID, and may ask again.
        _actionOwners[resumeId] = owner;
        Emit(Records.MakeAux(Records.AuxActionResumed, owner, gameActionId: actionId));
    });

    /// <summary><c>PlayerChoiceSynchronizer.ReserveChoiceId</c>: remembered until its Choice comes (kind 21 otherwise).</summary>
    public void OnChoiceReserved(Player player, uint choiceId) => Guarded("choice reserved", () =>
        _reserved[(player.NetId, choiceId)] = _executor?.CurrentlyRunningAction?.Id);

    /// <summary>
    /// Reservations that never got a choice and were not settled inside an action (out of combat: a screen left without
    /// a pick): written before the next checkpoint and at the run's end, without action IDs.
    /// </summary>
    private void FlushReserved()
    {
        foreach (var kv in _reserved.OrderBy(kv => kv.Key.Id).ToList())
        {
            if (kv.Value != null && _state.Players.Count > 0 && CombatManager.Instance.IsInProgress) continue;
            _reserved.Remove(kv.Key);
            Emit(Records.MakeChoiceReserved(kv.Key.Owner, kv.Key.Id, kv.Value, null));
        }
    }

    /// <summary><c>RewardsSetSynchronizer.BeginRewardsSet</c>: the ID it is about to give the set (kind 22), empty sets included.</summary>
    public void OnRewardSetBegun(RewardsSetSynchronizer sync, RewardsSet set) => Guarded("reward set", () =>
    {
        var player = set.Player;
        int slot = player != null ? _state.GetPlayerSlotIndex(player.NetId) : 0;
        var next = sync.GetNextRewardIds().ToList();
        if (slot < 0 || slot >= next.Count) return;
        Emit(Records.MakeRewardSetBegun(player?.NetId ?? GameFacts.LocalOwner(_state), next[slot]));
    });

    private void OnPlayerChoiceReceived(Player player, uint choiceId, NetPlayerChoiceResult result) => Guarded("choice", () =>
    {
        _reserved.Remove((player.NetId, choiceId));
        CoverModScreens(player.NetId);
        var bytes = Serialize(result);
        Emit(Records.MakeChoice(choiceId, player.NetId, bytes, (int)result.type, GameFacts.CurrentEventPage(_state)), LocalInput(player.NetId));
        CheckRoundTrip(typeof(NetPlayerChoiceResult), bytes);
        if (player.NetId != GameFacts.LocalOwner(_state)) ObserveTeammateChoice(player.NetId, choiceId, result);
        else ObserveChoice(player.NetId, result);
    });

    private bool HasPendingReward(ulong owner) => _pendingCardRewards.ContainsKey(owner) || _pendingDeckRewards.ContainsKey(owner);

    private void ObserveTeammateChoice(ulong owner, uint choiceId, NetPlayerChoiceResult result)
    {
        if (_pendingChoiceIds.TryGetValue(owner, out uint expected) && HasPendingReward(owner))
        {
            if (choiceId == expected)
            {
                ObserveChoice(owner, result);
                if (HasPendingReward(owner)) _pendingChoiceIds[owner] = expected + 1;
                else _pendingChoiceIds.Remove(owner);
                return;
            }
            if (choiceId > expected)
            {
                _pendingCardRewards.Remove(owner);
                _pendingDeckRewards.Remove(owner);
                _pendingChoiceIds.Remove(owner);
            }
        }
        if (!HasPendingReward(owner)) _earlyChoices[(owner, choiceId)] = result;
        ObserveChoice(owner, result);
    }

    private void ObserveChoice(ulong owner, NetPlayerChoiceResult result)
    {
        if (result.type == PlayerChoiceType.DeckCard)
        {
            var indices = DeckIndices(owner);
            indices.Clear();
            if (result.deckCards != null)
                foreach (var deckCard in result.deckCards) indices.Add((int)deckCard.DeckIndex);
            if (_pendingDeckRewards.TryGetValue(owner, out var deckReward) && indices.Count > 0)
            {
                _pendingDeckRewards.Remove(owner);
                Emit(Claim(deckReward, DeckRewardType(deckReward), owner, deckIndices: indices));
                indices.Clear();
            }
            return;
        }
        if (TakeCardClaim(owner, result) is { } claim) Emit(claim);
    }

    /// <summary>The claim of the pending card reward this index choice completes (a card picked), taken off the pending ones.</summary>
    private CborValue? TakeCardClaim(ulong owner, NetPlayerChoiceResult result)
    {
        if (result.type != PlayerChoiceType.Index || !_pendingCardRewards.TryGetValue(owner, out var reward)) return null;
        int index = result.indexes is { Count: > 0 } list ? list[0] : -1;
        if (CardRewardCards?.GetValue(reward) is not List<CardCreationResult> cards || index < 0 || index >= cards.Count) return null;
        _pendingCardRewards.Remove(owner);
        return cards[index]?.Card is { } card ? Claim(reward, RewardCard, owner, card.Id.ToString(), card.CurrentUpgradeLevel > 0) : null;
    }

    /// <summary>A reward's set ID and its position among the set's rewards when it was selected (RewardClaim keys 10 and 11).</summary>
    private sealed record RewardSlot(int SetId, int Position);

    private readonly ConditionalWeakTable<Reward, RewardSlot> _rewardSlots = new();

    /// <summary>
    /// <c>RewardsSetSynchronizer.SelectRewardForPlayer(state, reward)</c>, every player's (the local one's from
    /// <c>SelectLocalReward</c>, a teammate's from their message): the slot is noted, then the selection recorded.
    /// </summary>
    public void OnRewardSelecting(Reward reward, RewardsSet? set)
    {
        Guarded("reward slot", () =>
        {
            if (set != null && set.Rewards.IndexOf(reward) is var position and >= 0)
                _rewardSlots.AddOrUpdate(reward, new RewardSlot(set.Id, position));
        });
        if (OwnerOf(reward) is { } owner && owner != GameFacts.LocalOwner(_state)) RecordRemoteRewardSelected(reward);
        else RecordRewardSelected(reward);
    }

    private CborValue Claim(Reward reward, int type, ulong owner, string? model = null, bool? upgraded = null, bool skipped = false,
        int? gold = null, IReadOnlyList<int>? deckIndices = null)
    {
        _rewardSlots.TryGetValue(reward, out var slot);
        return Records.MakeRewardClaim(reward.RewardsSetIndex, type, owner, model, upgraded, skipped, gold, deckIndices, slot?.SetId, slot?.Position);
    }

    /// <summary>
    /// A player opens something (kind 19, spec 5.7), before anything it asks or does, with their next choice ID. The click is
    /// this record's input: what came of it (a purchase, a claim, the option) is written later, without one.
    /// </summary>
    private void WriteOpened(ulong owner, int what, string? which, string? model = null, int? position = null, int? setId = null, int? price = null)
    {
        int slot = _state.GetPlayerSlotIndex(owner);
        // The game's list is empty until a player's first choice reserves an ID: then the next one is 0.
        uint? next = _choices?.ChoiceIds is { } ids && slot >= 0 ? slot < ids.Count ? ids[slot] : 0 : null;
        Emit(Records.MakeOpened(owner, what, which, model, position, setId, next, price), LocalInput(owner));
    }

    private void OnRestSiteOptionOpened(RestSiteOption option, ulong playerId) => Guarded("rest option opened", () =>
        WriteOpened(playerId, Records.OpenedRest, option?.OptionId ?? ""));

    /// <summary>A player's chest opens (<c>OneOffSynchronizer.DoTreasureRoomRewards</c>), before its gold.</summary>
    public void OnChestOpening(Player player) => Guarded("chest opened", () => WriteOpened(player.NetId, Records.OpenedChest, null));

    private void OnRestSiteOptionChosen(RestSiteOption option, bool chosen, ulong playerId) => Guarded("rest option", () =>
    {
        if (option == null) return;
        if (chosen) WriteAux(Records.AuxRestOption, playerId, option.OptionId);
        var indices = DeckIndices(playerId);
        Emit(Records.MakeRestOption(option.OptionId ?? "", indices, chosen, playerId));
        indices.Clear();
    });

    private void OnRelicsAwarded(List<RelicPickingResult> results, bool _) => Guarded("treasure relic", () =>
    {
        if (results == null) return;
        foreach (var r in results)
            WriteAux(Records.AuxTreasureRelic, r.player?.NetId ?? GameFacts.LocalOwner(_state), r.relic?.Id.ToString() ?? "", r.type.ToString());
    });

    private int _checksumsLeftOut;

    /// <summary>
    /// A state checksum (kind 7). The game's value covers the players' net IDs, so it is computed again over the same state
    /// with stand-ins (format spec 5.14), which is what a replay with stand-ins computes; the game's own value is never
    /// written (an ID can be worked back from it). One that can't be (an ID left in a text of the state) is left out.
    /// </summary>
    private void OnChecksumGenerated(NetChecksumData data, string context, NetFullCombatState fullState) => Guarded("checksum", () =>
    {
        uint value = data.checksum;
        byte[]? dump = null;
        if (fullState != null)
        {
            if (StandIns.Checksum(fullState, data.checksum, _ids, _scan ?? new IdScan(_ids.Map.Keys)) is not { } computed)
            {
                if (_checksumsLeftOut++ == 0)
                    ModEntry.Log("A checksum's state still holds a player's ID after the stand-ins (a text of another length); such checksums are left out.");
                return;
            }
            value = computed.Value;
            if (RecorderConfig.Current.DumpCombatStates) dump = computed.Bytes;
        }
        else if (_ids.Active) return;
        Emit(Records.MakeChecksum(data.id, value, context ?? "", dump));
    });

    // ------------------------------------------------------------------ Harmony hooks (Patches.cs)

    public void RecordEventOption(EventSynchronizer sync, int index) => Guarded("event option", () =>
    {
        string? eventId = null, option = null;
        ulong owner = GameFacts.LocalOwner(_state);
        var ev = sync.GetLocalEvent();
        if (ev != null)
        {
            eventId = ev.Id.ToString();
            if (ev.Owner != null) owner = ev.Owner.NetId;
            if (index >= 0 && index < ev.CurrentOptions.Count && ev.CurrentOptions[index] is { } opt)
            {
                option = opt.TextKey ?? "";
                if (opt.Relic != null) option += "|" + opt.Relic.Id;
                if (option.Length == 0) option = null;
            }
        }
        WriteAux(Records.AuxEventOption, owner, eventId, option, index, input: LocalInput(owner));
    });

    public void RecordCardSelect(IReadOnlyList<CardModel> offer, Player? player, CardModel? chosen) => Guarded("card select", () =>
    {
        if (offer.Count == 0) return;
        int chosenIndex = -1;
        var names = new List<string>(offer.Count);
        for (int i = 0; i < offer.Count; i++)
        {
            var card = offer[i];
            if (card == null) { names.Add("?"); continue; }
            names.Add(card.CurrentUpgradeLevel > 0 ? $"{card.Id}+{card.CurrentUpgradeLevel}" : card.Id.ToString());
            if (ReferenceEquals(card, chosen)) chosenIndex = i;
        }
        if (chosenIndex < 0 && chosen != null) chosenIndex = offer.ToList().FindIndex(c => c != null && c.Id == chosen.Id);
        WriteAux(Records.AuxCardSelect, player?.NetId ?? GameFacts.LocalOwner(_state), chosen?.Id.ToString(), string.Join(",", names), chosenIndex);
    });

    public void RecordRewardModel(string? modelId, string kind, bool obtained) => Guarded("reward", () =>
        WriteAux(obtained ? Records.AuxRewardObtained : Records.AuxRewardSkipped, GameFacts.LocalOwner(_state),
            string.IsNullOrEmpty(modelId) ? null : modelId, kind));

    /// <summary>A reward a teammate selected, applied locally (the local player's come through SelectLocalReward).</summary>
    public void RecordRemoteRewardSelected(Reward reward)
    {
        if (OwnerOf(reward) is not { } owner || owner == GameFacts.LocalOwner(_state)) return;
        RecordRewardSelected(reward);
        Guarded("teammate reward choice", () =>
        {
            if (!HasPendingReward(owner)) return;
            int slot = _state.GetPlayerSlotIndex(owner);
            var ids = _choices?.ChoiceIds;
            uint next = ids != null && slot >= 0 && slot < ids.Count ? ids[slot] : 0u;
            _pendingChoiceIds[owner] = next;
            foreach (var key in _earlyChoices.Keys.Where(k => k.Owner == owner && k.ChoiceId < next).ToList()) _earlyChoices.Remove(key);
            if (_earlyChoices.Remove((owner, next), out var early)) ObserveTeammateChoice(owner, next, early);
        });
    }

    // RewardClaim types (registry 3.7).
    private const int RewardCard = 1, RewardGold = 2, RewardPotion = 3, RewardRelic = 4, RewardRemoveCard = 5, RewardSpecialCard = 6,
        RewardUpgradeCard = 7;

    public void RecordRewardSelected(Reward reward) => Guarded("reward claim", () =>
    {
        ulong owner = RewardOwner(reward);
        _pendingCardRewards.Remove(owner);
        _pendingDeckRewards.Remove(owner);
        // A claim that is the pick itself is the player's input; a card, removal or upgrade reward's pick comes later, so
        // its opening is recorded here and its claim once the pick is made.
        switch (reward)
        {
            case GoldReward gold:
                Emit(Claim(gold, RewardGold, owner, gold: gold.Amount), LocalInput(owner));
                break;
            case RelicReward relic when relic.Relic != null:
                Emit(Claim(relic, RewardRelic, owner, relic.Relic.Id.ToString()), LocalInput(owner));
                break;
            case PotionReward potion when potion.Potion != null:
                Emit(Claim(potion, RewardPotion, owner, potion.Potion.Id.ToString()), LocalInput(owner));
                break;
            case SpecialCardReward special:
                var card = special.ToSerializable().SpecialCard;
                if (card?.Id != null)
                    Emit(Claim(special, RewardSpecialCard, owner, card.Id.ToString(), card.CurrentUpgradeLevel > 0), LocalInput(owner));
                break;
            case CardRemovalReward removal:
                _pendingDeckRewards[owner] = removal;
                OpenReward(removal, owner, "card_removal");
                break;
            case CardUpgradeReward upgrade:
                _pendingDeckRewards[owner] = upgrade;
                OpenReward(upgrade, owner, "card_upgrade");
                break;
            case CardReward cards:
                _pendingCardRewards[owner] = cards;
                OpenReward(cards, owner, "card");
                break;
        }
    });

    private void OpenReward(Reward reward, ulong owner, string kind)
    {
        _rewardSlots.TryGetValue(reward, out var slot);
        WriteOpened(owner, Records.OpenedReward, kind, position: slot?.Position, setId: slot?.SetId);
    }

    public void RecordRewardSkipped(Reward reward) => Guarded("reward skip", () =>
    {
        if (!_skippedRewards.Add(reward)) return;
        ulong owner = RewardOwner(reward);
        if (_pendingCardRewards.TryGetValue(owner, out var pendingCards) && ReferenceEquals(reward, pendingCards)) _pendingCardRewards.Remove(owner);
        if (_pendingDeckRewards.TryGetValue(owner, out var pendingDeck) && ReferenceEquals(reward, pendingDeck)) _pendingDeckRewards.Remove(owner);
        int? type = reward switch
        {
            GoldReward => RewardGold,
            RelicReward => RewardRelic,
            PotionReward => RewardPotion,
            SpecialCardReward => RewardSpecialCard,
            CardRemovalReward => RewardRemoveCard,
            CardUpgradeReward => RewardUpgradeCard,
            CardReward => RewardCard,
            _ => null,
        };
        if (type is { } t) Emit(Claim(reward, t, owner, skipped: true), LocalInput(owner));
    });

    private static int DeckRewardType(Reward reward) => reward is CardUpgradeReward ? RewardUpgradeCard : RewardRemoveCard;

    // ShopBuy kinds (registry 3.7).
    private const int ShopCharacterCard = 0, ShopColorlessCard = 1, ShopRelic = 2, ShopPotion = 3, ShopCardRemoval = 4;

    private static readonly string[] ShopKindNames = { "character_card", "colorless_card", "relic", "potion", "card_removal" };

    /// <summary>
    /// A purchase starts (<c>MerchantEntry.OnTryPurchaseUnsynchronized</c>). <paramref name="opens"/>: it can go ahead (in
    /// stock, gold enough) and a player makes it, not the game (Lord's Parasol buys with <c>ignoreCost</c>).
    /// </summary>
    public void RecordShopAttempt(MerchantEntry entry, MerchantInventory? inventory, bool ignoreCost, bool opens) => Guarded("shop attempt", () =>
    {
        ulong owner = EntryOwner(entry);
        if (inventory == null && _state.CurrentRoom is MerchantRoom)
        {
            try
            {
                var merchant = RunManager.Instance.MerchantSynchronizer;
                inventory = _state.Players.FirstOrDefault(p => p.NetId == owner) is { } buyer ? merchant.GetInventoryFor(buyer) : merchant.GetLocalInventory();
            }
            catch { inventory = null; }
        }
        int kind;
        string? model = null;
        bool? upgraded = null;
        switch (entry)
        {
            case MerchantRelicEntry relic: kind = ShopRelic; model = relic.Model?.Id.ToString(); break;
            case MerchantPotionEntry potion: kind = ShopPotion; model = potion.Model?.Id.ToString(); break;
            case MerchantCardRemovalEntry: kind = ShopCardRemoval; break;
            case MerchantCardEntry card:
                kind = ShopCharacterCard;
                if (card.CreationResult?.Card is { } c) { model = c.Id.ToString(); upgraded = c.CurrentUpgradeLevel > 0; }
                break;
            default:
                _pendingShops.Remove(owner);
                if (opens) WriteOpened(owner, Records.OpenedShop, entry.GetType().Name);
                return;
        }
        int slot = 0;
        if (inventory != null)
        {
            int i;
            if ((i = IndexOf(inventory.CharacterCardEntries, entry)) >= 0) { kind = ShopCharacterCard; slot = i; }
            else if ((i = IndexOf(inventory.ColorlessCardEntries, entry)) >= 0) { kind = ShopColorlessCard; slot = i; }
            else if ((i = IndexOf(inventory.RelicEntries, entry)) >= 0) { kind = ShopRelic; slot = i; }
            else if ((i = IndexOf(inventory.PotionEntries, entry)) >= 0) { kind = ShopPotion; slot = i; }
        }
        _pendingShops[owner] = new PendingShopBuy(entry, kind, slot, model, ignoreCost ? 0 : entry.Cost, upgraded);
        if (opens) WriteOpened(owner, Records.OpenedShop, ShopKindNames[kind], model, slot, price: entry.Cost);
    });

    private static int IndexOf<T>(IReadOnlyList<T>? list, MerchantEntry entry) where T : MerchantEntry
    {
        if (list == null) return -1;
        for (int i = 0; i < list.Count; i++)
            if (ReferenceEquals(list[i], entry)) return i;
        return -1;
    }

    public void RecordShopPurchase(MerchantEntry entry) => Guarded("shop purchase", () =>
    {
        ulong owner = EntryOwner(entry);
        var pending = _pendingShops.TryGetValue(owner, out var p) && ReferenceEquals(p.Entry, entry) ? p : null;
        _pendingShops.Remove(owner);
        string kindName = entry switch
        {
            MerchantRelicEntry => "relic",
            MerchantPotionEntry => "potion",
            MerchantCardRemovalEntry => "card_removal",
            MerchantCardEntry => "card",
            _ => entry.GetType().Name,
        };
        WriteAux(Records.AuxShopPurchase, owner, pending?.Model, kindName, gold: pending?.Price ?? entry.Cost);
        if (pending == null) return;
        if (pending.Kind == ShopCardRemoval)
        {
            var indices = DeckIndices(owner);
            if (indices.Count == 0) return;
            Emit(Records.MakeShopBuy(pending.Kind, pending.Slot, null, pending.Price, null, indices, owner));
            indices.Clear();
            return;
        }
        if (pending.Model == null) return;
        Emit(Records.MakeShopBuy(pending.Kind, pending.Slot, pending.Model, pending.Price, pending.Upgraded, null, owner));
    });

    public void RecordDeckRemoval(IReadOnlyList<CardModel> cards) => Guarded("deck removal", () =>
    {
        if (_state.CurrentRoom is not RestSiteRoom) return;
        foreach (var card in cards)
        {
            var pile = card?.Pile?.Cards;
            if (pile == null) continue;
            ulong owner;
            try { owner = card!.Owner?.NetId ?? GameFacts.LocalOwner(_state); }
            catch { owner = GameFacts.LocalOwner(_state); }
            for (int i = 0; i < pile.Count; i++)
                // A Cook's cards are in the list already, from the choice that picked them.
                if (ReferenceEquals(pile[i], card)) { if (!DeckIndices(owner).Contains(i)) DeckIndices(owner).Add(i); break; }
        }
    });

    /// <summary>Messages recorded from teammates: not cosmetic ones, not the action-queue ones (Action and Aux cover those).</summary>
    internal static readonly IReadOnlySet<string> SkippedMessageTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        "RequestEnqueueActionMessage", "ActionEnqueuedMessage", "RequestEnqueueHookActionMessage", "HookActionEnqueuedMessage",
        "RequestResumeActionAfterPlayerChoiceMessage", "ResumeActionAfterPlayerChoiceMessage",
    };

    internal static bool IsRecordedMessage(Type type) =>
        !SkippedMessageTypes.Contains(type.Name) && type.Namespace?.EndsWith(".Flavor", StringComparison.Ordinal) != true;

    /// <summary>A teammate's message as the game hands it to its handlers (E1; every record here is a teammate's, but the
    /// host's own pick in a shared event, <see cref="SharedEventPickPatch"/>).</summary>
    public void RecordNetMessage(INetMessage message, ulong senderId, bool deferred) => Guarded("net message", () =>
    {
        var type = message.GetType();
        if (!IsRecordedMessage(type)) return;
        Emit(Records.MakeNetMessage(senderId, type.Name, Serialize(message), message.ToId(), deferred));
    });

    /// <summary>
    /// A dev console command as the game runs it (E14, kind 15), before its effects. <paramref name="gameActionId"/> is
    /// set when a co-op <c>ConsoleCmdGameAction</c> runs it; that action has its own action record.
    /// </summary>
    public void RecordConsoleCommand(string command, IReadOnlyList<string> args, ulong? issuer, uint? gameActionId,
        bool? networked, bool? debugOnly) => Guarded("console command", () =>
        Emit(Records.MakeConsoleCommand(command, args, issuer, gameActionId, networked, debugOnly)));

    /// <summary>
    /// The game's answer to the console command recorded last (E14 part B, kind 17), when
    /// <c>DevConsole.ProcessCommand</c> returned or threw.
    /// </summary>
    public void RecordConsoleResult(bool? success, string? message, ulong? encounterSeed, string? threw) =>
        Guarded("console result", () => Emit(Records.MakeConsoleResult(success, message, encounterSeed, threw)));

    /// <summary>A teammate's message of a type a mod declares (E1 key 7), found generically (ModNetMessages).</summary>
    public void RecordModNetMessage(INetMessage message, ulong senderId) => Guarded("mod net message", () =>
    {
        var type = message.GetType();
        var (payload, leftOut) = ModPayload(type, Serialize(message));
        Emit(Records.MakeNetMessage(senderId, type.Name, payload, message.ToId(), deferred: false, mod: ModNetMessages.OwnerOf(type), leftOut: leftOut));
    });

    private readonly HashSet<string> _leftOutTypes = new(StringComparer.Ordinal);

    /// <summary>
    /// A mod's message with the players' stand-ins (format spec 5.14). The game's own messages are known to hold IDs only as
    /// 64-bit fields; a mod's may pack them any way. So, in a run with account IDs, a mod's message must read back into its
    /// type and write the same bytes, before and after the swap, and no known ID may be left in it; else it is left out, with
    /// key 9 saying why (never the ID). No mod is named: the rule is the same for every mod.
    /// </summary>
    internal (byte[] Payload, string? LeftOut) ModPayload(Type type, byte[] payload)
    {
        if (!_ids.Active) return (payload, null);
        string? why = null;
        var swapped = payload;
        if (!PacksAgain(type, payload)) why = "it can't be unpacked and packed again, so the players' IDs in it can't be replaced";
        else
        {
            swapped = _ids.Packed(payload);
            if (!ReferenceEquals(swapped, payload) && !PacksAgain(type, swapped)) why = "with the players' stand-ins it no longer reads";
            else if ((_scan ?? new IdScan(_ids.Map.Keys)).Find(swapped) is string form) why = $"a player's ID is still in it ({form})";
        }
        if (why == null) return (swapped, null);
        if (_leftOutTypes.Add(type.FullName ?? type.Name)) ModEntry.Log($"A mod's message {type.Name} is left out of the tape: {why}.");
        return (payload, why);
    }

    private static bool PacksAgain(Type type, byte[] bytes)
    {
        try
        {
            if (Activator.CreateInstance(type) is not IPacketSerializable copy) return false;
            var reader = new PacketReader();
            reader.Reset(bytes);
            copy.Deserialize(reader);
            var writer = new PacketWriter { WarnOnGrow = false };
            copy.Serialize(writer);
            return writer.Buffer.AsSpan(0, writer.BytePosition).SequenceEqual(bytes);
        }
        catch { return false; }
    }

    /// <summary>A card the game plays by itself from a blocking choice (auto-play): the play-card action, then PlayResolved.</summary>
    public void RecordAutoPlay(PlayerChoiceContext context, CardModel card, Creature? target, AutoPlayType type) => Guarded("auto-play", () =>
    {
        if (!IsRecordedAutoPlay(context, card, type) || card.Pile is not { IsCombatPile: true }) return;
        var net = new NetPlayCardAction { card = NetCombatCard.FromModel(card), modelId = card.Id, targetId = target?.CombatId };
        Emit(Records.MakeAction(((INetAction)net).ToId(), GameFacts.LocalOwner(_state), Serialize(net), net.GetType().Name, null));
    });

    public void RecordAutoPlayResolved(PlayerChoiceContext context, CardModel card, AutoPlayType type) => Guarded("auto-play resolved", () =>
    {
        if (!IsRecordedAutoPlay(context, card, type)) return;
        int index = -1;
        try { if (card.Pile is { IsCombatPile: true }) index = (int)NetCombatCard.FromModel(card).CombatCardIndex; }
        catch { /* the card may have left combat piles */ }
        Emit(Records.MakePlayResolved(index, card.Id.Entry ?? ""));
    });

    private static bool IsRecordedAutoPlay(PlayerChoiceContext context, CardModel? card, AutoPlayType type) =>
        type == AutoPlayType.Default && context is BlockingPlayerChoiceContext && card != null && card.IsMutable;

    public void RecordCrystalSphereBoard(CrystalSphereMinigame game) => Guarded("crystal sphere board", () =>
    {
        var items = game.Items.Select(item =>
        {
            var s = item.ToSerializable();
            string detail = s.type switch
            {
                CrystalSphereItemType.CardReward => $"[{s.cardRarity}]",
                CrystalSphereItemType.Potion => $"[{s.potionRarity}]",
                CrystalSphereItemType.Gold => s.isBigGold ? "[big]" : "[small]",
                _ => "",
            };
            return $"{s.type}{detail}@{item.Position.X},{item.Position.Y}+{item.Size.X}x{item.Size.Y}";
        });
        WriteAux(Records.AuxCrystalSphereBoard, GameFacts.LocalOwner(_state), string.Join(";", items),
            game.PlacedAllItems ? null : "incomplete", game.DivinationCount);
    });

    public void RecordCrystalSphereClick(CrystalSphereMinigame game, CrystalSphereCell cell) => Guarded("crystal sphere click", () =>
        WriteAux(Records.AuxCrystalSphereClick, GameFacts.LocalOwner(_state), $"{cell.X},{cell.Y}", game.CrystalSphereTool.ToString(),
            game.DivinationCount - 1, input: _clock.TakeInput()));

    // ------------------------------------------------------------------ mod state (cap 11)

    /// <summary>
    /// The mod state of a checkpoint's save: checkpoint key 7 (mod ID → CBOR of that mod's entries), and the ModState
    /// records the old recorder wrote at the same saves (occasion 1 at the run's first save that has any, 2 at a
    /// resume, 3 when it changed). A failure stops mod state only, with a Fault saying so.
    /// </summary>
    private Dictionary<string, byte[]>? ModStateAt(int point, byte[] json)
    {
        if (_modState == null || _modStateOff) return null;
        try
        {
            var snapshot = _modState.FromJson(System.Text.Encoding.UTF8.GetString(json));
            _modStateDigest = snapshot.Digest;
            bool resumeStart = point == Records.PointStart && _state.TotalFloor > 0;
            if (!_modStateStarted)
            {
                if (!snapshot.IsEmpty || _declared is { IsEmpty: false })
                {
                    _modStateStarted = true;
                    WriteModState(resumeStart ? ModStateRecord.OccasionResume : ModStateRecord.OccasionRunStart, snapshot);
                }
                else _modStateChanges.Reset(snapshot.Entries, snapshot.Omitted);
            }
            else if (RecorderConfig.Current.ModStateChanges && _modStateChanges.Next(0, snapshot.Entries, snapshot.Omitted) is { } change)
            {
                _afterCheckpoint.Add(Cbor.From(change));
            }
            if (snapshot.Entries.Count == 0) return null;
            return snapshot.Entries.GroupBy(e => e.Mod ?? "").ToDictionary(g => g.Key,
                g => Cbor.Encode(g.Select(e => (object?)e.ToCbor()).ToList()));
        }
        catch (Exception ex)
        {
            _modStateOff = true;
            ModEntry.LogError($"Mod state could not be read; it is not recorded for the rest of this session (the rest is). {ex}");
            _afterCheckpoint.Add(Records.MakeFault($"mod state: {ex.GetType().Name}: {ex.Message}; mod state not recorded from here"));
            return null;
        }
    }

    /// <summary>
    /// Key 7 of a checkpoint that is not one of the game's saves (an event fight's start, point 4): the save's mod state,
    /// read only. The room digest, the change records and the occasion records follow the game's saves alone, as a
    /// replay meets them (Playback matches change records to the game's saves).
    /// </summary>
    private Dictionary<string, byte[]>? ModStateOf(byte[] json)
    {
        if (_modState == null || _modStateOff) return null;
        try
        {
            var snapshot = _modState.FromJson(System.Text.Encoding.UTF8.GetString(json));
            if (snapshot.Entries.Count == 0) return null;
            return snapshot.Entries.GroupBy(e => e.Mod ?? "").ToDictionary(g => g.Key,
                g => Cbor.Encode(g.Select(e => (object?)e.ToCbor()).ToList()));
        }
        catch (Exception ex)
        {
            ModEntry.LogError($"Mod state of an event fight's checkpoint could not be read; key 7 left out. {ex.Message}");
            return null;
        }
    }

    private void WriteModState(int occasion, ModStateSnapshot snapshot)
    {
        var entries = snapshot.Entries;
        var omitted = new List<string>(snapshot.Omitted);
        TMap? config = null;
        List<string>? scanned = null;
        entries = entries.Where(e => !(TryModifierIndex(e.Pointer, out int i) && i < _e10.Count && ModStateRecord.SameAsE10(e, _e10[i]))).ToList();
        if (_declared is { } declared)
        {
            config = declared.Config;
            scanned = declared.Scanned;
            omitted.InsertRange(0, declared.Left);
        }
        _modStateChanges.Reset(snapshot.Entries, snapshot.Omitted);
        if (ModStateRecord.Build(0, occasion, entries, omitted, config, scanned: scanned) is not { } record) return;
        foreach (string left in omitted) ModEntry.Log($"Mod state: {left}; left out.");
        _afterCheckpoint.Add(Cbor.From(record));
    }

    private static bool TryModifierIndex(string pointer, out int index)
    {
        index = -1;
        const string prefix = "/modifiers/";
        return pointer.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(pointer.AsSpan(prefix.Length), out index);
    }
}

// The optional round-trip check of the game's bytes an Action or a Choice holds.
internal sealed partial class RecordingSession
{
    private RoundTrip? _roundTrip;

    /// <summary>
    /// <c>check_round_trip</c>: the bytes just written read back with the game's <c>PacketReader</c> and write again
    /// the same. A type that fails gets one Fault record (recording goes on) and a log line.
    /// </summary>
    private void CheckRoundTrip(Type type, byte[] bytes)
    {
        if (!RecorderConfig.Current.CheckRoundTrip) return;
        _roundTrip ??= new RoundTrip();
        if (_roundTrip.Check(type, bytes) is not { } why) return;
        ModEntry.LogError($"Round trip failed for {type.Name}: {why}");
        Emit(Records.MakeFault($"round trip: {type.Name}: {why}"));
    }

    private void LogRoundTrips()
    {
        if (_ids.Active || _ids.UnknownReplaced > 0)
            ModEntry.Log($"Stand-ins: {_ids.Map.Count} ID(s) replaced; {StandIns.Report()}" +
                         (_checksumsLeftOut > 0 ? $"; {_checksumsLeftOut} checksum(s) left out" : "") +
                         (_ids.UnknownReplaced > 0 ? $"; {_ids.UnknownReplaced} unknown Steam ID(s) replaced by 0" : "") +
                         (_sink.IdFound is { } found ? $"; the last check stopped the tape: {found}" : "") + ".");
        if (_roundTrip != null)
            ModEntry.Log($"Round trip (check_round_trip): {_roundTrip.Checked} checked, {_roundTrip.Failed} failed.");
    }
}
