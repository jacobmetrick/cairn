using CairnPlayback.Core;
using Godot;

namespace CairnPlayback;

/// <summary>
/// "Open from link…" on Run History (docs/design/tape-downloads.md): a box where the player pastes a link to a tape. Download fetches the
/// file (<see cref="TapeDownload"/>), and it is then checked, kept and shown as an imported one. The site is named before
/// anything is sent, and the clipboard is read only when Paste is pressed. Closing the box or leaving the screen stops the download.
/// </summary>
internal static class LinkBox
{
    public const string BoxName = "CairnLinkBox", FieldName = "CairnLinkField", PasteName = "CairnLinkPaste", DownloadName = "CairnLinkDownload", CancelName = "CairnLinkCancel";
    private const float Width = 640;

    private static AcceptDialog? _box;
    private static LineEdit? _field;
    private static Label? _site, _line;
    private static Button? _download;
    private static CancellationTokenSource? _running;

    public static bool IsOpen => _box != null && GodotObject.IsInstanceValid(_box) && _box.Visible;
    /// <summary>For the UI check: a download is under way.</summary>
    public static bool Running => _running != null;
    /// <summary>For the UI check: the box's line, which says why a link was not opened.</summary>
    public static string Line => IsOpen ? _line!.Text : "";

    /// <summary>For the UI check: the box, and the control in it that has the focus.</summary>
    public static string Describe() => !IsOpen ? ""
        : $"; link box at {_box!.Position} {_box.Size}, focus {_box.GuiGetFocusOwner()?.Name ?? "none"}, site \"{_site!.Text.Trim()}\", line \"{_line!.Text}\"";

    public static void Open(Node screen)
    {
        Close();
        // A window as Import's file dialog is: while it is open the keys and the controller reach it alone, and Escape closes it.
        var box = new AcceptDialog
        {
            Name = BoxName, Title = Texts.Get("history.link").TrimEnd('…'), Theme = Cairn.Mods.TextsInGame.Theme(),
            DialogHideOnOk = false, Exclusive = true,
        };
        box.GetOkButton().Visible = false;
        var rows = new VBoxContainer();
        rows.AddThemeConstantOverride("separation", 10);
        var about = UiKit.Label(16, UiKit.Text, width: Width);
        about.Text = Texts.Get("link.about");
        rows.AddChild(about);
        _field = new LineEdit
        {
            Name = FieldName, PlaceholderText = "https://…", MaxLength = TapeLink.MaxLength, ClearButtonEnabled = true,
            CustomMinimumSize = new Vector2(Width, 40), AccessibilityName = Texts.Get("link.field"),
        };
        _field.AddThemeFontSizeOverride("font_size", 16);
        rows.AddChild(_field);
        _site = UiKit.Label(14, UiKit.Dim, width: Width);
        rows.AddChild(_site);
        _line = UiKit.Label(16, UiKit.Warn, width: Width);
        rows.AddChild(_line);
        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 8);
        var paste = UiKit.TextButton(Texts.Get("link.paste"), Texts.Get("link.paste_tip"), Paste);
        paste.Name = PasteName;
        buttons.AddChild(paste);
        _download = UiKit.TextButton(Texts.Get("link.download"), Texts.Get("link.download_tip"), Download, Glyph.Import);
        _download.Name = DownloadName;
        buttons.AddChild(_download);
        var cancel = UiKit.TextButton(Texts.Get("link.cancel"), Texts.Get("link.cancel_tip"), Close);
        cancel.Name = CancelName;
        buttons.AddChild(cancel);
        rows.AddChild(buttons);
        box.AddChild(rows);
        _field.TextChanged += _ => ShowSite();
        _field.TextSubmitted += _ => Download();
        box.VisibilityChanged += () => { if (!box.Visible) Stop(); };
        box.TreeExiting += Stop;
        BoxInput.Follow(box, godots: false);
        _box = box;
        ShowSite();
        screen.AddChild(box);
        box.PopupCentered();
        // With a controller the way in is Paste; with a mouse and keyboard, the field.
        if (FocusKeeper.WantsFocus()) paste.GrabFocus(); else _field.GrabFocus();
    }

    public static void Close()
    {
        Stop();
        if (_box != null && GodotObject.IsInstanceValid(_box) && !_box.IsQueuedForDeletion())
        {
            _box.Hide();
            _box.QueueFree();
        }
        _box = null;
    }

    private static void Stop()
    {
        _running?.Cancel();
        _running = null;
    }

    private static void Paste() => SetLink(ClipboardForCheck ?? DisplayServer.ClipboardGet());

    /// <summary>For the UI check, which leaves the player's clipboard alone: what Paste finds, else null.</summary>
    public static string? ClipboardForCheck { get; set; }

    /// <summary>The link put in the field, as Paste does.</summary>
    public static void SetLink(string text)
    {
        if (!IsOpen || _running != null) return;
        text = text.Trim();
        // Too long is no link: never shortened into another one.
        _field!.Text = TapeText.Plain(text.Length > TapeLink.MaxLength ? "" : text, TapeLink.MaxLength);
        ShowSite();
        if (_download!.IsInsideTree() && TapeLink.SiteOrNull(_field.Text) != null) _download.GrabFocus();
    }

    /// <summary>Which site Download would contact, while the link is typed.</summary>
    private static void ShowSite()
    {
        string? site = TapeLink.SiteOrNull(_field!.Text);
        _site!.Text = site == null ? " " : Texts.Get("link.site", site);
        _line!.Text = "";
    }

    private static void Say(string text, Color color)
    {
        _line!.Text = text;
        _line.AddThemeColorOverride("font_color", color);
    }

    public static async void Download()
    {
        if (!IsOpen || _running != null) return;
        var box = _box!;
        using var stop = new CancellationTokenSource();
        string site = "";
        try
        {
            var link = TapeLink.Parse(_field!.Text);
            site = TapeLink.Site(link);
            _running = stop;
            _download!.Disabled = true;
            _field.Editable = false;
            Say(Texts.Get("link.running", site, "0"), UiKit.Text);
            ModEntry.Log($"Run History: downloading a tape from {site}");
            void Progress(int bytes) => Callable.From(() =>
            {
                if (_running == stop && IsOpen) Say(Texts.Get("link.running", site, (bytes / 1024).ToString("N0", System.Globalization.CultureInfo.InvariantCulture)), UiKit.Text);
            }).CallDeferred();
            byte[] tape = await Task.Run(() => TapeDownload.GetAsync(link, Progress, stop.Token), stop.Token);
            if (stop.IsCancellationRequested) return;
            string copy = PlaybackStorage.Keep(link, tape);
            _running = null;
            Close();
            RunHistoryTapes.ShowKept(copy, Texts.Of("history.downloaded", Path.GetFileName(copy), site));
        }
        catch (OperationCanceledException) { ModEntry.Log($"Run History: the download from {site} was stopped"); }
        catch (Exception ex)
        {
            if (ex is not (IOException or UnauthorizedAccessException or InvalidDataException)) ModEntry.LogError("Run History: open from link: " + ex);
            var why = UiText.Of(ex, m => TapeText.Plain(m));
            ModEntry.Log($"Run History: no tape from the link{(site.Length > 0 ? " to " + site : "")}: {why.English}{(ex.Data[TapeVet.FlagsKey] is string flags ? $" ({flags})" : "")}");
            if (IsOpen && _box == box) Say(Texts.Get("link.failed", why), UiKit.Warn);
        }
        finally
        {
            if (_running == stop) _running = null;
            if (IsOpen && _box == box && _running == null)
            {
                _download!.Disabled = false;
                _field!.Editable = true;
            }
        }
    }
}
