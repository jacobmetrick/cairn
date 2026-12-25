using CairnPlayback.Core;
using Godot;

namespace CairnPlayback;

/// <summary>What the overlay's five replay buttons do, and the shortcuts too (<see cref="ReplayShortcuts"/>).</summary>
internal enum ReplayCommand { PreviousTurn, Back, Play, Step, NextTurn }

/// <summary>
/// The replay's panel (design 11.3 step 5), top right, over every screen of the run, for a replay from the tape browser
/// (<see cref="ReplaySession"/>). Ported in spirit from cairn-old-spgn <c>ReplayOverlay</c>, redone:
/// <list type="bullet">
/// <item>CD-player buttons (<see cref="UiKit.GlyphButton"/>): Back |◀, Play ▶ / Pause ‖, Step ▶|, Skip ▶▶ (only when the
/// replay is stuck), Take over, Details ≡; each with its name as tooltip and accessible name, and the focused one's name
/// shown at the panel's bottom, over the details (a controller has no hover). No Stop/Quit button (0.31.0, the user's ask): a replay is left from
/// the game's pause menu, its Stop (<see cref="PauseMenuStop"/>).</item>
/// <item>The floor strip (<see cref="FloorStrip"/>): the run's rooms, the current one marked; selecting one seeks there.</item>
/// <item>A line for what is under way (a load, a Back) or why the replay is stuck; a divergence line only when there is one.</item>
/// <item>Details, hidden until ≡: the tape, floor and decision, the current record, the replay's status, and the speed slider.</item>
/// </list>
/// Everything is reachable with a controller or the keyboard alone (focus neighbours, <see cref="FocusKeeper"/>).
/// </summary>
internal static class ReplayOverlay
{
    private const float Width = 470;

    private static CanvasLayer? _layer;
    private static PanelContainer? _panel;
    private static ReplaySession? _session;
    private static Button? _back, _prevTurn, _play, _step, _nextTurn, _skip, _takeOver, _floors, _details, _attention;
    private static Label? _attentionText;
    // Co-op: "Watch as" and one button per player (docs/SEAT-CHOICE.md).
    private static HBoxContainer? _seatRow;
    private static readonly List<Button> SeatButtons = new();
    private static int _seatShown;
    private static bool _hasAttention;
    private static (int After, int UpTo)? _attentionAt;

    /// <summary>The Attention section is open (0.28.0). Off by default; it stays as set for the rest of the launch.</summary>
    public static bool ShowAttention { get; private set; }

    /// <summary>The tape has attention records, so the Attention toggle shows.</summary>
    public static bool AttentionShown => _hasAttention && _attention != null && GodotObject.IsInstanceValid(_attention) && _attention.Visible;

    /// <summary>The lines the Attention section shows now, for the UI check.</summary>
    public static string AttentionText => _attentionText != null && GodotObject.IsInstanceValid(_attentionText) && _attentionText.Visible ? _attentionText.Text : "";

    public static void ToggleAttention()
    {
        ShowAttention = !ShowAttention;
        if (_attention != null) _attention.Icon = UiKit.Texture(ShowAttention ? Glyph.Opened : Glyph.Closed);
        if (_attentionText != null) _attentionText.Visible = _hasAttention && ShowAttention;
        _attentionAt = null;
        ModEntry.Log($"overlay: attention {(ShowAttention ? "shown" : "hidden")}");
        LinkFocus();
        Refresh();
    }

    /// <summary>
    /// What the recording player looked at and was offered between the last decision before the one the replay waits at
    /// and that decision (its own record included: keys 33 and 34 describe the gap before the record that carries them).
    /// At the tape's end: since the last decision.
    /// </summary>
    private static void RefreshAttention(ReplayController? c)
    {
        if (_attentionText == null || !_attentionText.Visible || c == null) return;
        var steps = c.Script.Steps;
        int cursor = Math.Min(c.Cursor, steps.Count);
        int upTo = cursor < steps.Count ? steps[cursor].Record.Index : int.MaxValue;
        // The decision before, from the whole tape's script: a replay started from a checkpoint (a seek, a Back's load)
        // has no earlier steps of its own, and would otherwise list everything since the tape's start.
        var whole = _session?.WholeScript.Steps ?? steps;
        int after = whole.LastOrDefault(st => st.IsDecision && st.Record.Index < upTo)?.Record.Index ?? -1;
        if (_attentionAt == (after, upTo)) return;
        _attentionAt = (after, upTo);
        // The lines are the recording machine's (format spec 5.12). Watched as another seat (docs/SEAT-CHOICE.md), none is
        // the watched player's own: every entry is named by its player, and a first line says whose machine it was.
        int recording = c.Script.IsCoop && c.Script.RecordingPlayerId is { } me ? Math.Max(0, c.Script.SlotOf(me)) : 0;
        int local = c.Script.ViewsAnotherPlayer ? -1 : recording;
        var lines = AttentionLines.Between(c.Script.Records, after, upTo, local, ModelTitle);
        const int Max = 10;
        var text = lines.Take(Max).Select(l => l.Text).ToList();
        if (lines.Count > Max) text.Add(Texts.Get("overlay.attention_more", lines.Count - Max));
        if (lines.Count > Max) foreach (var l in lines.Skip(Max)) ModEntry.Log($"attention: {l.Text}");
        if (c.Script.ViewsAnotherPlayer && text.Count > 0) text.Insert(0, Texts.Get("overlay.attention_whose", PlayerNames.DisplayName(recording + 1)));
        _attentionText.Text = text.Count == 0 ? Texts.Get("overlay.attention_none") : string.Join("\n", text.Take(40).Select(t => TapeText.Plain(t)));
    }

    /// <summary>A model's title in the game's language (a card's with its upgrade), or null to fall back on its ID.</summary>
    private static string? ModelTitle(string id)
    {
        try
        {
            return MegaCrit.Sts2.Core.Models.ModelDb.GetByIdOrNull<MegaCrit.Sts2.Core.Models.AbstractModel>(MegaCrit.Sts2.Core.Models.ModelId.Deserialize(id)) switch
            {
                MegaCrit.Sts2.Core.Models.CardModel card => card.TitleLocString.GetFormattedText(),
                MegaCrit.Sts2.Core.Models.RelicModel relic => relic.Title.GetFormattedText(),
                MegaCrit.Sts2.Core.Models.PotionModel potion => potion.Title.GetFormattedText(),
                _ => null,
            };
        }
        catch { return null; }
    }
    private static Control? _charm;
    private static bool _keyDown, _stickDown;

    /// <summary>The tape charm in the top bar, or null.</summary>
    internal static Control? Charm => _charm != null && GodotObject.IsInstanceValid(_charm) && !_charm.IsQueuedForDeletion() ? _charm : null;
    private static bool _mouseDown;
    private static Control? _keyHint;
    private static NinePatchRect? _shadow;
    private static Label? _playedBy, _hint, _busy, _divergence, _title, _record, _status, _speedLabel, _tempoNote;
    private static HSlider? _speed;
    private static Button? _tempo;
    private static VBoxContainer? _detailsBox, _deckGroove, _lowerBox, _detailsGroove, _bodyBox;
    private static HBoxContainer? _speedRow, _transportRow, _keyBank;
    private static PanelContainer? _keyWell, _detailsWell, _lowerDeck;
    private static MarginContainer? _transportPad, _bodyPad;
    private static OverlaySkins.VhsBezel? _bezel;
    private static OverlaySkin _skin = OverlaySkin.Vhs;
    private static FloorStrip? _strip;
    private static FocusKeeper? _keeper;
    private static ulong _lastRefresh;
    private static bool _frameConnected;

    public static bool Visible => _layer != null && GodotObject.IsInstanceValid(_layer);
    public static FloorStrip? Strip => _strip;
    public static bool DetailsShown => _detailsBox?.Visible == true;

    /// <summary>The panel shows (its key, F8 by default, or the top bar's tape charm hide and show it; the replay goes on
    /// either way).</summary>
    public static bool PanelShown => _panel?.Visible == true;

    /// <summary>The floor strip shows (the Floors button hides and shows it).</summary>
    public static bool StripShown => _strip?.Root.Visible == true;

    /// <summary>The key that hides and shows the panel: <c>overlay_key</c> in Playback's <c>config.json</c>, F8 by default
    /// (the game binds F2 to its feedback screen).</summary>
    public static Key ToggleKey => PlaybackConfig.Current.OverlayKeyCode;

    /// <summary>"Start with the overlay hidden" holds now (0.54.0, docs/SHORTCUTS.md): no panel, no charm in the top bar, no tape on the loading
    /// screens; the shortcuts are the controls. Not while the player has the overlay up in this replay (0.57.0: its key, or the pause menu's Show
    /// overlay); dismissed again, the charm goes too.</summary>
    public static bool NeverShown => PlaybackConfig.Current.NeverShowOverlay && ReplaySession.Current is not { OverlayRevealed: true };

    /// <summary>The pause menu's Show overlay: the overlay is there as with the option off, until its key or the charm dismisses it.</summary>
    public static void Reveal()
    {
        if (_session is not { } s || _panel == null || !GodotObject.IsInstanceValid(_panel)) return;
        s.OverlayRevealed = true;
        ReplayLine.Remove();
        _panel.Visible = true;
        ModEntry.Log("overlay: shown from the pause menu");
        Refresh();
    }

    /// <summary>Whether the command can be given now: its button is on.</summary>
    private static bool Can(ReplayCommand command, ReplaySession s) => command switch
    {
        ReplayCommand.PreviousTurn => s.CanTurn && s.PreviousTurnTarget != null,
        ReplayCommand.NextTurn => s.CanTurn && s.NextTurnTarget != null,
        ReplayCommand.Back => s.CanBack,
        _ => s.Busy == null && s.Controller is { AtEnd: false },
    };

    /// <summary>One of the replay buttons pressed, or its shortcut. False when it can't be given now (nothing happens then).</summary>
    public static bool Press(ReplayCommand command)
    {
        if (_session is not { Ended: false, TakenOver: false } s || !Can(command, s)) return false;
        if (command is ReplayCommand.Back or ReplayCommand.Play or ReplayCommand.Step) DropChooser();
        switch (command)
        {
            case ReplayCommand.PreviousTurn: s.PreviousTurn(); break;
            case ReplayCommand.Back: s.Back(); break;
            case ReplayCommand.Play: s.TogglePlay(); break;
            case ReplayCommand.Step: s.Step(); break;
            case ReplayCommand.NextTurn: s.NextTurn(); break;
        }
        return true;
    }

    public static void Show(ReplaySession session)
    {
        Hide();
        _session = session;
        var tree = (SceneTree)Engine.GetMainLoop();
        _layer = new CanvasLayer { Layer = 120, Name = "CairnPlaybackOverlay" };
        _panel = new PanelContainer
        {
            AnchorLeft = 1, AnchorRight = 1, AnchorTop = 0, AnchorBottom = 0,
            OffsetLeft = -Width - 12, OffsetRight = -12, OffsetTop = TopBarBottom() + 8,
            // Grown to the left when its content is wider than Width (the tooltip style's margins, 0.18.9): never off the screen.
            GrowHorizontal = Control.GrowDirection.Begin,
            MouseFilter = Control.MouseFilterEnum.Stop,
            Name = "CairnOverlayPanel",
            Visible = !NeverShown,
            Theme = Cairn.Mods.TextsInGame.Theme(),
        };
        _panel.AddThemeStyleboxOverride("panel", UiKit.TipStyle());
        _shadow = UiKit.TipShadow();
        // The shadow is the panel's sibling, just before it (added with it below; moved with it in FollowGameScreens).
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 6);

        _bezel = new OverlaySkins.VhsBezel();
        _bezel.Root.Visible = false;
        box.AddChild(_bezel.Root);

        _transportRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _transportRow.AddThemeConstantOverride("separation", 6);
        _prevTurn = UiKit.GlyphButton(Glyph.PrevTurn, Texts.Get("overlay.prev_turn"), Texts.Get("overlay.prev_turn_tip"), () => Press(ReplayCommand.PreviousTurn));
        _back = UiKit.GlyphButton(Glyph.Back, Texts.Get("overlay.back"), Texts.Get("overlay.back_tip"), () => Press(ReplayCommand.Back));
        _play = UiKit.GlyphButton(Glyph.Play, Texts.Get("overlay.play"), Texts.Get("overlay.play_tip"), () => Press(ReplayCommand.Play));
        _step = UiKit.GlyphButton(Glyph.Step, Texts.Get("overlay.step"), Texts.Get("overlay.step_tip"), () => Press(ReplayCommand.Step));
        _nextTurn = UiKit.GlyphButton(Glyph.NextTurn, Texts.Get("overlay.next_turn"), Texts.Get("overlay.next_turn_tip"), () => Press(ReplayCommand.NextTurn));
        _skip = UiKit.GlyphButton(Glyph.Skip, Texts.Get("overlay.skip"), Texts.Get("overlay.skip_tip"), () => _session?.Skip());
        // Take over (docs/TAKE-OVER.md): pressed again (Resume replay) before the player moves, it is called off.
        _takeOver = UiKit.GlyphButton(Glyph.TakeOver, Texts.Get("overlay.take_over"), Texts.Get("overlay.take_over_tip"), () => { DropChooser(); if (_session is { TakeOverPending: true } s) s.ResumeReplay(); else _session?.TakeOver(); });
        _details = UiKit.GlyphButton(Glyph.Details, Texts.Get("overlay.details"), Texts.Get("overlay.details_tip"), ToggleDetails);

        _keyBank = new HBoxContainer { Name = "CairnKeyBank", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _keyBank.AddThemeConstantOverride("separation", 0);
        foreach (var b in new[] { _prevTurn, _back, _play, _step, _nextTurn, _skip, _takeOver }) _keyBank.AddChild(b);
        _keyWell = new PanelContainer { Name = "CairnKeyWell", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _keyWell.AddChild(_keyBank);
        _detailsWell = new PanelContainer { Name = "CairnDetailsWell", SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd };
        _detailsWell.AddChild(_details);
        _transportRow.AddChild(_keyWell);
        _transportRow.AddChild(_detailsWell);
        _transportPad = new MarginContainer { Name = "CairnTransportPad", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _transportPad.AddChild(_transportRow);
        box.AddChild(_transportPad);

        _deckGroove = OverlaySkins.MakeGroove("CairnVhsDeckGroove");
        _deckGroove.Visible = false;
        box.AddChild(_deckGroove);

        _bodyPad = new MarginContainer { Name = "CairnBodyPad", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _bodyBox = new VBoxContainer { Name = "CairnBodyBox" };
        _bodyBox.AddThemeConstantOverride("separation", 6);
        _bodyPad.AddChild(_bodyBox);
        box.AddChild(_bodyPad);

        BuildSeatRow(session, _bodyBox);

        _divergence = UiKit.Label(14, UiKit.Warn, width: Width - 20);
        _bodyBox.AddChild(_divergence);

        _lowerDeck = new PanelContainer { Name = "CairnLowerDeck", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _lowerBox = new VBoxContainer { Name = "CairnLowerBox" };
        _lowerBox.AddThemeConstantOverride("separation", 6);
        _lowerDeck.AddChild(_lowerBox);
        _bodyBox.AddChild(_lowerDeck);

        // A floor with a chooser is underlined while its points are offered (0.18.11, the user's look); Back, Play and Step
        // close the chooser and the underline goes back to the replay's floor (DropChooser). A fight floor's chooser offers
        // its turns too (0.19.2): a tick picked seeks to the turn and leaves the chooser up, that turn marked.
        _strip = new FloorStrip(session.Rooms, (room, point) => _session?.SeekTo(room.Floor, point), Width - 36, room => _strip?.Mark(room.Floor),
            turnsOf: room => _session?.FightOf(room), onTurn: (fight, turn) => _session?.SeekTurn(fight, turn));
        // The strip as a section that collapses: its header, a triangle down while it shows and up while it is collapsed
        // (0.20.1, the user's look; a 'Floors' button in the row before).
        _floors = new Button
        {
            Flat = true, Text = Texts.Get("overlay.floors"), Icon = UiKit.Texture(Glyph.Opened), Alignment = HorizontalAlignment.Left,
            TooltipText = UiKit.Tip("overlay.floors", "overlay.floors_tip"), Name = "CairnFloors",
        };
        _floors.AccessibilityName = _floors.Text;
        _floors.AddThemeFontSizeOverride("font_size", 13);
        _floors.AddThemeColorOverride("font_color", UiKit.Dim);
        UiKit.Wire(_floors, ToggleStrip);
        _lowerBox.AddChild(_floors);
        _lowerBox.AddChild(_strip.Root);
        // The line for a load, a Back, a stuck step or a refused move: under the strip (0.18.9, the user's look).
        _busy = UiKit.Label(14, new Color(0.75f, 0.9f, 1f), width: Width - 36);
        _lowerBox.AddChild(_busy);
        // Whose play this is, by the name they typed (0.59.0, docs/design/player-name.md): there from the start to the end for a tape
        // with a name, so nothing moves at a hand-off; not there at all for another.
        _parts = Cairn.Tape.PlayedParts.Of(session.Tape.Tape.Header);
        _playedBy = UiKit.Label(13, UiKit.Text, width: Width - 36);
        _playedBy.Name = "CairnPlayedByLine";
        _playedBy.Visible = _parts.Any(p => p.Name != null);
        _lowerBox.AddChild(_playedBy);

        // Attention (0.28.0, format spec 5.12): what the recording player looked at and was offered before the decision
        // the replay waits at. A section that opens and closes like Floors, closed by default; not there at all on a tape
        // without attention records.
        _hasAttention = session.Tape.Tape.Records.Any(r => !r.Superseded && (r.Value.Get(33) != null || r.Value.Get(34) != null));
        _attention = new Button
        {
            Flat = true, Text = Texts.Get("overlay.attention"), Icon = UiKit.Texture(ShowAttention ? Glyph.Opened : Glyph.Closed), Alignment = HorizontalAlignment.Left,
            TooltipText = UiKit.Tip("overlay.attention", "overlay.attention_tip"),
            Name = "CairnAttention", Visible = _hasAttention,
        };
        _attention.AccessibilityName = _attention.Text;
        _attention.AddThemeFontSizeOverride("font_size", 13);
        _attention.AddThemeColorOverride("font_color", UiKit.Dim);
        UiKit.Wire(_attention, ToggleAttention);
        _lowerBox.AddChild(_attention);
        _attentionText = UiKit.Label(13, UiKit.Text, width: Width - 36);
        _attentionText.Name = "CairnAttentionLines";
        _attentionText.Visible = _hasAttention && ShowAttention;
        _lowerBox.AddChild(_attentionText);
        _attentionAt = null;

        // The focused control's line: the panel's last row, over the details (0.35.2, the user's look: under the buttons it
        // moved the rows below it as it came and went).
        // In full, on as many lines as it takes (0.35.3: it was cut off at the panel's edge); see UpdateHint for the details.
        _hint = UiKit.Label(13, UiKit.Dim, width: Width - 36);
        _lowerBox.AddChild(_hint);

        _detailsBox = new VBoxContainer { Visible = false, Name = "CairnOverlayDetails" };
        _detailsBox.AddThemeConstantOverride("separation", 5);
        _detailsGroove = OverlaySkins.MakeGroove("CairnVhsDetailsGroove");
        _detailsGroove.Visible = false;
        _detailsBox.AddChild(_detailsGroove);
        _title = UiKit.Label(16, UiKit.Gold, width: Width - 36);
        _record = UiKit.Label(13, UiKit.Text, width: Width - 36);
        _status = UiKit.Label(13, new Color(0.75f, 0.9f, 1f), width: Width - 36);
        // The speed row is the details' first, and only there (0.35.2, the user's look; from 0.18.9 Play brought it up over
        // the strip): nothing moves as Play starts and stops, and the texts under it, which grow and shrink, don't move it.
        _speedRow = new HBoxContainer { Name = "CairnSpeedRow" };
        _speedLabel = UiKit.Label(14, UiKit.Text, wrap: false, 130);
        _speed = new HSlider
        {
            MinValue = 0, MaxValue = 1, Step = 0.01,
            Value = SpeedScale.ToSlider(session.Speed),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            TooltipText = UiKit.Tip("overlay.speed", "overlay.speed_tip"),
            FocusMode = Control.FocusModeEnum.All,
            Name = "CairnSpeed",
        };
        _speed.AccessibilityName = Texts.Get("overlay.speed");
        _speed.AddThemeStyleboxOverride("focus", UiKit.FocusStyle());
        _speed.ValueChanged += v => { if (_session != null) _session.Speed = SpeedScale.FromSlider(v); Refresh(); };
        // Recorded tempo (docs/DECISION-TIMING.md): each decision as long after the last as the player took; moving the
        // slider leaves it. Disabled on a tape without timing.
        _tempo = new Button
        {
            Text = Texts.Get("overlay.as_played"), ToggleMode = true, Name = "CairnTempo", FocusMode = Control.FocusModeEnum.All,
            TooltipText = UiKit.Tip("overlay.tempo", "overlay.tempo_tip"),
        };
        _tempo.AccessibilityName = Texts.Get("overlay.tempo");
        _tempo.AddThemeFontSizeOverride("font_size", 13);
        _tempo.AddThemeStyleboxOverride("focus", UiKit.FocusStyle());
        UiKit.Wire(_tempo, () => { DropChooser(); _session?.ToggleRecordedTempo(); });
        _speedRow.AddChild(_speedLabel);
        _speedRow.AddChild(_speed);
        _speedRow.AddChild(_tempo);
        _detailsBox.AddChild(_speedRow);
        _tempoNote = UiKit.Label(13, UiKit.Dim, width: Width - 36);
        _tempoNote.Name = "CairnTempoNote";
        _tempoNote.Visible = false;
        _detailsBox.AddChild(_tempoNote);
        _detailsBox.AddChild(_title);
        _detailsBox.AddChild(_record);
        _detailsBox.AddChild(_status);
        _lowerBox.AddChild(_detailsBox);

        _panel.AddChild(box);
        if (_shadow != null) _layer.AddChild(_shadow);
        _layer.AddChild(_panel);
        tree.Root.AddChild(_layer);
        DrawingOff.Keep(_layer); // drawn over a Back's still while the game under it is not (hidden under the whole loading screen, 0.18.3)
        LinkFocus();

        _keeper = new FocusKeeper(_panel, Nearest);
        session.Changed += Refresh;
        PlaybackConfig.SkinChanged += OnSkinChanged;
        tree.ProcessFrame += OnFrame;
        _frameConnected = true;
        ApplySkin(PlaybackConfig.Current.Skin);
        if (_panel.Visible && FocusKeeper.WantsFocus()) _keeper.Grab();
    }

    /// <summary>
    /// Co-op tapes: a row under the buttons, "Watch as" and a button per player (docs/SEAT-CHOICE.md). The player watched
    /// now is lit and disabled; another goes on as that player from the decision the replay waits at
    /// (<see cref="ReplaySession.WatchAs"/>). Not there for a single-player tape.
    /// </summary>
    private static void BuildSeatRow(ReplaySession session, VBoxContainer box)
    {
        SeatButtons.Clear();
        _seatRow = null;
        int seats = session.Seats;
        if (seats < 2) return;
        _seatRow = new HBoxContainer { Name = "CairnSeatRow" };
        _seatRow.AddThemeConstantOverride("separation", 6);
        var label = UiKit.Label(13, UiKit.Dim, wrap: false);
        label.Text = Texts.Get("overlay.watch_as");
        label.VerticalAlignment = VerticalAlignment.Center;
        _seatRow.AddChild(label);
        for (int p = 1; p <= seats; p++)
        {
            int player = p;
            // Each player's character portrait, as Run History's player icons (0.31.5, the user's ask): the watched one in
            // full colour, the others greyed by the same shader settings. "Player N" until the run's characters are known.
            var b = new Button { Text = Texts.Get("player.name", player), Flat = true, Name = $"CairnSeat{player}", CustomMinimumSize = new Vector2(0, 40) };
            b.AddThemeFontSizeOverride("font_size", 13);
            b.AccessibilityName = Texts.Get("overlay.watch_player", Texts.Get("player.name", player));
            var icon = new TextureRect
            {
                Name = "Portrait", MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            };
            icon.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            icon.OffsetLeft = icon.OffsetTop = 2;
            icon.OffsetRight = icon.OffsetBottom = -2;
            b.AddChild(icon);
            UiKit.Wire(b, () => { DropChooser(); _session?.WatchAs(player); });
            OverlaySkins.ApplyHeldLook(b, _skin);
            SeatButtons.Add(b);
            _seatRow.AddChild(b);
        }
        box.AddChild(_seatRow);
    }

    private static readonly StringName HsvS = new("s"), HsvV = new("v");
    private static Material? _portraitMaterial;
    private static bool _portraitMaterialTried;

    /// <summary>The material of Run History's player icon (the game's HSV shader), to grey a portrait as it does; null
    /// when the scene has none.</summary>
    private static Material? PortraitMaterial()
    {
        if (_portraitMaterialTried) return _portraitMaterial;
        _portraitMaterialTried = true;
        try
        {
            var scene = MegaCrit.Sts2.Core.Assets.PreloadManager.Cache.GetScene(
                MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen.NRunHistoryPlayerIcon.scenePath);
            var inst = scene.Instantiate(PackedScene.GenEditState.Disabled);
            _portraitMaterial = (inst.GetNodeOrNull<TextureRect>("%Icon")?.Material as ShaderMaterial)?.Duplicate() as Material;
            inst.Free();
        }
        catch (Exception ex) { ModEntry.LogError("Overlay: the portrait shader: " + ex.Message); }
        return _portraitMaterial;
    }

    /// <summary>The seat's button shows the player's character portrait, lit or greyed.</summary>
    private static void ShowPortrait(Button b, int player, bool lit)
    {
        if (b.GetNodeOrNull<TextureRect>("Portrait") is not { } icon) return;
        if (icon.Texture == null)
        {
            try
            {
                var players = MegaCrit.Sts2.Core.Runs.RunManager.Instance.DebugOnlyGetState()?.Players;
                if (players != null && player - 1 < players.Count && players[player - 1].Character?.IconTexture is { } tex)
                {
                    icon.Texture = tex;
                    if (PortraitMaterial()?.Duplicate() is Material m) icon.Material = m;
                    b.Text = "";
                    b.CustomMinimumSize = new Vector2(40, 40);
                    icon.Visible = true;
                }
            }
            catch (Exception ex) { ModEntry.LogError("Overlay: a seat's portrait: " + ex.Message); }
        }
        if (icon.Texture == null) return;
        if (icon.Material is ShaderMaterial sm)
        {
            sm.SetShaderParameter(HsvS, lit ? 1f : 0.3f);
            sm.SetShaderParameter(HsvV, lit ? 1f : 0.55f);
            icon.Modulate = Colors.White;
        }
        else icon.Modulate = lit ? Colors.White : new Color(0.55f, 0.55f, 0.55f);
    }

    /// <summary>The seat buttons follow the session: the watched player lit, the rest pressable while the replay waits.</summary>
    private static void RefreshSeats(ReplaySession s)
    {
        if (_seatRow == null || !GodotObject.IsInstanceValid(_seatRow)) return;
        int watched = s.WatchedPlayer, recording = s.RecordingPlayer;
        // Another seat watched now: the attention lines are named again.
        if (watched != _seatShown) { _seatShown = watched; _attentionAt = null; }
        string recName = PlayerNames.DisplayName(recording);
        for (int i = 0; i < SeatButtons.Count; i++)
        {
            var b = SeatButtons[i];
            int player = i + 1;
            bool current = player == watched;
            string name = PlayerNames.DisplayName(player);
            b.Disabled = current || !s.CanWatch;
            b.AddThemeColorOverride("font_color", current ? UiKit.Gold : UiKit.Text);
            b.AddThemeColorOverride("font_disabled_color", current ? UiKit.Gold : UiKit.Dim);
            ShowPortrait(b, player, current);
            if (b.GetNodeOrNull<TextureRect>("Portrait")?.Texture == null) b.Text = name;
            b.AccessibilityName = Texts.Get("overlay.watch_player", name);
            string whose = player == recording ? Texts.Get("overlay.own_tape") : Texts.Get("overlay.tape_of", recName);
            b.TooltipText = current
                ? Texts.Get("overlay.watched_now", name, whose)
                : NotNow(Texts.Get("overlay.watch_tip", name, whose), !s.CanWatch && !s.Ended ? Texts.Get("overlay.watch_wait") : null);
        }
    }

    public static void Hide()
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        // Take over with the focus still on the overlay (a move by a game key): the game's screen gets it, or a player
        // with a controller or the keyboard would have none until the game's next grab.
        if (_session is { TakenOver: true } && HasFocus())
            Callable.From(() =>
            {
                try { MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext.ActiveScreenContext.Instance.FocusOnDefaultControl(); }
                catch (Exception ex) { ModEntry.LogError("overlay: " + ex.Message); }
            }).CallDeferred();
        GameFocus.LetGo();
        ReplayLine.Remove();
        if (_frameConnected) tree.ProcessFrame -= OnFrame;
        if (_charm != null && GodotObject.IsInstanceValid(_charm)) _charm.QueueFree();
        _charm = null;
        CharmNavigation.Relink(); // the bar's links no longer lead to it
        _frameConnected = false;
        if (_session != null) _session.Changed -= Refresh;
        PlaybackConfig.SkinChanged -= OnSkinChanged;
        // A panel under the game's screens is not in the layer.
        if (_panel != null && GodotObject.IsInstanceValid(_panel) && _panel.GetParent() != _layer) _panel.QueueFree();
        if (_shadow != null && GodotObject.IsInstanceValid(_shadow) && _shadow.GetParent() != _layer) _shadow.QueueFree();
        if (_layer != null && GodotObject.IsInstanceValid(_layer)) _layer.QueueFree();
        _layer = null;
        _panel = null;
        _shadow = null;
        _bezel = null;
        _transportRow = null;
        _keyBank = null;
        _keyWell = null;
        _detailsWell = null;
        _deckGroove = null;
        _transportPad = null;
        _bodyPad = null;
        _bodyBox = null;
        _lowerDeck = null;
        _lowerBox = null;
        _detailsGroove = null;
        _strip = null;
        _attention = null;
        _attentionText = null;
        _hasAttention = false;
        _keeper = null;
        _hadFocus = false;
        _session = null;
    }

    public static void ToggleDetails()
    {
        if (_detailsBox == null) return;
        _detailsBox.Visible = !_detailsBox.Visible;
        LinkFocus();
        Refresh();
    }

    public static void ToggleStrip()
    {
        if (_strip == null) return;
        _strip.Root.Visible = !_strip.Root.Visible;
        if (_floors != null) _floors.Icon = UiKit.Texture(_strip.Root.Visible ? Glyph.Opened : Glyph.Closed);
        LinkFocus();
        Refresh();
    }

    /// <summary>
    /// The overlay's key (and a controller's way in, the charm): with a controller or the keyboard, a shown panel without the focus
    /// takes it, a focused one hides; with the mouse it hides or shows. A hidden panel gives the focus back to the game's
    /// screen. While the panel is shown the keys' focus is its own (<see cref="GameFocus"/>, 0.34.2; before, it never took it by
    /// itself): the game's own keys (W for the potions, the deck's, the map's) borrow it.
    /// </summary>
    public static void TogglePanel(bool fromKey, string from = "key")
    {
        if (_panel == null || _keeper == null) { ModEntry.Log($"overlay: {from} pressed with no panel"); return; }
        ModEntry.Log($"overlay: {from} pressed (panel {(_panel.Visible ? "shown" : "hidden")}, input {(FocusKeeper.WantsFocus() ? "keys" : "mouse")})");
        bool keys = FocusKeeper.WantsFocus();
        if (_panel.Visible && keys && fromKey && !HasFocus()) { _keeper.Grab(); Refresh(); return; }
        // Before: hiding the panel drops its focus at once. The charm pressed with the focus on it (a controller's A) leaves
        // it too: to the game's screen as the panel hides, to the panel as it shows.
        bool had = HasFocus() || Charm?.HasFocus() == true;
        _panel.Visible = !_panel.Visible;
        // "Start with the overlay hidden" (0.57.0, the user's ask): the key brings it up all the same, the charm with it, and takes both away.
        bool never = PlaybackConfig.Current.NeverShowOverlay && _session != null;
        if (never)
        {
            _session!.OverlayRevealed = _panel.Visible;
            if (_panel.Visible) ReplayLine.Remove(); else ReplayLine.Seen(_session);
        }
        if (!_panel.Visible) GameFocus.LetGo();
        if (_panel.Visible) { if (keys) _keeper.Grab(); }
        else if (had)
        {
            _panel.GetViewport()?.GuiReleaseFocus();
            try { MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext.ActiveScreenContext.Instance.FocusOnDefaultControl(); }
            catch (Exception ex) { ModEntry.LogError("overlay: " + ex.Message); }
        }
        if (never && !_panel.Visible) TakeCharmOut();
        Refresh();
    }

    internal static bool HasFocus() => _panel != null && GodotObject.IsInstanceValid(_panel) && _panel.GetViewport()?.GuiGetFocusOwner() is { } f && UiKit.Contains(_panel, f);

    /// <summary>For the UI check: where a shown panel sits, and "off the screen" when it is not all on it.</summary>
    private static string PanelPlace()
    {
        if (_panel == null || !PanelShown || _panel.GetViewport() is not { } vp) return "";
        var r = _panel.GetGlobalRect();
        bool on = vp.GetVisibleRect().Encloses(r);
        return $" at y {r.Position.Y:0}" + (on ? "" : " off the screen") + (!PanelUnder ? "" : _panel!.MouseBehaviorRecursive == Control.MouseBehaviorRecursiveEnum.Disabled ? " under the game's screen" : " under the game's tooltips") + (_layer?.Visible == false ? " under the loading screen" : "");
    }

    /// <summary>
    /// The bottom of the game's top bar (the panel sits under it), else 80 px. The bar's row, its right-hand buttons
    /// (the game's <c>RightAlignedStuff</c>): the <c>NTopBar</c> node itself spans the whole screen, and under its bottom the panel was
    /// off the screen (0.12.0 to 0.18.2), or at its foot when the game slid the bar up for the pause menu. Where the bar
    /// rests, not where its slide has it (0.18.4: the game slides it up and down by the bar's own position as a screen of
    /// its opens and closes, and the panel went up and down with it).
    /// </summary>
    private static float TopBarBottom()
    {
        try
        {
            if (MegaCrit.Sts2.Core.Nodes.NRun.Instance?.GlobalUi?.TopBar is { } bar && GodotObject.IsInstanceValid(bar) && bar.IsVisibleInTree()
                && bar.GetNodeOrNull<Control>("RightAlignedStuff") is { } row && GodotObject.IsInstanceValid(row))
                return Math.Clamp(row.GetGlobalRect().End.Y - bar.Position.Y, 4f, 200f);
        }
        catch (Exception) { }
        return 80;
    }

    /// <summary>
    /// The tape charm in the game's top bar, left of the map, as the map and settings are: shows and hides the panel. Put
    /// back whenever the run's top bar is new (a load builds another).
    /// </summary>
    private static void KeepCharm()
    {
        if (NeverShown) return; // taken out as the overlay was dismissed (TakeCharmOut)
        if (_charm != null && GodotObject.IsInstanceValid(_charm) && _charm.IsInsideTree()) return;
        _charm = null;
        var bar = MegaCrit.Sts2.Core.Nodes.NRun.Instance?.GlobalUi?.TopBar;
        if (bar == null || !GodotObject.IsInstanceValid(bar) || bar.Map is not { } map || map.GetParent() is not Container parent) return;
        var charm = TapeCharm.Create(Math.Max(48, map.Size.Y), Texts.Get("overlay.charm_tip", ToggleKey), () => TogglePanel(fromKey: false, "charm"));
        charm.Theme = Cairn.Mods.TextsInGame.Theme();
        parent.AddChild(charm);
        parent.MoveChild(charm, map.GetIndex());
        _charm = charm;
        AddKeyHint(charm);
        charm.GetTree().CreateTimer(0.1, ignoreTimeScale: true).Timeout += CharmNavigation.Relink; // once the bar has laid it out
        charm.GetTree().CreateTimer(3, ignoreTimeScale: true).Timeout += () => CharmCapture.Take(charm, "put in");
    }

    /// <summary>The charm out of the top bar, and out of the row the arrows move along there.</summary>
    private static void TakeCharmOut()
    {
        if (Charm is not { } charm) return;
        CharmNavigation.Unlink(charm);
        charm.Visible = false;
        charm.QueueFree(); // not at once: it may be its own press that led here
        _charm = null;
        _keyHint = null;
        _keyIcons = [];
        CharmNavigation.Relink();
    }

    /// <summary>
    /// The key's chiclet on the charm (0.18.4): in keyboard-only mode the game shows each top-bar button's key under it
    /// (the button's <c>HotkeyIcon</c>, its <c>KeyboardIcon</c>: a key cap and a label). The charm gets a copy of one,
    /// labelled with the overlay's key. 0.33.1: it follows whichever top-bar button's chiclet is shown, not the map's
    /// alone: in co-op the game hides the map button (the bar shows the act's floors in its place), so its chiclet never
    /// showed and the charm's went with it (the user's windowed look at 0.32.1: "gone entirely").
    /// </summary>
    private static void AddKeyHint(Control charm)
    {
        _keyHint = null;
        _keyIcons = [];
        if (charm.GetParent() is not Node row) return;
        foreach (var button in row.GetChildren().OfType<Control>())
            if (button != charm && button.GetNodeOrNull<Control>(KeyIconPath) is { } icon) _keyIcons.Add((button, icon));
        if (_keyIcons.Count == 0 || _keyIcons[0].Icon.Duplicate() is not Control hint) return;
        hint.Name = "CairnKeyHint";
        hint.Visible = false;
        hint.MouseBehaviorRecursive = Control.MouseBehaviorRecursiveEnum.Disabled;
        charm.AddChild(hint);
        hint.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
        foreach (var label in All(hint).OfType<Label>()) label.Text = ToggleKey == Key.Escape ? "Esc" : ToggleKey.ToString();
        hint.ResetSize();
        _keyHint = hint;
    }

    private const string KeyIconPath = "Control/HotkeyIcon/KeyboardIcon";

    /// <summary>The top bar's buttons beside the charm that have a key chiclet, and theirs.</summary>
    private static List<(Control Button, Control Icon)> _keyIcons = [];

    private static IEnumerable<Node> All(Node n)
    {
        yield return n;
        foreach (var child in n.GetChildren()) foreach (var d in All(child)) yield return d;
    }

    /// <summary>The first live top-bar chiclet shown, else null.</summary>
    private static (Control Button, Control Icon)? ShownKeyIcon()
    {
        foreach (var k in _keyIcons)
            if (GodotObject.IsInstanceValid(k.Button) && GodotObject.IsInstanceValid(k.Icon) && k.Icon.IsVisibleInTree()) return k;
        return null;
    }

    /// <summary>For the UI check's layout: the game's chiclet the charm's follows and the charm's, size and scale on screen.</summary>
    public static string KeyHintFacts()
    {
        if (_keyHint == null || !GodotObject.IsInstanceValid(_keyHint)) return "no key hint";
        var shown = ShownKeyIcon();
        string game = shown is { } k ? $"{k.Button.Name} key on screen {k.Icon.GetGlobalRect().Size}"
            : "no game key shown (" + string.Join(", ", _keyIcons.Select(i => i.Button.Name)) + ")";
        string text = string.Join("/", All(_keyHint).OfType<Label>().Select(l => l.Text));
        return $"{game}; charm key '{text}' on screen {_keyHint.GetGlobalRect().Size} at {_keyHint.GetGlobalRect().Position} shown {_keyHint.IsVisibleInTree()}"
            + (shown is { } g ? $"; room above and below the text: {KeyPadding(g.Icon)} on the game's, {KeyPadding(_keyHint)} on the charm's" : "");
    }

    /// <summary>The room above and below a chiclet's text inside its cap, in its own pixels.</summary>
    private static Vector2 KeyPadding(Control cap)
    {
        if (All(cap).OfType<Label>().FirstOrDefault() is not { } label) return Vector2.Zero;
        float top = label.GlobalPosition.Y - cap.GlobalPosition.Y, scale = cap.GetGlobalTransform().Scale.Y;
        return new Vector2(top / scale, cap.Size.Y - top / scale - label.Size.Y);
    }

    /// <summary>
    /// For the UI check: why the charm's chiclet is wrong, else null. A game chiclet is shown and the charm's is not, is
    /// drawn at another scale than the game's, has other room above and below its text (0.34.6), is not at the charm's
    /// lower left, or is off the screen.
    /// </summary>
    public static string? KeyHintProblem()
    {
        if (ShownKeyIcon() is not { } k) return null;
        if (_keyHint == null || !GodotObject.IsInstanceValid(_keyHint)) return $"{k.Button.Name}'s key chiclet is shown and the charm has none";
        if (!_keyHint.IsVisibleInTree()) return $"{k.Button.Name}'s key chiclet is shown and the charm's is hidden";
        var ours = _keyHint.GetGlobalRect();
        var (scale, game) = (_keyHint.GetGlobalTransform().Scale, k.Icon.GetGlobalTransform().Scale);
        if (!scale.IsEqualApprox(game)) return $"the charm's key chiclet is drawn at scale {scale}, {k.Button.Name}'s at {game}";
        var (padding, theirs) = (KeyPadding(_keyHint), KeyPadding(k.Icon));
        if (padding.DistanceTo(theirs) > 1) return $"the charm's key chiclet has {padding} above and below its text, {k.Button.Name}'s {theirs}";
        if (_charm == null || !GodotObject.IsInstanceValid(_charm)) return "no charm";
        var (at, middle) = (ours.GetCenter(), _charm.GetGlobalRect().GetCenter());
        if (at.X >= middle.X || at.Y <= middle.Y) return $"the charm's key chiclet at {ours} is not at the lower left of the charm ({_charm.GetGlobalRect()})";
        if (_keyHint.GetViewport() is { } vp && !vp.GetVisibleRect().Encloses(ours)) return $"the charm's key chiclet at {ours} is off the screen";
        return null;
    }

    /// <summary>The chiclet shows when a top-bar button's does, placed on the charm as that one is on its button.</summary>
    private static void FollowKeyHint()
    {
        if (_keyHint == null || !GodotObject.IsInstanceValid(_keyHint) || _charm == null || !GodotObject.IsInstanceValid(_charm)) return;
        var shown = ShownKeyIcon();
        if (_keyHint.Visible != shown.HasValue) _keyHint.Visible = shown.HasValue;
        if (shown is not { } k) return;
        // The game's chiclet is drawn scaled (its HotkeyIcon's scale): the copy takes the same scale on screen (0.18.6).
        // 0.33.1 drew it larger; the user wanted 0.32.1's size back (0.33.5), then the game's room above and below the text
        // (0.34.6): the game's cap is laid out 64 high, the copy only as tall as its text (39).
        var scale = k.Icon.GetGlobalTransform().Scale / _charm.GetGlobalTransform().Scale;
        if (_keyHint.Scale != scale) _keyHint.Scale = scale;
        if (!Mathf.IsEqualApprox(_keyHint.Size.Y, k.Icon.Size.Y)) _keyHint.Size = new Vector2(_keyHint.Size.X, k.Icon.Size.Y);
        // Its own width (its key's label), centred where the game's is on its button: the lower left.
        var centre = k.Icon.GetGlobalRect().GetCenter() - k.Button.GlobalPosition + _charm.GlobalPosition;
        _keyHint.GlobalPosition = centre - _keyHint.Size * scale / 2;
    }

    /// <summary>
    /// A left click inside the shown panel that the panel's controls did not get is logged with what got it (0.18.4: the
    /// user's clicks on the floor strip did nothing in a window, and a headless game takes no mouse to test it).
    /// </summary>
    private static void WatchClicks()
    {
        bool down = Input.IsMouseButtonPressed(MouseButton.Left);
        if (down && !_mouseDown && PanelShown && _panel!.GetViewport() is { } vp)
        {
            var at = _panel.GetGlobalMousePosition();
            if (_panel.GetGlobalRect().HasPoint(at))
            {
                var hovered = vp.GuiGetHoveredControl();
                if (hovered == null || (hovered != _panel && !_panel.IsAncestorOf(hovered)))
                    ModEntry.Log($"overlay: a click on the panel at {at} went to {(hovered == null ? "nothing" : $"{hovered.GetPath()} ({hovered.GetType().Name})")}; "
                        + $"panel {(PanelUnder ? "under the game's screen" : "on its layer")}, layer {(_layer?.Visible == true ? "shown" : "hidden")}, mouse {_panel.MouseBehaviorRecursive}, cull mask {vp.CanvasCullMask}");
            }
        }
        _mouseDown = down;
    }

    /// <summary>
    /// The panel's rows of controls from top to bottom as they are drawn (0.34.6): the buttons, the seats, the Floors
    /// header, the strip, the Attention header, and with the details open the speed slider and the "As played" button. The
    /// slider takes left and right for its value, so the button beside it is a row of its own, under it.
    /// </summary>
    private static List<Control[]> FocusRows()
    {
        var rows = new List<Control[]>();
        if (_panel == null || !GodotObject.IsInstanceValid(_panel)) return rows;
        void Scan(Node container)
        {
            foreach (var child in container.GetChildren())
            {
                if (child == _transportRow) rows.Add(Transport());
                else if (child == _seatRow) rows.Add(SeatButtons.ToArray<Control>());
                else if (child == _floors) rows.Add([_floors!]);
                else if (child == _strip?.Root) rows.Add(_strip.Buttons.ToArray<Control>());
                else if (child == _detailsBox) { rows.Add([_speed!]); rows.Add([_tempo!]); }
                else if (child == _attention) rows.Add([_attention!]);
                else if (child is MarginContainer or PanelContainer or VBoxContainer && child != _bezel?.Root) Scan(child);
            }
        }
        Scan(_panel);
        return rows;
    }

    private static Control[] Transport() => [_prevTurn!, _back!, _play!, _step!, _nextTurn!, _skip!, _takeOver!, _details!];

    /// <summary>The control and all above it up to the panel are shown (the panel itself may be hidden).</summary>
    private static bool Shown(Control? c)
    {
        if (c == null || !GodotObject.IsInstanceValid(c)) return false;
        for (Node? n = c; n != null; n = n.GetParent())
        {
            if (n == _panel) return true;
            if (n is CanvasItem { Visible: false }) return false;
        }
        return false;
    }

    /// <summary>Shown and not greyed out: the focus may be on it.</summary>
    private static bool Usable(Control? c) => Shown(c) && c is not BaseButton { Disabled: true };

    /// <summary>The control a row is entered at: Play or the nearest to it, the strip's marked floor, else the first that
    /// will do. Null when none will.</summary>
    private static Control? EntryOf(Control[] row, Func<Control?, bool> ok)
    {
        var wanted = row.Contains(_play) ? _play : _strip != null && row.Length > 0 && row[0] == _strip.Buttons.FirstOrDefault() ? _strip.ButtonFor(_strip.Marked > 0 ? _strip.Marked : 1) : row.FirstOrDefault();
        return wanted == null ? null : NearestInRow(row, Array.IndexOf(row, wanted), ok);
    }

    /// <summary>The control at <paramref name="at"/> when it will do, else the nearest to its left or right that will,
    /// counted in shown controls (the left one of two as near).</summary>
    private static Control? NearestInRow(Control[] row, int at, Func<Control?, bool> ok)
    {
        if (at < 0) return null;
        if (ok(row[at])) return row[at];
        var (left, leftSteps) = Walk(row, at, -1, ok);
        var (right, rightSteps) = Walk(row, at, 1, ok);
        return left == null ? right : right == null || leftSteps <= rightSteps ? left : right;
    }

    /// <summary>The first control that will do from <paramref name="at"/> that way, and how many shown ones away it is.</summary>
    private static (Control? Found, int Steps) Walk(Control[] row, int at, int way, Func<Control?, bool> ok)
    {
        int steps = 0;
        for (int i = at + way; i >= 0 && i < row.Length; i += way)
        {
            if (Shown(row[i])) steps++;
            if (ok(row[i])) return (row[i], steps);
        }
        return (null, steps);
    }

    /// <summary>The replay is starting, or a load, a Back or a seek is under way: every button is greyed for it and comes
    /// back after it, so the focus stays on the one that was pressed.</summary>
    private static bool HoldsFocus => _session is { } s && (s.Busy != null || s.Controller == null && s.Notice == null && !s.Ended);

    /// <summary>
    /// Where the focus goes for <paramref name="last"/>, the control that had it (0.34.6): itself while it is usable (while
    /// something is under way: shown), else the nearest usable one to its left or right, else the nearest row's, above
    /// first. From the speed row as the details close: the Details button. From the point chooser that closed: its floor on the strip.
    /// Play, or the nearest to it, when nothing had it.
    /// </summary>
    private static Control? Nearest(Control? last)
    {
        if (_strip == null || _play == null || !GodotObject.IsInstanceValid(_play)) return null;
        Func<Control?, bool> ok = HoldsFocus ? Shown : Usable;
        if (last != null && ok(last)) return last;
        if ((last == _speed || last == _tempo) && !Shown(_speed) && ok(_details)) return _details;
        var rows = FocusRows();
        int row = last == null ? -1
            : UiKit.Contains(_strip.Root, last) ? rows.FindIndex(r => r.Contains(_strip.Buttons.FirstOrDefault()))
            : rows.FindIndex(r => r.Contains(last));
        if (row < 0) return EntryOf(Transport(), ok) ?? rows.Select(r => EntryOf(r, ok)).FirstOrDefault(c => c != null);
        int at = Array.IndexOf(rows[row], last);
        if ((at >= 0 ? NearestInRow(rows[row], at, ok) : EntryOf(rows[row], ok)) is { } here) return here;
        for (int d = 1; d < rows.Count; d++)
        {
            if (row - d >= 0 && EntryOf(rows[row - d], ok) is { } above) return above;
            if (row + d < rows.Count && EntryOf(rows[row + d], ok) is { } below) return below;
        }
        return null;
    }

    /// <summary>
    /// The focus moves by itself off a control that greyed out or went away under it (0.34.6, the user's look: after Next
    /// turn to a fight's end it stayed on the grey button, and left and right did not move it). Once nothing is under way.
    /// </summary>
    private static void LeaveUnusable()
    {
        if (_keeper == null || HoldsFocus || !FocusKeeper.WantsFocus() || _panel?.IsVisibleInTree() != true) return;
        if (_panel.FocusBehaviorRecursive == Control.FocusBehaviorRecursiveEnum.Disabled) return; // under a screen of the game's
        var owner = _keeper.Owner;
        bool gone = owner == null && _hadFocus && !Shown(_keeper.Last); // a control that hides drops the focus
        if (!gone && (owner == null || !UiKit.Contains(_panel, owner) || Usable(owner))) return;
        _keeper.Restore();
    }

    private static bool _hadFocus;
    private static int _linked;

    /// <summary>What the focus neighbours depend on: the rows' order, what is usable, the strip's marked floor and its chooser.</summary>
    private static int LinksKey()
    {
        var key = new HashCode();
        foreach (var row in FocusRows())
        {
            key.Add(row.Length > 0 ? row[0].GetInstanceId() : 0);
            foreach (var c in row) key.Add(Usable(c));
        }
        key.Add(_strip?.Marked ?? 0);
        key.Add(_strip?.Choosing?.Floor ?? 0);
        return key.ToHashCode();
    }

    /// <summary>
    /// The focus neighbours: up and down go from row to row as they are drawn (<see cref="FocusRows"/>), left and right
    /// along a row, always to a usable control. Done again whenever one of these changes (<see cref="Refresh"/>).
    /// </summary>
    private static void LinkFocus()
    {
        if (_strip == null || _play == null) return;
        _linked = LinksKey();
        var rows = FocusRows();
        var entries = rows.Select(r => EntryOf(r, Usable)).ToList();
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var up = entries.Take(i).LastOrDefault(c => c != null);
            var down = entries.Skip(i + 1).FirstOrDefault(c => c != null);
            if (row.Length > 0 && row[0] == _strip.Buttons.FirstOrDefault()) { _strip.LinkNeighbours(up, down); continue; }
            for (int k = 0; k < row.Length; k++)
            {
                var c = row[k];
                if (!GodotObject.IsInstanceValid(c)) continue;
                c.FocusNeighborTop = c.GetPathTo(up ?? c);
                c.FocusNeighborBottom = c.GetPathTo(down ?? c);
                c.FocusNeighborLeft = c.GetPathTo(Walk(row, k, -1, Usable).Found ?? c);
                c.FocusNeighborRight = c.GetPathTo(Walk(row, k, 1, Usable).Found ?? c);
            }
        }
        if (_tempo != null && Usable(_speed)) _tempo.FocusNeighborLeft = _tempo.GetPathTo(_speed); // drawn to its left
    }

    /// <summary>
    /// The overlay is not seen over the whole loading screen: its layer hides while that screen is up (0.18.3, the user's
    /// look: it had stayed drawn over it to keep Quit in reach). The small reel of a Back's load keeps it.
    /// </summary>
    private static void FollowLoadingScreen()
    {
        bool loading = LoadingScreen.FullShown;
        if (_layer!.Visible != loading) return;
        if (loading && HasFocus()) _panel!.GetViewport()?.GuiReleaseFocus();
        _layer.Visible = !loading;
    }

    /// <summary>
    /// Under the game's own screens (0.18.3): while one of its capstone screens is open (the pause menu, settings, the
    /// deck), the panel moves into the game's UI right under that screen, out of reach of the mouse and the focus, and
    /// comes back when it closes. The map is not one: the panel stays over it. Otherwise the panel lives in the game's own
    /// tree right under the game's tooltips (<c>NGame.HoverTipsContainer</c>, which the game draws in its tree, not on a
    /// layer): over the run and its screens, under every tooltip (0.18.11, the user's look; 0.18.9 moved it there only
    /// while a tooltip showed). Its own layer only while a cover is up (drawing off draws Playback's layers alone, so the
    /// panel stays seen over a Back's still) or when the game has no tooltip container.
    /// </summary>
    private static void FollowGameScreens()
    {
        var cap = MegaCrit.Sts2.Core.Nodes.Screens.Capstones.NCapstoneContainer.Instance;
        bool under = cap != null && GodotObject.IsInstanceValid(cap) && cap.IsInsideTree() && cap.InUse && cap.GetParent() is Control;
        var tips = MegaCrit.Sts2.Core.Nodes.NGame.Instance?.HoverTipsContainer;
        bool belowTips = !under && !DrawingOff.Off && tips != null && GodotObject.IsInstanceValid(tips) && tips.IsInsideTree()
            && tips.GetParent() is Control;
        Node want = under ? cap!.GetParent() : belowTips ? tips!.GetParent() : _layer!;
        if (_panel!.GetParent() == want) return;
        bool wasUnder = _panel.MouseBehaviorRecursive == Control.MouseBehaviorRecursiveEnum.Disabled;
        if (HasFocus()) _panel.GetViewport()?.GuiReleaseFocus();
        _panel.GetParent()?.RemoveChild(_panel);
        want.AddChild(_panel);
        if (under) want.MoveChild(_panel, cap!.GetIndex());
        else if (belowTips) want.MoveChild(_panel, tips!.GetIndex());
        // Its shadow goes with it, just before it.
        if (_shadow != null && GodotObject.IsInstanceValid(_shadow))
        {
            _shadow.GetParent()?.RemoveChild(_shadow);
            want.AddChild(_shadow);
            want.MoveChild(_shadow, _panel.GetIndex());
        }
        _panel.MouseBehaviorRecursive = under ? Control.MouseBehaviorRecursiveEnum.Disabled : Control.MouseBehaviorRecursiveEnum.Inherited;
        _panel.FocusBehaviorRecursive = under ? Control.FocusBehaviorRecursiveEnum.Disabled : Control.FocusBehaviorRecursiveEnum.Inherited;
        if (under != wasUnder) ModEntry.Log(under ? "overlay: under the game's screen" : "overlay: back over the game");
    }

    /// <summary>The strip's chooser closed and its underline back on the replay's floor (Back, Play, Step).</summary>
    private static void DropChooser()
    {
        if (_strip?.Choosing == null) return;
        _strip.CloseChooser();
        if (_session?.Floor is int floor && floor > 0) _strip.Mark(floor);
        LinkFocus();
    }

    /// <summary>The panel is under the game's screens (<see cref="FollowGameScreens"/>).</summary>
    public static bool PanelUnder => _panel != null && GodotObject.IsInstanceValid(_panel) && _layer != null && _panel.GetParent() != _layer;

    private static void OnFrame()
    {
        // The panel went with the run's tree (a load while it was under the game's screens): built again.
        if (_session != null && (_panel == null || !GodotObject.IsInstanceValid(_panel))) { Show(_session); return; }
        FollowLoadingScreen();
        FollowGameScreens();
        if (_skin == OverlaySkin.SlayTheSpire2) UiKit.FollowShadow(_shadow, _panel!);
        else if (_shadow != null && GodotObject.IsInstanceValid(_shadow)) _shadow.Visible = false;
        PauseMenuStop.Follow(() => _session?.Quit());
        KeepCharm();
        if (NeverShown && _session != null) ReplayLine.Follow(_session, TopBarBottom() + 90);
        FollowKeyHint();
        WatchClicks();
        // The overlay's key, read from the key's state each frame: the game handles its own keys in _Input and the
        // window's input signal never saw F8 in a window (2026-12-12), though it does headless.
        bool down = Input.IsKeyPressed(ToggleKey);
        if (down && !_keyDown) { TogglePanel(fromKey: true, ToggleKey.ToString()); CharmCapture.Take(_charm, ToggleKey.ToString()); }
        _keyDown = down;
        // A controller's right stick pressed does the same (0.35.6): no button of the game's list, so nothing of the game's
        // is on it. Its state each frame, as the key's. Under Steam Input the game gets only its own actions, and its
        // layouts put none on this press: docs/FOCUS.md section 2.2.
        bool stick = StickPressed();
        if (stick && !_stickDown) TogglePanel(fromKey: true, "right stick");
        _stickDown = stick;
        // The mouse is the input again: the panel lets go of the focus, so hover and tooltips work as they do elsewhere.
        // Not from a button the mouse holds down: losing the focus would end its press and its held look (0.46.5).
        if (!FocusKeeper.WantsFocus() && HasFocus() && !(_keeper!.Owner is Button held && OverlaySkins.IsHeld(held)))
            _panel!.GetViewport()?.GuiReleaseFocus();
        GameFocus.Frame(_keeper!, _panel!.Visible);
        LeaveUnusable();
        _hadFocus = HasFocus();
        if (Time.GetTicksMsec() - _lastRefresh > 250) Refresh();
        else UpdateHint();
        FitFrame();
    }

    /// <summary>Any controller's right stick is pressed, the game's window in front (a controller is read without it too).</summary>
    private static bool StickPressed()
    {
        for (int device = 0; device < 8; device++)
            if (Input.IsJoyButtonPressed(device, JoyButton.RightStick))
                return DisplayServer.GetName() == "headless" || MegaCrit.Sts2.Core.Nodes.NGame.IsGameFocusedWindow();
        return false;
    }

    private static void OnSkinChanged(OverlaySkin skin)
    {
        if (Visible) ApplySkin(skin);
    }

    public static void ApplySkin(OverlaySkin skin)
    {
        _skin = skin;
        if (_panel == null || !GodotObject.IsInstanceValid(_panel)) return;
        _panel.AddThemeStyleboxOverride("panel", OverlaySkins.PanelStyle(skin));
        if (_shadow != null && GodotObject.IsInstanceValid(_shadow))
            _shadow.Visible = skin == OverlaySkin.SlayTheSpire2 && _panel.Visible;
        if (_bezel != null) _bezel.Root.Visible = skin == OverlaySkin.Vhs;
        if (_deckGroove != null) _deckGroove.Visible = skin == OverlaySkin.Vhs;
        if (_detailsGroove != null) _detailsGroove.Visible = skin == OverlaySkin.Vhs;
        int sidePad = skin == OverlaySkin.Vhs ? 12 : 0;
        if (_transportPad != null) { _transportPad.AddThemeConstantOverride("margin_left", sidePad); _transportPad.AddThemeConstantOverride("margin_right", sidePad); }
        if (_bodyPad != null) { _bodyPad.AddThemeConstantOverride("margin_left", sidePad); _bodyPad.AddThemeConstantOverride("margin_right", sidePad); }
        var wellStyle = OverlaySkins.KeyWellStyle(skin);
        _keyWell?.AddThemeStyleboxOverride("panel", wellStyle);
        _detailsWell?.AddThemeStyleboxOverride("panel", wellStyle);
        if (_keyWell != null) _keyWell.SizeFlagsHorizontal = skin == OverlaySkin.Vhs ? Control.SizeFlags.ExpandFill : Control.SizeFlags.ShrinkBegin;
        _lowerDeck?.AddThemeStyleboxOverride("panel", OverlaySkins.LowerDeckStyle(skin));
        _keyBank?.AddThemeConstantOverride("separation", skin == OverlaySkin.Vhs ? 0 : 6);
        _transportRow?.AddThemeConstantOverride("separation", skin == OverlaySkin.Vhs ? 8 : 6);

        var dim = OverlaySkins.DimTextColor(skin);
        var text = OverlaySkins.BodyTextColor(skin);
        var accent = OverlaySkins.AccentColor(skin);
        var status = OverlaySkins.StatusTextColor(skin);
        if (_floors != null) { _floors.AddThemeColorOverride("font_color", dim); OverlaySkins.ApplyHeldLook(_floors, skin); }
        if (_attention != null) { _attention.AddThemeColorOverride("font_color", dim); OverlaySkins.ApplyHeldLook(_attention, skin); }
        foreach (var seat in SeatButtons) if (GodotObject.IsInstanceValid(seat)) OverlaySkins.ApplyHeldLook(seat, skin);
        _attentionText?.AddThemeColorOverride("font_color", text);
        _hint?.AddThemeColorOverride("font_color", dim);
        _busy?.AddThemeColorOverride("font_color", status);
        _title?.AddThemeColorOverride("font_color", accent);
        _record?.AddThemeColorOverride("font_color", text);
        _status?.AddThemeColorOverride("font_color", status);
        _speedLabel?.AddThemeColorOverride("font_color", text);
        _tempoNote?.AddThemeColorOverride("font_color", dim);
        if (_speed != null) OverlaySkins.ApplySlider(_speed, skin);
        _strip?.ApplySkin(skin);
        Refresh();
        FitFrame();
    }

    public static void Refresh()
    {
        _lastRefresh = Time.GetTicksMsec();
        var s = _session;
        if (s == null || !Visible) return;
        var c = s.Controller;
        int floor = s.Floor;
        if (floor > 0 && _strip != null && _strip.Choosing == null && _strip.Marked != floor) { _strip.Mark(floor); LinkFocus(); }

        bool stuck = s.CanSkip;
        _skip!.Visible = stuck;
        // Take over: single player only; armed, it reads Resume replay (the play glyph) until the player's next move.
        bool armed = s.TakeOverPending;
        _takeOver!.Visible = c?.Script.IsCoop != true;
        _takeOver.Disabled = !armed && !s.CanTakeOver;
        // Its own icon while armed too (0.53.6, as Play's in 0.53.5): the key pushed in says it is armed; ▶ there said the
        // opposite. Pressed again it pops up and calls it off, its tooltip says Resume.
        _takeOver.Icon = UiKit.Texture(Glyph.TakeOver);
        _takeOver.AccessibilityName = Texts.Get(armed ? "overlay.resume" : "overlay.take_over");
        _takeOver.TooltipText = armed ? UiKit.Tip("overlay.resume", "overlay.resume_tip")
            : NotNow(UiKit.Tip("overlay.take_over", "overlay.take_over_tip"), s.Ended ? null : s.CannotTakeOver?.Shown);
        _back!.Disabled = !Can(ReplayCommand.Back, s);
        var at = s.CurrentTurn;
        _prevTurn!.Disabled = !Can(ReplayCommand.PreviousTurn, s);
        _nextTurn!.Disabled = !Can(ReplayCommand.NextTurn, s);
        _strip?.MarkTurn(at is { } t ? (t.Fight, t.Turn) : null);
        _step!.Disabled = !Can(ReplayCommand.Step, s);
        _play!.Disabled = !Can(ReplayCommand.Play, s);
        bool playing = s.Playing;
        if (_speedLabel != null) _speedLabel.Text = s.RecordedTempo ? Texts.Get("overlay.speed_as_played") : Texts.Get("overlay.speed_now", $"{s.Speed:0.##}");
        if (_tempo != null)
        {
            bool timed = s.HasTiming;
            _tempo.Disabled = !timed || s.Ended || s.TakenOver;
            _tempo.SetPressedNoSignal(s.RecordedTempo);
            _tempo.TooltipText = UiKit.Tip("overlay.tempo", timed ? "overlay.tempo_tip" : s.OfReplay ? "overlay.tempo_of_replay" : "overlay.tempo_untimed");
        }
        if (_tempoNote != null)
        {
            string note = TempoNote(s);
            _tempoNote.Text = note;
            _tempoNote.Visible = note.Length > 0;
        }
        if (_panel != null) _panel.OffsetTop = TopBarBottom() + 8;
        // ▶ whether playing or not (0.53.5, the user's ask): the key pushed in says it plays, as a tape deck's Play key did; a
        // pause icon on it said the opposite of the pushed-in look. Pressed again it pops up and pauses, its tooltip says so.
        _play.Icon = UiKit.Texture(Glyph.Play);
        _play.AccessibilityName = Texts.Get(playing ? "overlay.pause" : "overlay.play");
        // Each with its shortcuts, which depend on the input in use (0.56.0).
        _play.TooltipText = ReplayShortcuts.Tip(ReplayCommand.Play, playing ? UiKit.Tip("overlay.pause", "overlay.pause_tip") : UiKit.Tip("overlay.play", "overlay.play_tip"));
        _prevTurn.TooltipText = ReplayShortcuts.Tip(ReplayCommand.PreviousTurn, UiKit.Tip("overlay.prev_turn", "overlay.prev_turn_tip"));
        _back.TooltipText = ReplayShortcuts.Tip(ReplayCommand.Back, UiKit.Tip("overlay.back", "overlay.back_tip"));
        _step.TooltipText = ReplayShortcuts.Tip(ReplayCommand.Step, UiKit.Tip("overlay.step", "overlay.step_tip"));
        _nextTurn.TooltipText = ReplayShortcuts.Tip(ReplayCommand.NextTurn, UiKit.Tip("overlay.next_turn", "overlay.next_turn_tip"));

        OverlaySkins.ApplyTransportButton(_prevTurn, _skin, expand: true);
        OverlaySkins.ApplyTransportButton(_back, _skin, expand: true);
        OverlaySkins.ApplyTransportButton(_play, _skin, OverlaySkins.VhsGreen, ledLit: playing, latched: playing, expand: true, stretchRatio: 1.25f);
        OverlaySkins.ApplyTransportButton(_step, _skin, expand: true);
        OverlaySkins.ApplyTransportButton(_nextTurn, _skin, expand: true);
        OverlaySkins.ApplyTransportButton(_skip, _skin, OverlaySkins.VhsRed, ledLit: stuck, expand: true);
        OverlaySkins.ApplyTransportButton(_takeOver, _skin, OverlaySkins.VhsAmber, ledLit: armed, latched: armed, expand: true);
        OverlaySkins.ApplyTransportButton(_details!, _skin, new Color(0.86f, 0.94f, 0.89f), ledLit: DetailsShown, latched: DetailsShown, expand: false);
        if (_tempo != null) OverlaySkins.ApplyCompactButton(_tempo, _skin, s.RecordedTempo);
        if (_skin == OverlaySkin.Vhs)
        {
            var (turnCur, turnTot) = at is { Turn: > 0 } turn && turn.Fight.Turns.Count > 0 ? (turn.Turn, turn.Fight.Turns.Count) : (0, 0);
            _bezel?.Update(playing, stuck, armed, c?.CurrentDecision ?? 0, c?.Script.DecisionCount ?? 0, turnCur, turnTot);
        }

        string busy = (s.Busy ?? (armed ? s.Notice ?? Texts.Of("overlay.armed") : null) ?? (c?.Stuck is { } why ? Texts.Of("overlay.stuck", Shorten(why, 200)) : null) ?? s.Notice
            ?? (c is { EndSettled: true, RunOver: false } ? Texts.Of("overlay.end") : null))?.Shown ?? "";
        _busy!.Text = TapeText.Plain(busy, 400);
        _busy.Visible = busy.Length > 0;

        var divs = c?.Divergences;
        _divergence!.Visible = divs is { Count: > 0 };
        if (divs is { Count: > 0 })
            _divergence.Text = Texts.Get(divs.Count > 1 ? "overlay.divergences" : "overlay.divergence", Shorten(TapeText.Plain(divs[0].Message, 400), 170), divs.Count);

        if (_playedBy is { Visible: true })
        {
            long record = c?.PausedAt?.Record.Index ?? c?.Current?.Record.Index ?? (c?.AtEnd == true ? long.MaxValue : _playedAt);
            _playedAt = record;
            _playedBy.Text = PlayedBy.At(_parts, record, s.Seats > 1 ? s.RecordingPlayer : 0)?.Shown ?? "";
        }

        if (DetailsShown)
        {
            _title!.Text = c == null ? Texts.Get("overlay.title", s.Tape.Seed, floor) : Texts.Get("overlay.title_decision", s.Tape.Seed, floor, c.CurrentDecision, c.Script.DecisionCount);
            var step = c?.Current;
            _record!.Text = c == null ? "" : step == null ? Texts.Get("overlay.end_of_tape", c.Script.Steps.Count)
                : Texts.Get("overlay.record", step.Record.Index, Shorten(TapeText.Plain(step.Record.Describe(), 400), 90))
                  + (c.Script.IsCoop && ReplayScript.OwnerOf(step.Record) is { } owner ? $" [{c.PlayerLabel(owner)}]" : "");
            _status!.Text = c == null ? (s.Busy?.Shown ?? "") : (c.Waiting is { } w && c.PausedAt == null ? TapeText.Plain($"{c.Status}. {w}", 400) : c.PausedAt != null ? Texts.Get(playing ? "overlay.playing" : c.AtOptions ? "overlay.at_options" : "overlay.at_decision")
                : c is { AtEnd: true, IsStopped: false } ? Texts.Get(c.Divergences.Count == 0 ? "overlay.at_end" : "overlay.at_end_divergences", c.Divergences.Count) : c.Status);
        }
        RefreshSeats(s);
        RefreshAttention(c);
        if (LinksKey() != _linked) LinkFocus();
        UpdateHint();
    }

    private static List<Cairn.Tape.PlayedPart> _parts = new();
    /// <summary>The record the line was last for: kept while a load has no step to name.</summary>
    private static long _playedAt;

    /// <summary>The lines kept for <see cref="_hint"/> while the details show under it.</summary>
    private const int HintLines = 3;

    /// <summary>The focused control's name and what it does, at the panel's bottom: a controller has no hover tooltips. Over
    /// the open details it keeps the height of its longest text, so they don't move as the focus does.</summary>
    private static void UpdateHint()
    {
        if (_hint == null || _panel == null || !GodotObject.IsInstanceValid(_hint)) return;
        var focus = _panel.GetViewport()?.GuiGetFocusOwner();
        string text = focus != null && UiKit.Contains(_panel, focus) ? focus.TooltipText.Replace('\n', ' ') : "";
        if (_hint.Text != text) _hint.Text = text;
        _hint.Visible = text.Length > 0;
        float kept = _detailsBox?.Visible == true
            ? HintLines * _hint.GetLineHeight() + (HintLines - 1) * _hint.GetThemeConstant("line_spacing") : 0;
        if (_hint.CustomMinimumSize.Y != kept) _hint.CustomMinimumSize = new Vector2(Width - 36, kept);
    }

    /// <summary>
    /// The panel's frame as high as its content (0.35.4). Godot sizes the frame as the panel is shown again (F8), before the
    /// focused control's line is back in it, and then takes the content's least height for unchanged since the panel was hidden:
    /// the line was drawn over the frame's edge (the user's look). Another bottom offset makes it size the frame again; both are
    /// far above the panel's foot, so the content's height always decides.
    /// </summary>
    private static void FitFrame()
    {
        if (!_panel!.Visible || Math.Abs(_panel.Size.Y - _panel.GetCombinedMinimumSize().Y) < 0.5f) return;
        _panel.OffsetBottom = _panel.OffsetBottom == 0 ? 1 : 0;
    }

    /// <summary>For the UI check: where the room for the rows ends in the panel's frame (its border left out), null when it is
    /// not shown.</summary>
    public static float? PanelHeight => _panel != null && GodotObject.IsInstanceValid(_panel) && _panel.Visible
        ? _panel.Size.Y - _panel.GetThemeStylebox("panel").GetMargin(Side.Bottom) : null;

    /// <summary>For the UI check: the shown rows of the panel, top and height in its own pixels, from top to bottom.</summary>
    public static List<(string Row, float Top, float Height)> RowPlaces()
    {
        var rows = new List<(string, float, float)>();
        void Add(string name, Control? c) { if (Shown(c)) rows.Add((name, c!.GlobalPosition.Y - _panel!.GlobalPosition.Y, c.Size.Y)); }
        Add("buttons", _transportRow);
        Add("seats", _seatRow);
        Add("floors", _floors);
        Add("strip", _strip?.Root);
        Add("played by", _playedBy);
        Add("attention", _attention);
        Add("hint", _hint);
        Add("details", _detailsBox);
        Add("speed", _speedRow);
        return rows.OrderBy(r => r.Item2).ToList();
    }

    /// <summary>The panel as text (for the headless UI check): what shows, what is enabled, what has focus.</summary>
    public static string Describe()
    {
        if (!Visible || _panel == null) return "overlay: hidden";
        var focus = _panel.GetViewport()?.GuiGetFocusOwner();
        string B(Button? b) => b == null ? "-" : !b.Visible ? "hidden" : b.Disabled ? "disabled" : "on";
        var parts = new List<string>
        {
            $"prev turn {B(_prevTurn)}", $"back {B(_back)}", $"{(_session?.Playing == true ? "pause" : "play")} {B(_play)}", $"step {B(_step)}",
            $"next turn {B(_nextTurn)}", $"skip {B(_skip)}", $"take over {B(_takeOver)}{(_session?.TakeOverPending == true ? " (armed)" : "")}",
            $"details {(DetailsShown ? "shown" : "hidden")}", $"look {_skin.DisplayName()}",
            $"panel {(PanelShown ? "shown" : "hidden")}{PanelPlace()}", $"strip {(StripShown ? "shown" : "hidden")}",
            $"speed {(Shown(_speedRow) ? "shown" : "hidden")}", $"tempo {(_tempo == null ? "-" : _tempo.Disabled ? "disabled" : _session?.RecordedTempo == true ? "as played" : "slider")}", $"charm {(_charm != null && GodotObject.IsInstanceValid(_charm) ? "on" : "none")}{(_keyHint != null && GodotObject.IsInstanceValid(_keyHint) ? (_keyHint.Visible ? " (key shown)" : " (key hidden)") : "")}",
            $"speed {(Shown(_speedRow) ? "shown" : "hidden")}", $"charm {(_charm != null && GodotObject.IsInstanceValid(_charm) ? "on" : "none")}{(_keyHint != null && GodotObject.IsInstanceValid(_keyHint) ? (_keyHint.Visible ? " (key shown)" : " (key hidden)") : "")}",
            $"attention {(!AttentionShown ? "none" : ShowAttention ? $"shown [{AttentionText.Replace("\n", " / ")}]" : "hidden")}",
            $"floor marked {_strip?.Marked ?? 0}{(_strip?.Choosing != null ? ", chooser open" : "")}",
            _strip?.TicksFacts() ?? "no strip",
            _session?.CurrentTurn is { } turn ? $"turn {turn.Turn} of {turn.Fight.Turns.Count}" : "no fight",
            _session?.Controller?.PausedAt is { } paused ? $"at #{paused.Record.Index}{(_session.Controller.AtOptions ? " (options)" : "")}" : _session?.Controller?.AtEnd == true ? "at the end" : "running",
            _session is { Seats: > 1 } ss ? $"watching player {ss.WatchedPlayer} of {ss.Seats} (recorded by player {ss.RecordingPlayer}){(SeatButtons.Count > 0 && SeatButtons.Any(b => !b.Disabled) ? ", seats on" : ", seats off")}{(SeatButtons.Count > 0 && SeatButtons.All(b => GodotObject.IsInstanceValid(b) && b.GetNodeOrNull<TextureRect>("Portrait") is { Visible: true, Texture: not null }) ? ", portraits" : ", names")}" : "single seat",
            $"focus {(focus == null ? "none" : UiKit.Contains(_panel, focus) ? focus.Name : "outside:" + focus.Name)}",
        };
        if (_skin == OverlaySkin.Vhs && _bezel != null)
            parts.Add(_bezel.DisplayedTurn is { Current: > 0, Total: > 0 } dt ? $"vfd turn {dt.Current}/{dt.Total}" : "vfd turn empty");
        if (NeverShown) parts.Add("never shown");
        if (ReplayLine.Shown is { Length: > 0 } said) parts.Add($"screen line \"{said}\"");
        if (Shown(_playedBy)) parts.Add($"played by \"{_playedBy!.Text}\"");
        if (_busy?.Visible == true) parts.Add($"line \"{_busy.Text}\"");
        if (Shown(_tempoNote)) parts.Add($"tempo note \"{_tempoNote!.Text}\"");
        if (_divergence?.Visible == true) parts.Add($"divergence \"{_divergence.Text}\"");
        return "overlay: " + string.Join("; ", parts);
    }

    private static string NotNow(string tip, string? why) => why == null ? tip : Texts.Get("button.not_now", tip, why);

    /// <summary>The line under the speed row in recorded tempo: the wait under way, and what was left out of it.</summary>
    internal static string TempoNote(ReplaySession s)
    {
        if (!s.RecordedTempo) return "";
        if (s.Tempo is not { } t) return Texts.Get(s.Playing ? "overlay.tempo_playing" : "overlay.tempo_paused");
        var parts = new List<string> { Texts.Get("overlay.tempo_next", Seconds(t.WaitMs)) };
        if (t.Capped) parts.Add(Texts.Get("overlay.tempo_capped", Seconds(t.ActiveMs)));
        if (t.PausedMs > 0) parts.Add(Texts.Get("overlay.tempo_pause", Seconds(t.PausedMs)));
        if (t.UnfocusedMs > 0) parts.Add(Texts.Get("overlay.tempo_away", Seconds(t.UnfocusedMs)));
        return Texts.Get("overlay.tempo_note", string.Join(Texts.Get("join.clauses"), parts));
    }

    private static string Seconds(long ms) => ms >= 60_000 ? $"{ms / 60_000}:{ms / 1000 % 60:00}" : Texts.Get("unit.seconds", $"{ms / 1000.0:0.0}");

    private static string Shorten(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}
