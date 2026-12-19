using Godot;

namespace CairnPlayback;

/// <summary>
/// Visual theming for <see cref="ReplayOverlay"/> and <see cref="FloorStrip"/>: the "VHS" 80s/90s deck faceplate
/// (default: Option 2 top-bezel neon-green mini-VFD decision counter with smoked-glass glare, Option 1 sculpted
/// full-width tactile transport keybank with latched-in Play key and soft-glow LED bars, doubled engraved chassis
/// seams, two-tone recessed lower deck, and monochrome greyscale room icons) and the "Slay the Spire 2" tooltip look.
/// </summary>
internal static class OverlaySkins
{
    public static readonly Color SeamOuterTop = new(0.22f, 0.255f, 0.315f, 0.70f);
    public static readonly Color SeamDark = new(0.032f, 0.038f, 0.052f, 1f);
    public static readonly Color SeamLight = new(0.24f, 0.28f, 0.34f, 0.85f);
    public static readonly Color KeyWellBg = new(0.038f, 0.045f, 0.060f, 1f);
    public static readonly Color KeyWellBorder = new(0.20f, 0.235f, 0.29f, 0.95f);
    public static readonly Color LowerDeckBg = new(0.062f, 0.072f, 0.092f, 0.98f);
    public static readonly Color LowerDeckBorder = new(0.18f, 0.21f, 0.265f, 0.95f);

    public static readonly Color VhsGreen = new(0.224f, 1f, 0.478f, 1f);
    public static readonly Color VhsGreenGhost = new(0.095f, 0.21f, 0.125f, 0.46f);
    public static readonly Color VhsAmber = new(1f, 0.68f, 0.20f, 1f);
    public static readonly Color VhsRed = new(1f, 0.34f, 0.32f, 1f);
    public static readonly Color VhsText = new(0.87f, 0.91f, 0.93f, 1f);
    public static readonly Color VhsDim = new(0.58f, 0.64f, 0.70f, 1f);
    public static readonly Color VhsIconMono = new(0.69f, 0.74f, 0.79f, 1f);
    public static readonly Color VhsFloorBg = new(0.088f, 0.104f, 0.132f, 1f);
    public static readonly Color VhsFloorActiveBg = new(0.055f, 0.175f, 0.098f, 1f);

    // Deterministic micro-grain in [-1, 1] for matte anodized/ABS hardware surfaces.
    private static float Grain(int x, int y)
    {
        uint h = (uint)(x * 374761393 + y * 668265263);
        h = (h ^ (h >> 13)) * 1274126177u;
        return ((h ^ (h >> 16)) & 0xFF) / 127.5f - 1f;
    }

    private static float RoundedCornerAlpha(int x, int y, int w, int h, float r)
    {
        float cx = x < r ? r : x > w - 1 - r ? w - 1 - r : x;
        float cy = y < r ? r : y > h - 1 - r ? h - 1 - r : y;
        float d = MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
        return Math.Clamp(r + 0.5f - d, 0f, 1f);
    }

    // ---------------------------------------------------------------- outer chassis, seams & two-tone sub-panels

    private static StyleBoxTexture? _chassisStyle;

    public static StyleBox PanelStyle(OverlaySkin skin)
    {
        if (skin != OverlaySkin.Vhs) return UiKit.TipStyle();
        if (_chassisStyle != null) return _chassisStyle;

        const int w = 96, h = 96, r = 9;
        var img = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float a = RoundedCornerAlpha(x, y, w, h, r);
                if (a <= 0f) { img.SetPixel(x, y, new Color(0, 0, 0, 0)); continue; }

                float ny = y / (float)(h - 1);
                float g = Grain(x, y) * 0.008f;
                // Matte gunmetal faceplate (slightly lighter than the recessed lower tray).
                float baseR = 0.132f - 0.022f * ny + g;
                float baseG = 0.148f - 0.024f * ny + g;
                float baseB = 0.178f - 0.028f * ny + g;

                bool outer = x == 0 || x == w - 1 || y == 0 || y == h - 1 || a < 0.85f;
                bool topCatch = y == 1 && x >= r - 2 && x <= w - r + 1;
                bool topCatch2 = y == 2 && x >= r - 2 && x <= w - r + 1;
                bool sideRim = (x == 1 || x == w - 2) && y >= r - 2 && y <= h - r + 1;
                bool botShadow = (y == h - 2 || y == h - 3) && x >= r - 2 && x <= w - r + 1;

                Color c;
                if (outer) c = new Color(0.038f, 0.045f, 0.060f, 0.99f * a);
                else if (topCatch) c = new Color(0.32f, 0.365f, 0.44f, 0.99f * a);
                else if (topCatch2) c = new Color(0.21f, 0.24f, 0.30f, 0.99f * a);
                else if (sideRim) c = new Color(0.20f, 0.23f, 0.285f, 0.99f * a);
                else if (botShadow) c = new Color(0.055f, 0.065f, 0.085f, 0.99f * a);
                else c = new Color(Math.Clamp(baseR, 0f, 1f), Math.Clamp(baseG, 0f, 1f), Math.Clamp(baseB, 0f, 1f), 0.98f * a);
                img.SetPixel(x, y, c);
            }

        _chassisStyle = new StyleBoxTexture
        {
            Texture = ImageTexture.CreateFromImage(img),
            TextureMarginLeft = 14,
            TextureMarginRight = 14,
            TextureMarginTop = 14,
            TextureMarginBottom = 14,
            ContentMarginLeft = 0,
            ContentMarginRight = 0,
            ContentMarginTop = 6,
            ContentMarginBottom = 9,
        };
        return _chassisStyle;
    }

    /// <summary>A doubled 4 px engraved chassis seam spanning edge-to-edge (upper bevel + 2 px deep recess + lower catch-light).</summary>
    public static VBoxContainer MakeGroove(string name)
    {
        var box = new VBoxContainer { Name = name, MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", 0);
        box.AddChild(new ColorRect { Color = SeamOuterTop, CustomMinimumSize = new Vector2(0, 1), MouseFilter = Control.MouseFilterEnum.Ignore });
        box.AddChild(new ColorRect { Color = SeamDark, CustomMinimumSize = new Vector2(0, 2), MouseFilter = Control.MouseFilterEnum.Ignore });
        box.AddChild(new ColorRect { Color = SeamLight, CustomMinimumSize = new Vector2(0, 1), MouseFilter = Control.MouseFilterEnum.Ignore });
        return box;
    }

    /// <summary>Subtle recessed housing behind the transport keys; leaves balanced space for the cast button shadows.</summary>
    public static StyleBox KeyWellStyle(OverlaySkin skin)
    {
        if (skin != OverlaySkin.Vhs) return new StyleBoxEmpty();
        var s = new StyleBoxFlat
        {
            BgColor = new Color(0, 0, 0, 0),
            DrawCenter = false,
            ContentMarginLeft = 0,
            ContentMarginRight = 0,
            ContentMarginTop = 1,
            ContentMarginBottom = 1,
        };
        return s;
    }

    /// <summary>Contrasting darker recessed slate tray for the lower Floors / Attention / Details section in VHS mode.</summary>
    public static StyleBox LowerDeckStyle(OverlaySkin skin)
    {
        if (skin != OverlaySkin.Vhs) return new StyleBoxEmpty();
        var s = new StyleBoxFlat
        {
            BgColor = LowerDeckBg,
            BorderColor = LowerDeckBorder,
            BorderWidthTop = 1,
            BorderWidthLeft = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            ContentMarginLeft = 8,
            ContentMarginRight = 8,
            ContentMarginTop = 7,
            ContentMarginBottom = 7,
        };
        s.SetCornerRadiusAll(5);
        return s;
    }

    public static StyleBoxFlat FocusStyle(OverlaySkin skin)
    {
        if (skin != OverlaySkin.Vhs) return UiKit.FocusStyle();
        var style = new StyleBoxFlat
        {
            BgColor = new Color(VhsGreen.R, VhsGreen.G, VhsGreen.B, 0.08f),
            DrawCenter = true,
            BorderColor = VhsGreen,
        };
        style.SetBorderWidthAll(2);
        style.SetCornerRadiusAll(5);
        return style;
    }

    public static Color AccentColor(OverlaySkin skin) => skin == OverlaySkin.Vhs ? VhsGreen : UiKit.Gold;
    public static Color BodyTextColor(OverlaySkin skin) => skin == OverlaySkin.Vhs ? VhsText : UiKit.Text;
    public static Color DimTextColor(OverlaySkin skin) => skin == OverlaySkin.Vhs ? VhsDim : UiKit.Dim;
    public static Color StatusTextColor(OverlaySkin skin) => skin == OverlaySkin.Vhs ? new Color(0.66f, 0.90f, 0.74f) : new Color(0.75f, 0.9f, 1f);

    // ---------------------------------------------------------------- sculpted 3D hardware keycaps + latched Play

    private enum KeyVisual { Normal, Hover, Pressed, LatchedHover, Disabled }

    private static StyleBoxTexture? _keyNormal, _keyHover, _keyPressed, _keyLatchedHover, _keyDisabled;
    private static StyleBoxTexture KeyTexNormal => _keyNormal ??= BuildKeycapStyle(KeyVisual.Normal);
    private static StyleBoxTexture KeyTexHover => _keyHover ??= BuildKeycapStyle(KeyVisual.Hover);
    private static StyleBoxTexture KeyTexPressed => _keyPressed ??= BuildKeycapStyle(KeyVisual.Pressed);
    private static StyleBoxTexture KeyTexLatchedHover => _keyLatchedHover ??= BuildKeycapStyle(KeyVisual.LatchedHover);
    private static StyleBoxTexture KeyTexDisabled => _keyDisabled ??= BuildKeycapStyle(KeyVisual.Disabled);

    private static StyleBoxTexture BuildKeycapStyle(KeyVisual kind)
    {
        // Keycap body is 64x44; an extra 6 px apron at the bottom (drawn outside the button via ExpandMarginBottom)
        // casts the drop shadow cleanly into the space below the button rather than encroaching on the button face.
        const int w = 64, bodyH = 44, shadowH = 6, h = bodyH + shadowH, r = 5;
        var img = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);

        bool sunken = kind is KeyVisual.Pressed or KeyVisual.LatchedHover;
        (float topFace, float botFace, float topRim, float botEdgeHighlight, float sideRim, float alpha) = kind switch
        {
            KeyVisual.Hover => (0.255f, 0.170f, 0.48f, 0.30f, 0.31f, 1f),
            KeyVisual.Pressed => (0.088f, 0.128f, 0.038f, 0.24f, 0.12f, 1f),
            KeyVisual.LatchedHover => (0.112f, 0.154f, 0.048f, 0.28f, 0.15f, 1f),
            KeyVisual.Disabled => (0.125f, 0.100f, 0.18f, 0.14f, 0.14f, 0.88f),
            _ => (0.215f, 0.140f, 0.42f, 0.26f, 0.25f, 1f),
        };

        // Raised keys sit at y=0..bodyH-1 and cast a soft drop shadow into y=bodyH..h-1.
        // Sunken/pressed keys shift down 2 px into the deck with almost no cast shadow underneath.
        int yShift = sunken ? 2 : 0;

        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int ky = y - yShift;

                // Top gap when pressed down 2 px into the deck: dark recessed key-well shadow.
                if (ky < 0)
                {
                    if (x >= 1 && x <= w - 2)
                        img.SetPixel(x, y, new Color(0.025f, 0.030f, 0.040f, 0.90f));
                    else
                        img.SetPixel(x, y, new Color(0, 0, 0, 0));
                    continue;
                }

                // External cast shadow dropping into the lower area below the button's crisp bottom edge.
                if (ky >= bodyH)
                {
                    int sy = ky - bodyH; // 0..shadowH-1 (or 0..3 when sunken)
                    float maxDrop = sunken ? 1.5f : shadowH;
                    if (sy < maxDrop && x >= 2 && x <= w - 3)
                    {
                        float fade = 1f - (sy + 0.5f) / maxDrop;
                        float edgeFade = x < 5 ? (x - 1) / 4f : x > w - 6 ? (w - 2 - x) / 4f : 1f;
                        float sa = (sunken ? 0.35f : 0.68f) * fade * fade * edgeFade * alpha;
                        img.SetPixel(x, y, new Color(0.01f, 0.012f, 0.018f, Math.Clamp(sa, 0f, 1f)));
                    }
                    else
                    {
                        img.SetPixel(x, y, new Color(0, 0, 0, 0));
                    }
                    continue;
                }

                // 1 px dark vertical separator on left/right so adjacent flush buttons separate crisply.
                if (x == 0 || x == w - 1)
                {
                    img.SetPixel(x, y, new Color(0.024f, 0.029f, 0.039f, alpha));
                    continue;
                }

                int ix = x - 1, iy = ky, iw = w - 2, ih = bodyH;
                float ca = RoundedCornerAlpha(ix, iy, iw, ih, r);
                if (ca <= 0f)
                {
                    img.SetPixel(x, y, new Color(0, 0, 0, 0));
                    continue;
                }

                float ny = iy / (float)(ih - 1);
                float nx = MathF.Abs((ix - (iw - 1) * 0.5f) / ((iw - 1) * 0.5f));
                float grain = Grain(x, ky) * 0.012f;
                float lum = Mathf.Lerp(topFace, botFace, ny) - nx * 0.014f + grain;

                bool outerRim = ix == 0 || ix == iw - 1 || iy == 0 || iy == ih - 1 || ca < 0.85f;
                float val;
                if (outerRim)
                {
                    // Distinct crisp dark-slate bottom & outer border line separating the keycap from its cast shadow.
                    val = iy == ih - 1 ? 0.075f : 0.048f;
                }
                else if (!sunken && iy >= 1 && iy <= 4 && ix >= 2 && ix <= iw - 3)
                {
                    // Prominent 4 px bright top bevel highlight giving strong raised depth.
                    float t = (iy - 1) / 3f;
                    val = Mathf.Lerp(topRim, lum, t * t);
                }
                else if (!sunken && iy == ih - 2 && ix >= 2 && ix <= iw - 3)
                {
                    // Crisp visible bottom edge line of the button face, cleanly separated from the shadow below.
                    val = botEdgeHighlight;
                }
                else if (!sunken && iy == ih - 3 && ix >= 2 && ix <= iw - 3)
                {
                    // Subtle lower face transition just above the bottom rim.
                    val = botFace * 0.86f;
                }
                else if (sunken && iy >= 1 && iy <= 4 && ix >= 2 && ix <= iw - 3)
                {
                    // Inverted top recess shadow when pushed / latched in.
                    float t = (iy - 1) / 3f;
                    val = Mathf.Lerp(topRim, lum, t);
                }
                else if (sunken && iy == ih - 2 && ix >= 2 && ix <= iw - 3)
                {
                    // Subtle bottom inner rim catch-light when sunken.
                    val = botEdgeHighlight;
                }
                else if ((ix == 1 || ix == iw - 2) && iy >= 2 && iy <= ih - 3)
                {
                    val = sideRim;
                }
                else
                {
                    val = lum;
                }

                img.SetPixel(x, y, new Color(
                    Math.Clamp(val * 0.93f, 0f, 1f),
                    Math.Clamp(val * 1.00f, 0f, 1f),
                    Math.Clamp(val * 1.15f, 0f, 1f),
                    alpha * ca));
            }

        return new StyleBoxTexture
        {
            Texture = ImageTexture.CreateFromImage(img),
            TextureMarginLeft = 9,
            TextureMarginRight = 9,
            TextureMarginTop = 9,
            TextureMarginBottom = 9 + shadowH,
            ExpandMarginBottom = shadowH,
            ContentMarginLeft = 6,
            ContentMarginRight = 6,
            ContentMarginTop = sunken ? 9 : 6,
            ContentMarginBottom = sunken ? 4 : 6,
        };
    }

    private static readonly Dictionary<uint, Texture2D> LedTextures = new();

    private static Texture2D LedStripTexture(Color color, bool lit)
    {
        uint key = (color.ToRgba32() & 0xFFFFFF00u) | (lit ? 1u : 0u);
        if (LedTextures.TryGetValue(key, out var cached)) return cached;

        const int w = 48, h = 13;
        var img = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float dx = x < 5 ? 5 - x : x > w - 6 ? x - (w - 6) : 0f;
                float dy = y < 2 ? 2 - y : y > 4 ? y - 4 : 0f;
                float dist = MathF.Sqrt(dx * dx * 0.65f + dy * dy);
                if (!lit)
                {
                    // Dark unlit frosted LED lens: clearly dimmed/off when not active.
                    bool bar = dx == 0 && y >= 2 && y <= 4;
                    bool rim = !bar && dist <= 1.2f;
                    if (bar) img.SetPixel(x, y, new Color(color.R * 0.14f + 0.05f, color.G * 0.14f + 0.06f, color.B * 0.14f + 0.06f, 0.85f));
                    else if (rim) img.SetPixel(x, y, new Color(0.03f, 0.035f, 0.045f, 0.65f));
                    else img.SetPixel(x, y, new Color(0, 0, 0, 0));
                    continue;
                }
                if (dx == 0 && y >= 2 && y <= 4)
                {
                    img.SetPixel(x, y, new Color(
                        Math.Min(1f, color.R + 0.34f),
                        Math.Min(1f, color.G + 0.34f),
                        Math.Min(1f, color.B + 0.34f),
                        1f));
                }
                else
                {
                    float glow = MathF.Exp(-dist * 0.38f) * (y >= 4 ? 0.62f : 0.34f);
                    img.SetPixel(x, y, new Color(color.R, color.G, color.B, Math.Clamp(glow, 0f, 1f)));
                }
            }

        var tex = ImageTexture.CreateFromImage(img);
        LedTextures[key] = tex;
        return tex;
    }

    private const string LedNodeName = "VhsLed";
    private const string TactileMetaKey = "cairn_vhs_tactile";
    private const string SkinMetaKey = "cairn_vhs_active";
    private const string SkinIdMetaKey = "cairn_skin";
    private const string LatchedMetaKey = "cairn_vhs_latched";
    private const string HeldMetaKey = "cairn_vhs_held";
    private const string TransportMetaKey = "cairn_vhs_transport";
    private static readonly Vector2 PressedScale = new(0.988f, 0.965f);
    private static readonly StyleBoxEmpty NoFocusDrawn = new();

    private static bool Flag(Button button, string key) => button.HasMeta(key) && (bool)button.GetMeta(key);

    private static OverlaySkin SkinOf(Button button) =>
        button.HasMeta(SkinIdMetaKey) ? (OverlaySkin)(int)button.GetMeta(SkinIdMetaKey) : OverlaySkin.Vhs;

    /// <summary>
    /// A skin's pushed-in look, for every skin (a new skin adds its row here): the look of a latched key (Play while playing,
    /// Details open, Take over armed) and, the user's choice of 2026-12-17, of any button while the mouse holds it down. Its
    /// scale and tint (<see cref="CanvasItem.SelfModulate"/>, so the floor strip's dimming by <c>Modulate</c> and a key's LED
    /// are left alone); a VHS key also sinks (its pressed keycap, <see cref="ApplyKeyVisualState"/>) and lights its icon as
    /// a latched key's.
    /// </summary>
    private static (Vector2 Scale, Color Tint) PushedLook(OverlaySkin skin) => skin switch
    {
        OverlaySkin.Vhs => (PressedScale, Colors.White),
        _ => (new Vector2(0.92f, 0.92f), new Color(0.55f, 0.55f, 0.55f)),
    };

    private static readonly Color VhsLatchedIcon = new(0.86f, 1f, 0.91f);

    /// <summary>Whether the mouse holds <paramref name="button"/> down now (the held look is on).</summary>
    public static bool IsHeld(Button button) => Flag(button, HeldMetaKey);

    /// <summary>
    /// The focus look of a skinned button. While the mouse holds it down none is drawn: the focus box (green on VHS) drawn
    /// over the sunk key read as the whole change, the same as a key focused at rest. Keyboard and controller focus,
    /// which never holds a button, keep it.
    /// </summary>
    private static void ApplyFocus(Button button, OverlaySkin skin) =>
        button.AddThemeStyleboxOverride("focus", IsHeld(button) ? NoFocusDrawn : FocusStyle(skin));

    private static void ApplyKeyVisualState(Button button, bool latched, bool held)
    {
        bool sunken = latched || held;
        button.AddThemeStyleboxOverride("normal", sunken ? KeyTexPressed : KeyTexNormal);
        button.AddThemeStyleboxOverride("hover", held ? KeyTexPressed : latched ? KeyTexLatchedHover : KeyTexHover);
        button.AddThemeStyleboxOverride("pressed", KeyTexPressed);
        button.AddThemeStyleboxOverride("hover_pressed", KeyTexPressed);
    }

    /// <summary>The pushed-in scale and tint of the skin that styled <paramref name="button"/> (for the UI check).</summary>
    public static (Vector2 Scale, Color Tint) PushedLookOf(Button button) => PushedLook(SkinOf(button));

    /// <summary>A skinned button's scale and tint now: pushed in while latched or held, else at rest.</summary>
    private static (Vector2 Scale, Color Tint) CurrentLook(Button button) =>
        Flag(button, LatchedMetaKey) || IsHeld(button) ? PushedLook(SkinOf(button)) : (Vector2.One, Colors.White);

    /// <summary>A VHS transport key's icon: lit as a latched key's while latched or held.</summary>
    private static void ApplyVhsIcon(Button button, bool pushed)
    {
        button.AddThemeColorOverride("icon_normal_color", pushed ? VhsLatchedIcon : new Color(0.91f, 0.94f, 0.97f));
        button.AddThemeColorOverride("icon_hover_color", pushed ? VhsLatchedIcon : Colors.White);
        button.AddThemeColorOverride("icon_pressed_color", VhsLatchedIcon);
        button.AddThemeColorOverride("icon_hover_pressed_color", VhsLatchedIcon);
    }

    /// <summary>
    /// The pushed-in look (<see cref="PushedLook"/>) while the left mouse button is down on a usable button, whatever the skin:
    /// set on the press, taken off on the release (read from the mouse button's state each frame, as the game's input can
    /// take the release event), when the button greys out, or when the mouse leaves it with the button up.
    /// </summary>
    private static void EnsureTactile(Button button)
    {
        if (button.HasMeta(TactileMetaKey)) return;
        button.SetMeta(TactileMetaKey, true);

        bool watching = false;
        void SetHeld(bool down)
        {
            if (Flag(button, HeldMetaKey) == down) return;
            button.SetMeta(HeldMetaKey, down);
            var skin = SkinOf(button);
            bool latched = Flag(button, LatchedMetaKey);
            if (skin == OverlaySkin.Vhs && Flag(button, TransportMetaKey))
            {
                ApplyKeyVisualState(button, latched, down);
                ApplyVhsIcon(button, latched || down);
            }
            var look = CurrentLook(button);
            button.SelfModulate = look.Tint;
            ApplyFocus(button, skin);
            button.PivotOffset = button.Size * 0.5f;
            var targetScale = look.Scale;
            var t = button.CreateTween().SetIgnoreTimeScale(true);
            t.TweenProperty(button, "scale", targetScale, down ? 0.035 : 0.12)
                .SetTrans(down ? Tween.TransitionType.Cubic : Tween.TransitionType.Back)
                .SetEase(Tween.EaseType.Out);
        }

        void WatchRelease()
        {
            if (!GodotObject.IsInstanceValid(button) || !button.IsInsideTree()) { watching = false; return; }
            if (button.Disabled || !Input.IsMouseButtonPressed(MouseButton.Left))
            {
                button.GetTree().ProcessFrame -= WatchRelease;
                watching = false;
                SetHeld(false);
            }
        }

        button.GuiInput += e =>
        {
            if (button.Disabled) return;
            if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left } mb) return;
            if (mb.Pressed)
            {
                // The press gives the button the focus. With the mouse as the input the overlay lets go of it again
                // (ReplayOverlay's frame), but only once the button is let go: a button that loses the focus while pressed
                // ends the press (Godot's button_up), which took the held look off at once (0.46.5).
                SetHeld(true);
                if (!watching && button.GetTree() is { } tree)
                {
                    watching = true;
                    tree.ProcessFrame += WatchRelease;
                }
            }
            else
            {
                SetHeld(false);
            }
        };
        // Godot also ends a press when the button loses the focus; the mouse button still down is no release.
        button.ButtonUp += () => { if (!Input.IsMouseButtonPressed(MouseButton.Left)) SetHeld(false); };
        button.MouseExited += () => { if (!Input.IsMouseButtonPressed(MouseButton.Left)) SetHeld(false); };
    }

    /// <summary>Marks a button as styled by <paramref name="skin"/> and gives it the held look's handling.</summary>
    private static void Skinned(Button button, OverlaySkin skin)
    {
        EnsureTactile(button);
        button.SetMeta(SkinIdMetaKey, (int)skin);
        button.SetMeta(SkinMetaKey, skin == OverlaySkin.Vhs);
        // A button greyed out while held loses the held look on the next frame (EnsureTactile's release watch); a greyed-out
        // button never takes it (its press is not read).
    }

    /// <summary>
    /// A button the skin otherwise leaves as it is (the Floors and Attention headers, the Watch as seats): the held look
    /// and the skin's focus look, nothing else.
    /// </summary>
    public static void ApplyHeldLook(Button button, OverlaySkin skin)
    {
        button.SetMeta(LatchedMetaKey, false);
        Skinned(button, skin);
        ApplyFocus(button, skin);
    }

    /// <summary>
    /// Styles one transport button for <paramref name="skin"/>, updates its top-edge LED bar, and optionally renders
    /// it mechanically latched-in (<paramref name="latched"/>, e.g. Play while playing).
    /// </summary>
    public static void ApplyTransportButton(Button button, OverlaySkin skin, Color? ledColor = null, bool ledLit = false,
        bool latched = false, bool expand = true, float stretchRatio = 1f)
    {
        button.SetMeta(LatchedMetaKey, latched);
        button.SetMeta(TransportMetaKey, true);
        Skinned(button, skin);
        bool held = IsHeld(button);
        var led = button.GetNodeOrNull<TextureRect>(LedNodeName);
        if (skin != OverlaySkin.Vhs)
        {
            button.CustomMinimumSize = new Vector2(48, 40);
            button.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
            button.SizeFlagsStretchRatio = 1f;
            button.Modulate = Colors.White;
            ClearButtonOverrides(button);
            ApplyFocus(button, skin);
            if (!held)
            {
                var look = CurrentLook(button);
                button.PivotOffset = button.Size * 0.5f;
                button.Scale = look.Scale;
                button.SelfModulate = look.Tint;
            }
            if (led != null) led.Visible = false;
            return;
        }

        button.CustomMinimumSize = new Vector2(expand ? 44 : 52, 44);
        button.SizeFlagsHorizontal = expand ? Control.SizeFlags.ExpandFill : Control.SizeFlags.ShrinkEnd;
        button.SizeFlagsStretchRatio = expand ? stretchRatio : 1f;
        ApplyKeyVisualState(button, latched, held);
        button.AddThemeStyleboxOverride("disabled", KeyTexDisabled);
        ApplyFocus(button, skin);
        ApplyVhsIcon(button, latched || held);
        button.AddThemeColorOverride("icon_disabled_color", new Color(0.34f, 0.38f, 0.43f, 0.65f));
        button.Modulate = Colors.White;
        if (!held)
        {
            var look = CurrentLook(button);
            button.PivotOffset = button.Size * 0.5f;
            button.Scale = look.Scale;
            button.SelfModulate = look.Tint;
        }

        if (led == null)
        {
            led = new TextureRect
            {
                Name = LedNodeName,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale,
                AnchorLeft = 0, AnchorRight = 1, AnchorTop = 0, AnchorBottom = 0,
                OffsetLeft = 6, OffsetRight = -6, OffsetTop = 3, OffsetBottom = 15,
            };
            button.AddChild(led);
        }
        if (ledColor is { } c && !button.Disabled)
        {
            led.Visible = true;
            led.Texture = LedStripTexture(c, ledLit);
        }
        else
        {
            led.Visible = false;
        }
    }

    private static StyleBoxFlat MakeFlatKeyStyle(Color bg, Color border, int bottomBorder = 2, int radius = 4)
    {
        var s = new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = border,
            BorderWidthTop = 1,
            BorderWidthLeft = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = bottomBorder,
            ContentMarginLeft = 8,
            ContentMarginRight = 8,
            ContentMarginTop = 5,
            ContentMarginBottom = 5,
        };
        s.SetCornerRadiusAll(radius);
        return s;
    }

    /// <summary>Styles compact text/toggle buttons (such as "As played") for <paramref name="skin"/>.</summary>
    public static void ApplyCompactButton(Button button, OverlaySkin skin, bool active = false)
    {
        button.SetMeta(LatchedMetaKey, false);
        Skinned(button, skin);
        if (skin != OverlaySkin.Vhs)
        {
            if (!IsHeld(button)) button.Scale = Vector2.One;
            button.Modulate = Colors.White;
            ClearButtonOverrides(button);
            ApplyFocus(button, skin);
            return;
        }
        var normal = active ? MakeFlatKeyStyle(VhsFloorActiveBg, VhsGreen, 1, 4) : MakeFlatKeyStyle(new Color(0.145f, 0.168f, 0.205f), new Color(0.27f, 0.31f, 0.38f), 2, 4);
        var hover = active ? MakeFlatKeyStyle(new Color(0.08f, 0.22f, 0.13f), VhsGreen, 1, 4) : MakeFlatKeyStyle(new Color(0.19f, 0.22f, 0.27f), new Color(0.36f, 0.41f, 0.49f), 2, 4);
        var pressed = MakeFlatKeyStyle(new Color(0.08f, 0.095f, 0.12f), new Color(0.16f, 0.19f, 0.24f), 1, 4);
        var disabled = MakeFlatKeyStyle(new Color(0.095f, 0.11f, 0.135f, 0.85f), new Color(0.16f, 0.18f, 0.22f, 0.7f), 1, 4);
        button.AddThemeStyleboxOverride("normal", normal);
        button.AddThemeStyleboxOverride("hover", hover);
        button.AddThemeStyleboxOverride("pressed", pressed);
        button.AddThemeStyleboxOverride("hover_pressed", pressed);
        button.AddThemeStyleboxOverride("disabled", disabled);
        ApplyFocus(button, skin);
        button.AddThemeColorOverride("font_color", active ? VhsGreen : VhsText);
        button.AddThemeColorOverride("font_hover_color", active ? VhsGreen : Colors.White);
        button.AddThemeColorOverride("font_pressed_color", VhsGreen);
        button.AddThemeColorOverride("font_hover_pressed_color", VhsGreen);
        button.AddThemeColorOverride("font_disabled_color", new Color(0.42f, 0.46f, 0.52f));
    }

    private static void ClearButtonOverrides(Button button)
    {
        foreach (string s in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" })
            button.RemoveThemeStyleboxOverride(s);
        foreach (string c in new[] { "icon_normal_color", "icon_hover_color", "icon_pressed_color", "icon_hover_pressed_color", "icon_disabled_color",
            "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_disabled_color" })
            button.RemoveThemeColorOverride(c);
    }

    // ---------------------------------------------------------------- hardware fader slider

    private static Texture2D? _faderKnob, _faderKnobHi;

    private static Texture2D FaderKnob(bool highlight)
    {
        ref var slot = ref (highlight ? ref _faderKnobHi : ref _faderKnob);
        if (slot != null) return slot;
        const int w = 12, h = 22;
        var img = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                bool edge = x == 0 || x == w - 1 || y == 0 || y == h - 1;
                bool groove = x == w / 2 - 1 || x == w / 2;
                Color col;
                if (edge) col = new Color(0.08f, 0.09f, 0.11f, 1f);
                else if (groove) col = highlight ? VhsGreen : new Color(0.14f, 0.16f, 0.19f, 1f);
                else
                {
                    float shade = 0.44f + 0.16f * (1f - MathF.Abs(x - w * 0.5f) / (w * 0.5f));
                    if (highlight) shade += 0.12f;
                    col = new Color(shade, shade * 1.03f, shade * 1.08f, 1f);
                }
                img.SetPixel(x, y, col);
            }
        slot = ImageTexture.CreateFromImage(img);
        return slot;
    }

    public static void ApplySlider(HSlider slider, OverlaySkin skin)
    {
        if (skin != OverlaySkin.Vhs)
        {
            slider.RemoveThemeStyleboxOverride("slider");
            slider.RemoveThemeStyleboxOverride("grabber_area");
            slider.RemoveThemeStyleboxOverride("grabber_area_highlight");
            slider.RemoveThemeIconOverride("grabber");
            slider.RemoveThemeIconOverride("grabber_highlight");
            slider.AddThemeStyleboxOverride("focus", UiKit.FocusStyle());
            return;
        }
        var track = new StyleBoxFlat
        {
            BgColor = new Color(0.035f, 0.042f, 0.056f),
            BorderColor = new Color(0.19f, 0.225f, 0.275f),
            ContentMarginTop = 3,
            ContentMarginBottom = 3,
        };
        track.SetBorderWidthAll(1);
        track.SetCornerRadiusAll(2);
        var fill = new StyleBoxFlat
        {
            BgColor = new Color(0.14f, 0.62f, 0.30f),
            ContentMarginTop = 3,
            ContentMarginBottom = 3,
        };
        fill.SetCornerRadiusAll(2);
        slider.AddThemeStyleboxOverride("slider", track);
        slider.AddThemeStyleboxOverride("grabber_area", fill);
        slider.AddThemeStyleboxOverride("grabber_area_highlight", fill);
        slider.AddThemeIconOverride("grabber", FaderKnob(false));
        slider.AddThemeIconOverride("grabber_highlight", FaderKnob(true));
        slider.AddThemeStyleboxOverride("focus", FocusStyle(OverlaySkin.Vhs));
    }

    // ---------------------------------------------------------------- monochrome floor icons (no underline in VHS)

    private static Shader? _monoShader;
    private static ShaderMaterial? _monoNormal, _monoActive;

    private static ShaderMaterial MonoMaterial(bool active)
    {
        ref var slot = ref (active ? ref _monoActive : ref _monoNormal);
        if (slot != null) return slot;
        _monoShader ??= new Shader
        {
            Code = """
                   shader_type canvas_item;
                   uniform vec4 tint : source_color = vec4(0.69, 0.74, 0.79, 1.0);
                   void fragment() {
                       vec4 c = texture(TEXTURE, UV);
                       float lum = dot(c.rgb, vec3(0.299, 0.587, 0.114));
                       float v = clamp(lum * 1.15 + 0.08, 0.0, 1.0);
                       COLOR = vec4(tint.rgb * v, c.a * tint.a);
                   }
                   """,
        };
        var mat = new ShaderMaterial { Shader = _monoShader };
        mat.SetShaderParameter("tint", active ? VhsGreen : VhsIconMono);
        slot = mat;
        return mat;
    }

    private static StyleBoxFlat? _floorNormal, _floorHover, _floorActive;
    private static StyleBoxFlat FloorCellNormal => _floorNormal ??= MakeFlatKeyStyle(VhsFloorBg, new Color(0.22f, 0.255f, 0.315f), 1, 4);
    private static StyleBoxFlat FloorCellHover => _floorHover ??= MakeFlatKeyStyle(new Color(0.165f, 0.19f, 0.235f), new Color(0.34f, 0.40f, 0.47f), 1, 4);
    private static StyleBoxFlat FloorCellActive => _floorActive ??= MakeFlatKeyStyle(VhsFloorActiveBg, VhsGreen, 1, 4);

    /// <summary>Styles one floor-strip button cell and its icon/underline/number for <paramref name="skin"/>.</summary>
    public static void ApplyFloorCell(Button button, TextureRect? icon, ColorRect mark, Label number, OverlaySkin skin, bool active, bool seekable)
    {
        button.SetMeta(LatchedMetaKey, false);
        Skinned(button, skin);
        if (skin != OverlaySkin.Vhs)
        {
            button.Flat = true;
            ClearButtonOverrides(button);
            ApplyFocus(button, skin);
            if (icon != null) icon.Material = null;
            mark.Color = UiKit.Gold;
            mark.Visible = active;
            number.AddThemeColorOverride("font_color", UiKit.Dim);
            button.Modulate = seekable ? Colors.White : new Color(1, 1, 1, 0.35f);
            return;
        }

        button.Flat = false;
        button.AddThemeStyleboxOverride("normal", active ? FloorCellActive : FloorCellNormal);
        button.AddThemeStyleboxOverride("hover", active ? FloorCellActive : FloorCellHover);
        button.AddThemeStyleboxOverride("pressed", KeyTexPressed);
        button.AddThemeStyleboxOverride("hover_pressed", KeyTexPressed);
        ApplyFocus(button, skin);
        if (icon != null) icon.Material = MonoMaterial(active);
        mark.Visible = false;
        number.AddThemeColorOverride("font_color", active ? VhsGreen : VhsDim);
        button.Modulate = seekable ? Colors.White : new Color(1, 1, 1, 0.35f);
    }

    // ---------------------------------------------------------------- recessed VFD bezel + faux-glass glare

    private static StyleBoxTexture? _vfdFrameStyle;

    private static StyleBoxTexture VfdFrameStyle()
    {
        if (_vfdFrameStyle != null) return _vfdFrameStyle;
        const int w = 64, h = 44, r = 7;
        var img = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float a = RoundedCornerAlpha(x, y, w, h, r);
                if (a <= 0f) { img.SetPixel(x, y, new Color(0, 0, 0, 0)); continue; }

                // Double-beveled recessed housing: outer dark top-left shadow, outer bright bottom-right catch-light,
                // dark recessed trough, and crisp dark-emerald glass rim inside.
                bool outerTopLeft = (y == 0 || x == 0) || (y == 1 && x < w - 2) || (x == 1 && y < h - 2);
                bool outerBotRight = y == h - 1 || x == w - 1;
                bool innerRim = y == 2 || y == h - 2 || x == 2 || x == w - 2;
                bool innerGlassEdge = y == 3 || y == h - 3 || x == 3 || x == w - 3;

                Color c;
                if (outerBotRight) c = new Color(0.28f, 0.325f, 0.39f, 0.95f * a);
                else if (outerTopLeft) c = new Color(0.03f, 0.036f, 0.048f, 0.98f * a);
                else if (innerRim) c = new Color(0.055f, 0.070f, 0.062f, 1f * a);
                else if (innerGlassEdge) c = new Color(0.11f, 0.21f, 0.145f, 1f * a);
                else c = new Color(0.015f, 0.034f, 0.022f, 1f * a);
                img.SetPixel(x, y, c);
            }

        _vfdFrameStyle = new StyleBoxTexture
        {
            Texture = ImageTexture.CreateFromImage(img),
            TextureMarginLeft = 10,
            TextureMarginRight = 10,
            TextureMarginTop = 10,
            TextureMarginBottom = 10,
            ContentMarginLeft = 7,
            ContentMarginRight = 7,
            ContentMarginTop = 5,
            ContentMarginBottom = 5,
        };
        return _vfdFrameStyle;
    }

    private static readonly Dictionary<uint, Texture2D> DotTextures = new();

    private static Texture2D PowerDotTexture(Color color)
    {
        uint key = color.ToRgba32();
        if (DotTextures.TryGetValue(key, out var cached)) return cached;
        const int s = 14;
        var img = Image.CreateEmpty(s, s, false, Image.Format.Rgba8);
        float c = (s - 1) * 0.5f;
        for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
            {
                float d = MathF.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                if (d <= 2.6f)
                {
                    float core = 1f - d / 3.2f;
                    img.SetPixel(x, y, new Color(
                        Math.Min(1f, color.R + 0.38f * core),
                        Math.Min(1f, color.G + 0.38f * core),
                        Math.Min(1f, color.B + 0.38f * core),
                        1f));
                }
                else
                {
                    float glow = MathF.Exp(-(d - 2.4f) * 0.72f) * 0.65f;
                    img.SetPixel(x, y, new Color(color.R, color.G, color.B, Math.Clamp(glow, 0f, 1f)));
                }
            }
        var tex = ImageTexture.CreateFromImage(img);
        DotTextures[key] = tex;
        return tex;
    }

    /// <summary>
    /// Option 2 top header bezel for the VHS skin: "CAIRN PLAYBACK" + glowing status LED on the left, and a taller,
    /// double-beveled smoked-glass mini-VFD counter ("▶  T 02/05   042/186", with the turn readout unlit
    /// outside an active fight) with diagonal glass glare on the right.
    /// </summary>
    internal sealed class VhsBezel
    {
        public VBoxContainer Root { get; }
        private readonly TextureRect _ledDot;
        private readonly TextureRect _vfdImage;
        private string? _lastKey;
        private uint _lastDot;

        /// <summary>Current turn readout drawn in the VFD glass (0, 0 when empty / outside an active fight).</summary>
        public (int Current, int Total) DisplayedTurn { get; private set; }

        public VhsBezel()
        {
            Root = new VBoxContainer { Name = "CairnVhsBezel", MouseFilter = Control.MouseFilterEnum.Ignore };
            Root.AddThemeConstantOverride("separation", 5);

            var pad = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            pad.AddThemeConstantOverride("margin_left", 12);
            pad.AddThemeConstantOverride("margin_right", 12);
            var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            row.AddThemeConstantOverride("separation", 6);
            pad.AddChild(row);

            var brand = UiKit.Label(13, new Color(0.78f, 0.82f, 0.87f), wrap: false);
            brand.Text = "CAIRN PLAYBACK";
            brand.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(brand);

            _ledDot = new TextureRect
            {
                CustomMinimumSize = new Vector2(14, 14),
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            row.AddChild(_ledDot);

            var spacer = new Control
            {
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            row.AddChild(spacer);

            var vfdFrame = new PanelContainer
            {
                Name = "CairnVhsVfd",
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            vfdFrame.AddThemeStyleboxOverride("panel", VfdFrameStyle());
            _vfdImage = new TextureRect
            {
                CustomMinimumSize = new Vector2(276, 28),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            vfdFrame.AddChild(_vfdImage);
            row.AddChild(vfdFrame);

            Root.AddChild(pad);
            Root.AddChild(MakeGroove("CairnVhsHeaderGroove"));
        }

        public void Update(bool playing, bool stuck, bool armed, int currentDecision, int totalDecisions,
            int currentTurn = 0, int totalTurns = 0)
        {
            var dotColor = stuck ? VhsRed : armed ? VhsAmber : VhsGreen;
            if (dotColor.ToRgba32() != _lastDot)
            {
                _lastDot = dotColor.ToRgba32();
                _ledDot.Texture = PowerDotTexture(dotColor);
            }
            char state = stuck ? '!' : playing ? '>' : '|';
            int cur = Math.Clamp(currentDecision, 0, 9999);
            int tot = Math.Clamp(totalDecisions, 0, 9999);
            int turnCur = currentTurn > 0 && totalTurns > 0 ? Math.Clamp(currentTurn, 1, 999) : 0;
            int turnTot = turnCur > 0 ? Math.Clamp(totalTurns, 1, 999) : 0;
            DisplayedTurn = (turnCur, turnTot);
            string key = $"{state}|{cur}|{tot}|{turnCur}|{turnTot}";
            if (key == _lastKey) return;
            _lastKey = key;
            _vfdImage.Texture = VfdRenderer.Render(state, cur, tot, turnCur, turnTot);
        }
    }

    // ---------------------------------------------------------------- procedural 7-segment VFD + faux-glass glare

    private static class VfdRenderer
    {
        // Drawn at 2x resolution for crisp anti-aliased scaling into 276x28.
        private const int W = 552, H = 56;

        private static int DigitMask(char ch) => ch switch
        {
            '0' => 0b0111111,
            '1' => 0b0000110,
            '2' => 0b1011011,
            '3' => 0b1001111,
            '4' => 0b1100110,
            '5' => 0b1101101,
            '6' => 0b1111101,
            '7' => 0b0000111,
            '8' => 0b1111111,
            '9' => 0b1101111,
            _ => 0,
        };

        public static ImageTexture Render(char state, int current, int total, int currentTurn, int totalTurns)
        {
            var img = Image.CreateEmpty(W, H, false, Image.Format.Rgba8);
            // Deep smoked-acrylic base with subtle vertical vignette.
            for (int y = 0; y < H; y++)
            {
                float t = y / (float)(H - 1);
                float vig = 1f - 0.25f * MathF.Abs(t - 0.5f) * 2f;
                for (int x = 0; x < W; x++)
                    img.SetPixel(x, y, new Color(0.012f * vig, (0.032f + 0.010f * (1f - t)) * vig, 0.020f * vig, 1f));
            }

            // 1. State glyph on the left (play triangle, pause bars, or stuck exclamation).
            DrawStateGlyph(img, state, 14, 12, 34, 32);

            // 2. Current / Total decision counter on the right ("042/186" or "0042/1250" when total >= 1000).
            int width = total >= 1000 || current >= 1000 ? 4 : 3;
            string fmt = width == 4 ? "0000" : "000";
            string curStr = current.ToString(fmt, System.Globalization.CultureInfo.InvariantCulture);
            string totStr = total.ToString(fmt, System.Globalization.CultureInfo.InvariantCulture);

            int digitW = width == 4 ? 20 : 24;
            int digitH = 40;
            int step = width == 4 ? 25 : 30;
            int slashW = width == 4 ? 18 : 20;
            int slashPad = width == 4 ? 6 : 7;
            int groupW = (width - 1) * step + digitW;
            int totalW = groupW * 2 + slashPad + slashW;
            int x0 = W - 14 - totalW;
            int y0 = (H - digitH) / 2;

            var slashColor = new Color(0.18f, 0.82f, 0.40f, 1f);
            var totColor = new Color(0.18f, 0.84f, 0.42f, 1f);
            for (int i = 0; i < width; i++)
                DrawSevenSeg(img, x0 + i * step, y0, digitW, digitH, DigitMask(curStr[i]), VhsGreen, VhsGreenGhost);

            int slashX = x0 + groupW + slashPad;
            DrawSlash(img, slashX, y0 + 2, slashW - 8, digitH - 4, slashColor);

            int totX = slashX + slashW;
            for (int i = 0; i < width; i++)
                DrawSevenSeg(img, totX + i * step, y0, digitW, digitH, DigitMask(totStr[i]), totColor, VhsGreenGhost);

            // 3. The fight's turn counter in the middle ("T 02/05"); outside an active fight all of it stays, unlit.
            {
                bool lit = currentTurn > 0 && totalTurns > 0;
                int tWidth = totalTurns >= 100 || currentTurn >= 100 ? 3 : 2;
                string tFmt = tWidth == 3 ? "000" : "00";
                string tCurStr = currentTurn.ToString(tFmt, System.Globalization.CultureInfo.InvariantCulture);
                string tTotStr = totalTurns.ToString(tFmt, System.Globalization.CultureInfo.InvariantCulture);

                int tDigitW = tWidth == 3 ? 18 : 22;
                int tStep = tWidth == 3 ? 22 : 28;
                int tSlashW = tWidth == 3 ? 14 : 18;
                int tSlashPad = tWidth == 3 ? 5 : 7;
                int tGroupW = (tWidth - 1) * tStep + tDigitW;
                int tDigitsW = tGroupW * 2 + tSlashPad + tSlashW;

                const int prefixW = 21, prefixH = 28;
                int prefixGap = tWidth == 3 ? 8 : 12;
                int blockW = prefixW + prefixGap + tDigitsW;

                int zoneLeft = 56;
                int zoneRight = x0 - 30;
                int tx = zoneLeft + Math.Max(0, (zoneRight - zoneLeft - blockW) / 2);

                // Unlit, the slash's rows overlap, so each is fainter to come out as dark as a segment.
                var tSlashColor = lit ? slashColor : new Color(VhsGreenGhost, VhsGreenGhost.A * 0.57f);

                DrawTurnPrefixT(img, tx, y0 + digitH - prefixH, prefixW, prefixH, lit ? slashColor : VhsGreenGhost, lit ? 0.18f : 0f);

                int dStart = tx + prefixW + prefixGap;
                for (int i = 0; i < tWidth; i++)
                    DrawSevenSeg(img, dStart + i * tStep, y0, tDigitW, digitH, lit ? DigitMask(tCurStr[i]) : 0, VhsGreen, VhsGreenGhost);

                int tSlashX = dStart + tGroupW + tSlashPad;
                DrawSlash(img, tSlashX, y0 + 2, tSlashW - 8, digitH - 4, tSlashColor, lit ? 0.22f : 0f);

                int tTotX = tSlashX + tSlashW;
                for (int i = 0; i < tWidth; i++)
                    DrawSevenSeg(img, tTotX + i * tStep, y0, tDigitW, digitH, lit ? DigitMask(tTotStr[i]) : 0, totColor, VhsGreenGhost);
            }

            // 4. Faux-glass diagonal specular glare across the upper-left + subtle top glass highlight.
            for (int y = 0; y < H; y++)
            {
                float ny = y / (float)(H - 1);
                for (int x = 0; x < W; x++)
                {
                    float diag = x + y * 1.45f;
                    float glare = 0f;
                    // Primary diagonal reflection pane on the left ~45% of the glass.
                    if (diag < 250f)
                    {
                        float edge = Math.Clamp((250f - diag) / 4f, 0f, 1f);
                        glare += edge * (0.095f * (1f - ny * 0.55f) + 0.025f);
                    }
                    // Secondary narrower reflection stripe for realistic acrylic depth.
                    if (diag > 270f && diag < 302f)
                    {
                        float e1 = Math.Clamp((diag - 270f) / 3f, 0f, 1f);
                        float e2 = Math.Clamp((302f - diag) / 3f, 0f, 1f);
                        glare += e1 * e2 * 0.048f * (1f - ny * 0.45f);
                    }
                    // Crisp 2 px top specular glass edge.
                    if (y <= 1) glare += (2 - y) * 0.045f;

                    if (glare > 0f)
                        BlendPixel(img, x, y, new Color(0.76f, 0.94f, 0.86f, Math.Clamp(glare, 0f, 0.22f)));
                }
            }

            return ImageTexture.CreateFromImage(img);
        }

        private static void DrawTurnPrefixT(Image img, int x0, int y0, int w, int h, Color color, float haloAlpha)
        {
            const int barH = 5, stemW = 5;
            FillRectGlow(img, x0, y0, w, barH, color, haloAlpha);
            FillRectGlow(img, x0 + (w - stemW) / 2, y0 + barH, stemW, h - barH, color, haloAlpha);
        }

        /// <summary>Play and pause partly over each other (pause a little to the right, so each can be told), as a display's fixed segments: the one that is not on stays, unlit.</summary>
        private static void DrawStateGlyph(Image img, char state, int x0, int y0, int w, int h)
        {
            const int playX = 5, playW = 22;
            bool Play(int x, int y) => x >= playX && x - playX < (int)((1f - MathF.Abs((y - h * 0.5f) / (h * 0.5f))) * playW);
            bool Pause(int x, int y) => y >= 2 && y < h - 2 && (x is >= 14 and < 21 || x is >= 26 and < 33);

            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (Play(x, y) || Pause(x, y)) BlendPixel(img, x0 + x, y0 + y, VhsGreenGhost);

            if (state is '>' or '|')
            {
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        if (state == '>' ? Play(x, y) : Pause(x, y)) BlendGlowPixel(img, x0 + x, y0 + y, VhsGreen);
            }
            else
            {
                FillRectGlow(img, x0 + 14, y0 + 2, 6, h - 12, VhsRed);
                FillRectGlow(img, x0 + 14, y0 + h - 7, 6, 6, VhsRed);
            }
        }

        private static void DrawSlash(Image img, int x0, int y0, int w, int h, Color color, float haloAlpha = 0.22f)
        {
            for (int y = 0; y < h; y++)
            {
                float t = 1f - y / (float)(h - 1);
                int x = x0 + (int)(t * w);
                FillRectGlow(img, x, y0 + y, 4, 2, color, haloAlpha);
            }
        }

        private static void DrawSevenSeg(Image img, int x, int y, int w, int h, int mask, Color on, Color off)
        {
            int t = Math.Max(4, w / 5);
            int half = h / 2;
            int g = 2;
            DrawHSeg(img, x + g + 1, y, w - 2 * g - 2, t, (mask & 0b0000001) != 0 ? on : off, (mask & 0b0000001) != 0);
            DrawHSeg(img, x + g + 1, y + half - t / 2, w - 2 * g - 2, t, (mask & 0b1000000) != 0 ? on : off, (mask & 0b1000000) != 0);
            DrawHSeg(img, x + g + 1, y + h - t, w - 2 * g - 2, t, (mask & 0b0001000) != 0 ? on : off, (mask & 0b0001000) != 0);
            int vh = half - t / 2 - g;
            DrawVSeg(img, x, y + g + 1, t, vh, (mask & 0b0100000) != 0 ? on : off, (mask & 0b0100000) != 0);
            DrawVSeg(img, x + w - t, y + g + 1, t, vh, (mask & 0b0000010) != 0 ? on : off, (mask & 0b0000010) != 0);
            DrawVSeg(img, x, y + half + g, t, vh, (mask & 0b0010000) != 0 ? on : off, (mask & 0b0010000) != 0);
            DrawVSeg(img, x + w - t, y + half + g, t, vh, (mask & 0b0000100) != 0 ? on : off, (mask & 0b0000100) != 0);
        }

        private static void DrawHSeg(Image img, int x0, int y0, int w, int t, Color c, bool glow)
        {
            for (int dy = 0; dy < t; dy++)
            {
                int inset = (dy == 0 || dy == t - 1) ? 1 : 0;
                for (int dx = inset; dx < w - inset; dx++)
                    if (glow) BlendGlowPixel(img, x0 + dx, y0 + dy, c);
                    else BlendPixel(img, x0 + dx, y0 + dy, c);
            }
        }

        private static void DrawVSeg(Image img, int x0, int y0, int t, int h, Color c, bool glow)
        {
            for (int dx = 0; dx < t; dx++)
            {
                int inset = (dx == 0 || dx == t - 1) ? 1 : 0;
                for (int dy = inset; dy < h - inset; dy++)
                    if (glow) BlendGlowPixel(img, x0 + dx, y0 + dy, c);
                    else BlendPixel(img, x0 + dx, y0 + dy, c);
            }
        }

        private static void FillRectGlow(Image img, int x0, int y0, int w, int h, Color c, float haloAlpha = 0.22f)
        {
            for (int y = y0; y < y0 + h; y++)
                for (int x = x0; x < x0 + w; x++)
                    BlendGlowPixel(img, x, y, c, haloAlpha);
        }

        private static void BlendGlowPixel(Image img, int x, int y, Color c, float haloAlpha = 0.22f)
        {
            BlendPixel(img, x, y, c);
            var halo = new Color(c.R, c.G, c.B, haloAlpha);
            BlendPixel(img, x - 1, y, halo);
            BlendPixel(img, x + 1, y, halo);
            BlendPixel(img, x, y - 1, halo);
            BlendPixel(img, x, y + 1, halo);
        }

        private static void BlendPixel(Image img, int x, int y, Color c)
        {
            if (x < 0 || y < 0 || x >= W || y >= H) return;
            var dst = img.GetPixel(x, y);
            float a = c.A;
            img.SetPixel(x, y, new Color(
                Mathf.Clamp(dst.R * (1f - a) + c.R * a, 0f, 1f),
                Mathf.Clamp(dst.G * (1f - a) + c.G * a, 0f, 1f),
                Mathf.Clamp(dst.B * (1f - a) + c.B * a, 0f, 1f),
                1f));
        }
    }
}
