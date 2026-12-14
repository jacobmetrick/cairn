using System.Diagnostics;
using Cairn.Tape;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game.PeerInput;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;

namespace CairnRecorder;

/// <summary>
/// Format spec 5.12: attention (key 33) and offers (key 34), set on the next record written. Ported from cairn-old-spgn
/// <c>recorder/src/CairnRecorder/SideData.cs</c> (E17). Nothing here changes the run or the records' order; a failure
/// turns this part off for the session and leaves the recording alone. Only with <c>record_attention</c> on.
/// </summary>
internal sealed partial class RecordingSession
{
    private static readonly Stopwatch SideClock = Stopwatch.StartNew();

    private AttentionLog? _attentionLog;
    private OfferLog? _offerLog;
    private bool _sideDataOff;
    private Action<ulong>? _onHoverChanged, _onPeerStateChanged, _onRestHoverChanged, _onEndTurnPing;
    private Action<Player, MapCoord>? _onMapPing;
    private readonly Dictionary<ulong, NetScreenType> _peerScreens = new();

    // The recording player's screen is worked out from what is open: an inspect screen, else a capstone (deck, piles,
    // settings, a teammate's state), else the map.
    private (object Code, object? Detail)? _capstone, _inspect;
    private bool _mapVisible;

    /// <summary>Turns the side data on for this session (at its start, from <c>record_attention</c>).</summary>
    private void StartSideData()
    {
        var config = RecorderConfig.Current;
        if (!config.RecordAttention) return;
        _attentionLog = new AttentionLog(() => SideClock.ElapsedMilliseconds) { MinHoverMs = Math.Max(0, config.MinHoverMs) };
        _offerLog = new OfferLog();
        SubscribeSideData();
    }

    private void AttachSideData(CborValue record)
    {
        if (_sideDataOff || (_attentionLog == null && _offerLog == null)) return;
        try
        {
            _attentionLog?.Attach(record);
            _offerLog?.Attach(record);
        }
        catch (Exception ex) { SideDataFailed("attach", ex); }
    }

    private void SideData(string what, Action body)
    {
        if (_sideDataOff || _disarmed || _ended || _attentionLog == null) return;
        try { body(); }
        catch (Exception ex) { SideDataFailed(what, ex); }
    }

    private void SideDataFailed(string what, Exception ex)
    {
        _sideDataOff = true;
        ModEntry.LogError($"Attention and offers ({what}) failed and are off for this session; the recording goes on. {ex}");
    }

    /// <summary>Views still open when the run ends become entries on the records still to come.</summary>
    private void CloseSideViews() => SideData("close", () => _attentionLog?.CloseAll());

    private int SlotOf(ulong netId) => Math.Max(0, _state.GetPlayerSlotIndex(netId));

    private int LocalSlot => SlotOf(GameFacts.LocalOwner(_state));

    private bool IsLocal(Player? player) => player != null && player.NetId == GameFacts.LocalOwner(_state);

    /// <summary>A model: its model ID text (registry 2.1).</summary>
    internal static string? ModelRef(AbstractModel? model) => model?.Id.ToString();

    private static object? CardRef(CardModel? card) => card == null ? null : OfferLog.Card(card.Id.ToString(), card.CurrentUpgradeLevel);

    private void SubscribeSideData() => SideData("subscribe", () =>
    {
        var rm = RunManager.Instance;
        if (rm.HoveredModelTracker is { } hover) hover.HoverChanged += _onHoverChanged ??= OnHoverChanged;
        if (rm.InputSynchronizer is { } input) input.StateChanged += _onPeerStateChanged ??= OnPeerStateChanged;
        if (rm.RestSiteSynchronizer is { } rest) rest.PlayerHoverChanged += _onRestHoverChanged ??= OnRestHoverChanged;
        if (rm.FlavorSynchronizer is { } flavor)
        {
            flavor.EndTurnPingReceived += _onEndTurnPing ??= OnEndTurnPingReceived;
            flavor.MapPingReceived += _onMapPing ??= OnMapPing;
        }
    });

    private void UnsubscribeSideData()
    {
        try
        {
            var rm = RunManager.Instance;
            if (_onHoverChanged != null && rm.HoveredModelTracker is { } hover) hover.HoverChanged -= _onHoverChanged;
            if (_onPeerStateChanged != null && rm.InputSynchronizer is { } input) input.StateChanged -= _onPeerStateChanged;
            if (_onRestHoverChanged != null && rm.RestSiteSynchronizer is { } rest) rest.PlayerHoverChanged -= _onRestHoverChanged;
            if (rm.FlavorSynchronizer is { } flavor)
            {
                if (_onEndTurnPing != null) flavor.EndTurnPingReceived -= _onEndTurnPing;
                if (_onMapPing != null) flavor.MapPingReceived -= _onMapPing;
            }
        }
        catch (Exception ex) { ModEntry.LogError($"Unsubscribing attention failed (harmless): {ex.Message}"); }
    }

    // ---- Attention: hovers (every player, through the game's own hover tracker) ----

    private void OnHoverChanged(ulong playerId) => SideData("hover", () =>
    {
        var log = _attentionLog!;
        int slot = SlotOf(playerId);
        var model = RunManager.Instance.HoveredModelTracker.GetHoveredModel(playerId);
        int? kind = model switch
        {
            CardModel => SideCodes.HoverCard,
            RelicModel => SideCodes.HoverRelic,
            PotionModel => SideCodes.HoverPotion,
            _ => null,
        };
        if (kind is { } k && ModelRef(model) is { } id) log.Open(AttentionType.Hover, slot, k, id);
        else log.Close(AttentionType.Hover, slot);
    });

    private void OnRestHoverChanged(ulong playerId) => SideData("rest hover", () =>
    {
        var log = _attentionLog!;
        int slot = SlotOf(playerId);
        int? option = RunManager.Instance.RestSiteSynchronizer.GetHoveredOptionIndex(playerId);
        if (option is { } o && o >= 0) log.Open(AttentionType.Hover, slot, SideCodes.HoverRestOption, o);
        else log.Close(AttentionType.Hover, slot);
    });

    // ---- Attention: screens ----

    /// <summary>A teammate's screen, from their cursor messages. The recording player's own comes from the hooks.</summary>
    private void OnPeerStateChanged(ulong playerId) => SideData("peer screen", () =>
    {
        if (playerId == GameFacts.LocalOwner(_state)) return;
        var screen = RunManager.Instance.InputSynchronizer.GetScreenType(playerId);
        if (_peerScreens.TryGetValue(playerId, out var before) && before == screen) return;
        _peerScreens[playerId] = screen;
        int slot = SlotOf(playerId);
        if (screen is NetScreenType.None or NetScreenType.Room) _attentionLog!.Close(AttentionType.Screen, slot);
        else _attentionLog!.Open(AttentionType.Screen, slot, SideCodes.Code(SideCodes.Screens, screen.ToString()));
    });

    internal void OnCapstoneOpened(object? screen, object? detail) => SideData("capstone", () =>
    {
        if (screen is not MegaCrit.Sts2.Core.Nodes.Screens.Capstones.ICapstoneScreen capstone) return;
        _capstone = (SideCodes.Code(SideCodes.Screens, capstone.ScreenType.ToString()), detail);
        LocalScreenChanged();
    });

    internal void OnCapstoneClosed() => SideData("capstone", () => { _capstone = null; LocalScreenChanged(); });

    internal void OnInspect(int code, AbstractModel? model) => SideData("inspect", () =>
    {
        _inspect = ModelRef(model) is { } id ? (code, id) : null;
        LocalScreenChanged();
    });

    internal void OnMapVisible(bool visible) => SideData("map", () => { _mapVisible = visible; LocalScreenChanged(); });

    private void LocalScreenChanged()
    {
        var log = _attentionLog!;
        var now = _inspect ?? _capstone ?? (_mapVisible ? (SideCodes.Code(SideCodes.Screens, "Map"), null) : null);
        if (now is { } s)
        {
            if (s.Detail != null) log.Open(AttentionType.Screen, LocalSlot, s.Code, s.Detail);
            else log.Open(AttentionType.Screen, LocalSlot, s.Code);
        }
        else log.Close(AttentionType.Screen, LocalSlot);
    }

    /// <summary>The slot of a teammate whose state screen is being opened (detail of screen 14).</summary>
    internal object? PlayerDetail(Player? player) => player == null ? null : SlotOf(player.NetId);

    // ---- Attention: emotes and pings ----

    internal void OnReaction(ulong? playerId, ReactionType type, Vector2 normalized) => SideData("reaction", () =>
        _attentionLog!.Moment(AttentionType.Reaction, playerId is { } id ? SlotOf(id) : LocalSlot,
            SideCodes.Code(SideCodes.Reactions, type.ToString()),
            (int)Math.Round(normalized.X * 1000), (int)Math.Round(normalized.Y * 1000)));

    internal void OnLocalEndTurnPing() => SideData("ping", () => _attentionLog!.Moment(AttentionType.EndTurnPing, LocalSlot));

    private void OnEndTurnPingReceived(ulong senderId) => SideData("ping", () =>
    {
        if (senderId != GameFacts.LocalOwner(_state)) _attentionLog!.Moment(AttentionType.EndTurnPing, SlotOf(senderId));
    });

    private void OnMapPing(Player player, MapCoord coord) => SideData("map ping", () =>
        _attentionLog!.Moment(AttentionType.MapPing, SlotOf(player.NetId), coord.col, coord.row));

    // ---- Offers (the recording player's screens only) ----

    internal void OfferCards(OfferType type, IEnumerable<CardModel?> cards, bool? canSkip = null) => SideData("offer", () =>
    {
        var items = new List<object>();
        if (canSkip is { } skip) items.Add(skip);
        foreach (var c in cards) if (CardRef(c) is { } card) items.Add(card);
        _offerLog!.Add(type, items.ToArray());
    });

    internal void OfferRelics(OfferType type, IEnumerable<RelicModel?>? relics) => SideData("offer", () =>
    {
        if (relics == null) return;
        _offerLog!.Add(type, relics.Select(ModelRef).Where(r => r != null).Cast<object>().ToArray());
    });

    internal void OfferRewards(RewardsSet set) => SideData("offer", () =>
    {
        if (set.Player != null && !IsLocal(set.Player)) return;
        var items = new List<object>();
        foreach (var reward in set.Rewards)
        {
            object? what = reward switch
            {
                GoldReward gold => gold.Amount,
                RelicReward relic => ModelRef(relic.Relic),
                PotionReward potion => ModelRef(potion.Potion),
                SpecialCardReward special => special.ToSerializable().SpecialCard?.Id?.ToString(),
                _ => null,
            };
            object type = RewardCode(reward);
            items.Add(what == null ? new[] { type } : new[] { type, what });
        }
        _offerLog!.Add(OfferType.Rewards, items.ToArray());
    });

    /// <summary>The reward type of RewardClaim key 3 (registry 3.7), or the class name for one the table lacks.</summary>
    private static object RewardCode(Reward reward) => reward switch
    {
        CardReward => 1,
        GoldReward => 2,
        PotionReward => 3,
        RelicReward => 4,
        CardRemovalReward => 5,
        SpecialCardReward => 6,
        CardUpgradeReward => 7,
        _ => reward.GetType().Name,
    };

    internal void OfferShop(MerchantInventory inventory) => SideData("offer", () =>
    {
        if (!IsLocal(inventory.Player)) return;
        var items = new List<object>();
        void Cards(IReadOnlyList<MerchantCardEntry>? list, int kind)
        {
            if (list == null) return;
            foreach (var e in list) items.Add(OfferLog.ShopEntry(kind, e.Cost, e.IsStocked, e.IsOnSale, CardRef(e.CreationResult?.Card)));
        }
        // Kinds as ShopBuy key 2: 0 character card, 1 colorless card, 2 relic, 3 potion, 4 card removal.
        Cards(inventory.CharacterCardEntries, 0);
        Cards(inventory.ColorlessCardEntries, 1);
        foreach (var e in inventory.RelicEntries ?? (IReadOnlyList<MerchantRelicEntry>)Array.Empty<MerchantRelicEntry>())
            items.Add(OfferLog.ShopEntry(2, e.Cost, e.IsStocked, false, ModelRef(e.Model)));
        foreach (var e in inventory.PotionEntries ?? (IReadOnlyList<MerchantPotionEntry>)Array.Empty<MerchantPotionEntry>())
            items.Add(OfferLog.ShopEntry(3, e.Cost, e.IsStocked, false, ModelRef(e.Model)));
        if (inventory.CardRemovalEntry is { } removal) items.Add(OfferLog.ShopEntry(4, removal.Cost, removal.IsStocked, false, null));
        _offerLog!.Add(OfferType.Shop, items.ToArray());
    });

    internal void OfferEventOptions(EventModel ev, IEnumerable<EventOption>? options) => SideData("offer", () =>
    {
        if (options == null || (ev.Owner != null && !IsLocal(ev.Owner))) return;
        var items = options.Select(o => OfferLog.EventOption(OfferLog.ShortEventKey(ev.Id.Entry, o.TextKey ?? ""), o.IsLocked, ModelRef(o.Relic))).ToArray();
        if (items.Length == 0) return; // a page with no options (the event ends): nothing offered
        _offerLog!.Add(OfferType.EventOptions, items);
    });
}
