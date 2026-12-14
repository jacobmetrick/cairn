using Cairn.Tape;
using CairnRecorder;
using Xunit;

namespace CairnRecorder.Tests;

/// <summary>Format spec 5.12, registry 2.1 and 2.2: the attention and offer entries a record carries.</summary>
public class AttentionTests
{
    private long _now;

    private AttentionLog Log() => new(() => _now);

    private static string Diag(CborValue v) => v.ToDiag();

    [Fact]
    public void A_hover_held_long_enough_rides_on_the_next_record()
    {
        var log = Log();
        _now = 1000;
        log.Open(AttentionType.Hover, 0, SideCodes.HoverCard, "CARD.BASH");
        _now = 1800;
        log.Close(AttentionType.Hover, 0);
        _now = 2000;
        var record = CborValue.NewMap().Set(0, 1);
        log.Attach(record);
        Assert.Equal("[[2, 1000, 800, 0, 1, \"CARD.BASH\"]]", Diag(record.Get(33)));
        // Taken: the next record carries nothing.
        var next = CborValue.NewMap().Set(0, 1);
        log.Attach(next);
        Assert.Null(next.Get(33));
    }

    [Fact]
    public void A_passing_glance_is_not_kept_and_the_same_view_continues()
    {
        var log = Log();
        _now = 0;
        log.Open(AttentionType.Hover, 0, SideCodes.HoverRelic, "RELIC.ANCHOR");
        _now = 100;
        log.Close(AttentionType.Hover, 0); // 100 ms < 250
        log.Open(AttentionType.Screen, 1, 2);
        _now = 300;
        log.Open(AttentionType.Screen, 1, 2); // the same screen goes on
        _now = 700;
        log.Open(AttentionType.Screen, 1, 6, 3); // another closes it
        _now = 800;
        log.CloseAll();
        var record = CborValue.NewMap().Set(0, 3);
        log.Attach(record);
        Assert.Equal("[[1, 700, 600, 1, 2], [1, 100, 100, 1, 6, 3]]", Diag(record.Get(33)));
        Assert.Equal(0, log.OpenCount);
    }

    [Fact]
    public void Moments_have_no_duration_and_too_many_entries_overflow()
    {
        var log = Log();
        _now = 10;
        log.Moment(AttentionType.Reaction, 0, SideCodes.Code(SideCodes.Reactions, "ThumbUp"), 512, -3);
        log.Moment(AttentionType.EndTurnPing, 1);
        for (int i = 0; i < AttentionLog.MaxPerRecord; i++) log.Moment(AttentionType.MapPing, 0, 1, 2);
        _now = 20;
        var record = CborValue.NewMap().Set(0, 1);
        log.Attach(record);
        var list = record.Get(33).Items;
        Assert.Equal(AttentionLog.MaxPerRecord + 1, list.Count);
        Assert.Equal("[3, 10, 0, 7, 512, -3]", Diag(list[0]));
        Assert.Equal("[4, 10, 1]", Diag(list[1]));
        Assert.Equal("[0, 0, 2]", Diag(list[^1]));
    }

    [Fact]
    public void A_name_the_tables_lack_is_written_as_text()
    {
        Assert.Equal(6, SideCodes.Code(SideCodes.Screens, "CardPile"));
        Assert.Equal("NewScreen", SideCodes.Code(SideCodes.Screens, "NewScreen"));
    }

    [Fact]
    public void Offers_are_written_as_the_registry_says()
    {
        var offers = new OfferLog();
        offers.Add(OfferType.CardReward, "CARD.ANGER", OfferLog.Card("CARD.CLOTHESLINE", 1), OfferLog.Card("CARD.CLEAVE", 0));
        offers.Add(OfferType.Shop, OfferLog.ShopEntry(0, 50, true, false, "CARD.CLEAVE"), OfferLog.ShopEntry(2, 150, false, false, "RELIC.ANCHOR"),
            OfferLog.ShopEntry(4, 75, true, true, null));
        offers.Add(OfferType.EventOptions, OfferLog.EventOption(OfferLog.ShortEventKey("NEOW", "NEOW.pages.INITIAL.options.TAKE"), false, null),
            OfferLog.EventOption("OTHER.KEY", true, null), OfferLog.EventOption("NEOW.pages.X", false, "RELIC.ANCHOR"));
        offers.Add(OfferType.Rewards, new object[] { 2, 15 }, new object[] { 1 });
        var record = CborValue.NewMap().Set(0, 3);
        offers.Attach(record);
        Assert.Equal("[[1, \"CARD.ANGER\", [\"CARD.CLOTHESLINE\", 1], \"CARD.CLEAVE\"], "
            + "[6, [0, 50, 0, \"CARD.CLEAVE\"], [2, 150, 2, \"RELIC.ANCHOR\"], [4, 75, 1]], "
            + "[7, \"INITIAL.TAKE\", [\"OTHER.KEY\", true], [\"NEOW.pages.X\", false, \"RELIC.ANCHOR\"]], "
            + "[5, [2, 15], [1]]]", Diag(record.Get(34)));
        Assert.Equal(0, offers.PendingCount);
    }
}
