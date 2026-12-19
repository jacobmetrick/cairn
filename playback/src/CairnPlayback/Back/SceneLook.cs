using System.Globalization;
using Godot;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace CairnPlayback;

/// <summary>
/// The whole fight scene as it looks now: every node that can be seen, by where it hangs in the scene, with what makes its look
/// (place, size, colours, animation, particles, texture, text, shader settings), and the sounds that go on. It names no monster,
/// card or effect: whatever the game draws is in it. A node that is hidden or fully transparent is the same as none.
/// </summary>
internal static class SceneLook
{
    private static readonly Dictionary<ulong, string[]> Uniforms = new();
    private static bool _lasting;

    /// <summary>Only what lasts beyond a move, of the creatures and the background: what is there, colours, what each animation comes to
    /// rest in, particles, parts the game sets the size of, and the sounds. Cheap enough to take at once, and the same while a move still plays.</summary>
    public static Dictionary<string, string> TakeLasting()
    {
        _lasting = true;
        try
        {
            var look = new Dictionary<string, string>(StringComparer.Ordinal);
            if (NCombatRoom.Instance is not { } room || !GodotObject.IsInstanceValid(room)) return look;
            foreach (var node in room.CreatureNodes)
                if (GodotObject.IsInstanceValid(node)) Walk(node.Visuals, NameOf(node), look);
            if (room.Background is { } background && GodotObject.IsInstanceValid(background)) Walk(background, "background", look);
            Sounds(look);
            return look;
        }
        finally { _lasting = false; }
    }

    private static void Sounds(Dictionary<string, string> look)
    {
        var sounds = SoundNotes.Now();
        foreach (var (path, (settings, _)) in sounds.Loops) look["sound " + path + "|loop"] = "on " + string.Join(" ", settings.Select(s => $"{s.Key}={F(s.Value)}"));
        foreach (var (label, value) in sounds.Music) if (value != 0) look["music " + label + "|is"] = F(value);
    }

    /// <summary>Where (a path in the scene) and what (a property): how it is. Empty without a combat room.</summary>
    public static Dictionary<string, string> Take()
    {
        var look = new Dictionary<string, string>(StringComparer.Ordinal);
        if (NCombatRoom.Instance is not { } room || !GodotObject.IsInstanceValid(room)) return look;
        Walk(room, "room", look);
        if (MegaCrit.Sts2.Core.Nodes.NRun.Instance?.GlobalUi is { } ui)
        {
            Walk(ui.RelicInventory, "relics", look);
            Walk(ui.TopBar.PotionContainer, "potions", look);
        }
        Sounds(look);
        return look;
    }

    private static string F(float v) => (Math.Abs(v) < 0.005f ? 0f : v).ToString("0.##", CultureInfo.InvariantCulture);
    private static string V(Vector2 v) => $"({F(v.X)}, {F(v.Y)})";
    private static string C(Color c) => $"({F(c.R)}, {F(c.G)}, {F(c.B)}, {F(c.A)})";

    /// <summary>The scene's own names are the same in every copy of it; a node added later gets a name that is not, so it goes by its type.</summary>
    private static string NameOf(Node n) => n switch
    {
        NCreature c => $"creature {c.Entity.Monster?.Id.Entry ?? "PLAYER"} {c.Entity.CombatId}",
        NCard card => "card " + (card.Model?.Id.Entry ?? "-"),
        NHandCardHolder => "hand card",
        _ when n.Name.ToString() is var name && !name.Contains('@') && n.Owner != null => name,
        _ => n.GetType().Name + (n.SceneFilePath is { Length: > 0 } scene ? " " + scene.GetFile() : ""),
    };

    private static bool _animated;

    private static void Walk(Node n, string key, Dictionary<string, string> look)
    {
        bool above = _animated;
        look[key + "|there"] = n.GetType().Name;
        if (n is CanvasItem item)
        {
            Canvas(item, key, look);
            _animated |= item.GetClass() == "SpineSprite";
        }
        var used = new Dictionary<string, int>(StringComparer.Ordinal);
        int count = n.GetChildCount();
        // Where several of a kind stand beside each other (a hand's cards, powers), by where they stand.
        var children = Enumerable.Range(0, count).Select(i => n.GetChild(i));
        if (n is Control && !_animated) children = children.OrderBy(c => c is Control x ? (x.Position.Y, x.Position.X) : default);
        foreach (var child in children.ToList())
        {
            if (!GodotObject.IsInstanceValid(child) || child.IsQueuedForDeletion()) continue;
            if (child is CanvasItem c && (!c.Visible || c.Modulate.A < 0.005f)) continue;
            // A card's glow is put out by its width alone, and keeps its last colour.
            if (child is NCardHighlight { Material: ShaderMaterial glow } && glow.GetShaderParameter("width").AsSingle() < 0.005f) continue;
            // An animation's own meshes.
            if (child.Owner == null && child.SceneFilePath.Length == 0 && child.GetType().Namespace == "Godot") continue;
            string name = NameOf(child);
            int k = used[name] = used.GetValueOrDefault(name) + 1;
            Walk(child, $"{key}/{name}{(k > 1 ? "#" + k : "")}", look);
        }
        _animated = above;
    }

    private static void Canvas(CanvasItem item, string key, Dictionary<string, string> look)
    {
        void Put(string what, string value) => look[key + "|" + what] = value;
        if (item.Modulate != Colors.White) Put("modulate", C(item.Modulate));
        if (item.SelfModulate != Colors.White) Put("self_modulate", C(item.SelfModulate));
        // What hangs on an animation moves with it; where the game aims one of its bones is set anew for each move.
        if (!_lasting) Place(item, Put, _animated);
        switch (item)
        {
            case GpuParticles2D p: if (!p.OneShot) Put("particles", p.Emitting ? $"on, {p.Amount}" : "off"); break;
            case CpuParticles2D p: if (!p.OneShot) Put("particles", p.Emitting ? $"on, {p.Amount}" : "off"); break;
        }
        switch (item.GetClass())
        {
            case "SpineSprite": Spine(item, Put); break;
            // A bone the game's code sets, not the animation (a growing part, an aim point).
            case "SpineBoneNode" when item.Get("bone_mode").AsInt32() == 1: Put("set scale", V(((Node2D)item).Scale)); break;
        }
    }

    private static void Place(CanvasItem item, Action<string, string> Put, bool animated)
    {
        if (item.ZIndex != 0) Put("z", item.ZIndex.ToString(CultureInfo.InvariantCulture));
        switch (item)
        {
            case Node2D when animated: break;
            case Node2D n:
                Put("position", V(n.Position));
                Put("scale", V(n.Scale));
                if (n.Rotation != 0) Put("rotation", F(n.Rotation));
                break;
            case Control c:
                Put("position", V(c.Position));
                Put("size", V(c.Size));
                Put("scale", V(c.Scale));
                if (c.Rotation != 0) Put("rotation", F(c.Rotation));
                if (c.MouseFilter != Control.MouseFilterEnum.Ignore) Put("mouse", c.MouseFilter.ToString());
                break;
        }
        switch (item)
        {
            case TextureRect t: Put("texture", t.Texture?.ResourcePath ?? ""); break;
            case Sprite2D s: Put("texture", s.Texture?.ResourcePath ?? ""); break;
            case Label l: Put("text", l.Text); break;
            case RichTextLabel r: Put("text", r.Text); break;
        }
        if (item.Material is ShaderMaterial { Shader: { } shader } material)
            foreach (string name in UniformsOf(shader))
                Put("shader " + name, Text(material.GetShaderParameter(name)));
    }

    private static string Text(Variant v)
    {
        using (v)
            return v.VariantType switch
            {
                Variant.Type.Nil => "",
                Variant.Type.Float => F(v.AsSingle()),
                Variant.Type.Vector2 => V(v.AsVector2()),
                Variant.Type.Color => C(v.AsColor()),
                Variant.Type.Object => "object",
                _ => v.ToString(),
            };
    }

    private static string[] UniformsOf(Shader shader)
    {
        if (Uniforms.TryGetValue(shader.GetInstanceId(), out var names)) return names;
        var found = new List<string>();
        using (var list = shader.GetShaderUniformList())
            foreach (var entry in list)
                using (var d = entry.AsGodotDictionary())
                    found.Add(d["name"].AsString());
        return Uniforms[shader.GetInstanceId()] = found.ToArray();
    }

    /// <summary>Each track by what it comes to rest in.</summary>
    private static void Spine(CanvasItem sprite, Action<string, string> put)
    {
        if (new MegaSprite(sprite).GetAnimationState() is not { } state) return;
        for (int track = 0; track < 5; track++)
            if (state.GetQueuedAnimationNames(track) is { Count: > 0 } names && names[^1] != "<empty>") put("animation " + track, names[^1]);
    }
}
