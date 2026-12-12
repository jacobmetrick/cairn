#nullable enable
namespace CairnPlayback.Core;

/// <summary>
/// The raw-fed replay's script (design 6, `--cairn-feed=raw`): the local player's RawInputs (kind 18, format spec 5.7)
/// become the inputs out of combat, and the meaning-level records of the same inputs become information, room by room
/// and only where the two pair up (the pairing rules of <c>cairn-tool raw</c>). Where they do not, the room keeps the
/// meaning-level driving and the plan says so (<see cref="Notes"/>). Actions and choices need no plan: the replay
/// already feeds their recorded bytes (forms 0 and 1), in both modes.
/// <list type="bullet">
/// <item>reward: <c>RewardSelectedMessage</c>s against the taken RewardClaims (card rewards are claimed by their Choice;
/// their message opens the card screen), when the room has at least as many messages as claims;</item>
/// <item>shop: <c>MerchantEntryPurchasedMessage</c>s against the driven ShopBuys and Blitz <c>shop_purchase</c> Auxes,
/// when the counts are equal;</item>
/// <item>rest: <c>OptionIndexChosenMessage</c>s in a rest site against its RestOption records (kind 10, a Smith closed
/// without upgrading included), when equal; then the <c>rest_option</c> Auxes are information;</item>
/// <item>event: each <c>event_option</c> Aux with the next event message before the next option; the message moves up to
/// the Aux (an option that starts a fight sends its message after the fight's room entry, which the replay would wait
/// for in vain);</item>
/// <item><c>RewardSetSkippedMessage</c>: an input (a rewards screen an option or purchase offered, left with its own
/// button), except after the room's map move or next-act vote or right before the room's exit (the game skips what is
/// left as the room is left, also by a console command);
/// <c>TreasureChestOpenedMessage</c>: an input; <c>RestSiteSkippedMessage</c>, <c>CrystalSphereRewardsMessage</c> and
/// <c>CardRemovedMessage</c>: results of other inputs, information.</item>
/// </list>
/// </summary>
public static class RawFeedPlan
{
    public const string RewardSelected = "RewardSelectedMessage";
    public const string RewardSetSkipped = "RewardSetSkippedMessage";
    public const string MerchantEntryPurchased = "MerchantEntryPurchasedMessage";
    public const string OptionIndexChosen = "OptionIndexChosenMessage";
    public const string VotedForSharedEventOption = "VotedForSharedEventOptionMessage";
    public const string TreasureChestOpened = "TreasureChestOpenedMessage";

    public sealed class Result
    {
        /// <summary>Event messages to move up to their option's Aux: (message record position, Aux record position).</summary>
        public List<(int Raw, int Option)> Moves { get; } = new();
        public List<string> Notes { get; } = new();
        public int Fed { get; set; }
        public int Fallbacks { get; set; }
    }

    /// <param name="local">Co-op: the recording player; null on a single-player tape (every record is the player's).</param>
    public static Result Apply(IReadOnlyList<TapeRecord> records, StepRole[] roles, ulong? local)
    {
        var r = new Result();
        bool Mine(ulong? owner) => local == null || owner == null || owner == local;
        bool Live(int i) => roles[i] is not (StepRole.Discarded or StepRole.ResumeEcho);

        string room = "";
        var rawReward = new List<int>();
        var claims = new List<int>();
        var rawShop = new List<int>();
        var buys = new List<int>();
        var rawRest = new List<int>();
        int restOptions = 0;
        var restAuxes = new List<int>();
        bool movedOn = false;
        int? openEvent = null;
        int roomStart = -1;

        void Swap(string what, List<int> raws, List<int> meaning, bool pairs)
        {
            if (raws.Count == 0 && meaning.Count == 0) return;
            if (pairs)
            {
                foreach (int i in raws) roles[i] = StepRole.Input;
                foreach (int i in meaning) roles[i] = StepRole.Info;
                r.Fed += raws.Count;
            }
            else
            {
                r.Fallbacks++;
                r.Notes.Add($"{what}: {raws.Count} raw against {meaning.Count} meaning-level in the room from record #{(roomStart >= 0 ? records[roomStart].Index : -1)} ({room}): driven by the meaning-level records");
            }
        }

        void CloseRoom()
        {
            Swap("reward", rawReward, claims, rawReward.Count >= claims.Count);
            Swap("shop", rawShop, buys, rawShop.Count == buys.Count);
            Swap("rest", rawRest, restAuxes, rawRest.Count == restOptions);
            rawReward.Clear(); claims.Clear(); rawShop.Clear(); buys.Clear(); rawRest.Clear(); restAuxes.Clear();
            restOptions = 0;
            movedOn = false;
        }

        for (int i = 0; i < records.Count; i++)
        {
            var rec = records[i];
            if (!Live(i)) continue;
            switch (rec)
            {
                case BoundaryRecord { Type: BoundaryType.RoomEnter } b:
                    CloseRoom();
                    room = b.Room ?? "";
                    roomStart = i;
                    break;
                // The room is being left: a map move, or the vote to move to the next act after an act boss (D6GZXMY4FSE9 #1988).
                case ActionRecord { TypeName: "NetVoteForMapCoordAction" or "NetMoveToMapCoordAction" or "NetVoteToMoveToNextActAction" }:
                    movedOn = true;
                    break;
                case RawInputRecord raw when Mine(raw.Sender):
                    roles[i] = StepRole.Info;
                    switch (raw.TypeName)
                    {
                        case RewardSelected: rawReward.Add(i); break;
                        case MerchantEntryPurchased: rawShop.Add(i); break;
                        case OptionIndexChosen when room == "RestSiteRoom": rawRest.Add(i); break;
                        case OptionIndexChosen or VotedForSharedEventOption:
                            if (openEvent is int o)
                            {
                                roles[i] = StepRole.Input;
                                roles[o] = StepRole.Info;
                                r.Moves.Add((i, o));
                                r.Fed++;
                                openEvent = null;
                            }
                            else r.Notes.Add($"event: record #{raw.Index}'s message has no event option before it: not fed");
                            break;
                        case RewardSetSkipped when !movedOn && !LeavesRoomNext(records, roles, i):
                        case TreasureChestOpened:
                            roles[i] = StepRole.Input;
                            r.Fed++;
                            break;
                    }
                    break;
                case RewardClaimRecord claim when Mine(claim.Owner) && roles[i] == StepRole.Input:
                    claims.Add(i);
                    break;
                case ShopBuyRecord buy when Mine(buy.Owner) && roles[i] == StepRole.Input:
                    buys.Add(i);
                    break;
                case AuxRecord aux when Mine(aux.Owner) && roles[i] == StepRole.Input && ReplayScript.IsBlitzPurchase(aux):
                    buys.Add(i);
                    break;
                case AuxRecord { AuxType: AuxRecord.RestOption } aux when Mine(aux.Owner) && roles[i] == StepRole.Input:
                    restAuxes.Add(i);
                    break;
                case RestOptionRecord opt when Mine(opt.Owner):
                    restOptions++;
                    break;
                case AuxRecord { AuxType: AuxRecord.EventOption } aux when Mine(aux.Owner) && roles[i] == StepRole.Input:
                    if (openEvent is int unpaired)
                        r.Notes.Add($"event: the option of record #{records[unpaired].Index} has no message before the next option: driven by its Aux");
                    openEvent = i;
                    break;
            }
        }
        CloseRoom();
        if (openEvent is int last)
            r.Notes.Add($"event: the option of record #{records[last].Index} has no message (the run or tape ends inside it): driven by its Aux");
        return r;
    }

    /// <summary>
    /// True when the room is left right after record <paramref name="at"/>: its exit comes before any other input. The
    /// game skips the rewards left as a room is left, by whatever leaves it (a console <c>fight</c>: 9LJM56441HVB #105-#109).
    /// </summary>
    private static bool LeavesRoomNext(IReadOnlyList<TapeRecord> records, StepRole[] roles, int at)
    {
        for (int i = at + 1; i < records.Count; i++)
        {
            if (records[i] is BoundaryRecord { Type: BoundaryType.RoomExit }) return true;
            if (roles[i] is StepRole.Input or StepRole.Choice || records[i] is RawInputRecord) return false;
        }
        return false;
    }

    /// <summary>Moves each paired event message to just after its option's Aux in <paramref name="order"/> (record positions).</summary>
    public static void MoveEventMessages(List<int> order, IEnumerable<(int Raw, int Option)> moves)
    {
        foreach (var (raw, option) in moves)
        {
            int from = order.IndexOf(raw);
            if (from < 0) continue;
            order.RemoveAt(from);
            int at = order.IndexOf(option);
            order.Insert(at < 0 ? from : at + 1, raw);
        }
    }
}
