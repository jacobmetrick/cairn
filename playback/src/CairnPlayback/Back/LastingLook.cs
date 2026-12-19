using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Nodes.Audio;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Vfx;

namespace CairnPlayback;

/// <summary>
/// What lasts of a fight's look beyond the move that made it, noted with a fight copy and put back with it (0.53.0). A copy holds
/// the model; the game changes the screen as moves are played and never looks back, so what a later move left on the screen stayed
/// after a Back, and what it took away stayed gone. This names no monster and no effect. It notes every node of the creatures and
/// of the fight's background: whether it is shown, its colours, its place and size where the game's code sets them, whether its
/// particles flow, what its animations come to rest in, and the simple values its script keeps; nodes the game added (a stolen
/// card, a sleeper's breath, a form's effect); and the looping sounds and the music's settings. A Back puts each back, takes off
/// what was added since, and makes again what was taken away (<see cref="Make"/>). What it cannot is returned, and the Back loads
/// instead (<see cref="StepBack"/>): then the game draws it all itself.
/// <para>A note can be taken in the middle of a move, as the replay does not wait for animations. What an animation switches on and
/// off and is seen only then is passing: how it was in the nearest copy of the fight where the same creature was at rest stands
/// in for it (<see cref="Settle"/>). Colours, places and sizes the game's code sets, so they are taken as they were.</para>
/// </summary>
internal static class LastingLook
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    /// <summary>The animation tracks looked at. The game uses the first four.</summary>
    private const int Tracks = 5;

    public sealed record Track(string Name, bool Loop);

    /// <summary>One node. <see cref="Added"/>: by the game's code, not part of its scene. <see cref="Shown"/>: with everything
    /// above it. <see cref="Held"/>: a monster or a power holds it, so it is there for good and not passing by.</summary>
    public sealed class Part
    {
        public required Node Node;
        public bool Added, Shown, Held;
        public CardModel? Card;
        public bool Visible = true;
        public Color Modulate = Colors.White, Self = Colors.White;
        public (bool On, int Amount)? Particles;
        public Vector2? Place, Size;
        public Track?[]? Rests;
        public (FieldInfo Field, object? Value)[] Values = Array.Empty<(FieldInfo, object?)>();
    }

    /// <summary>A creature's or the background's nodes, by their path.</summary>
    public sealed class Tree
    {
        public bool AtRest = true;
        public readonly Dictionary<string, Part> Parts = new(StringComparer.Ordinal);
    }

    /// <summary><see cref="Ahead"/>: by name, when a move still playing at the note goes on to it.</summary>
    private sealed record Box(Vector2 Place, Vector2 Size, Vector2 Intents, string? Ahead);

    public sealed class Scene
    {
        internal readonly Dictionary<object, Tree> Trees = new(ReferenceEqualityComparer.Instance);
        internal readonly Dictionary<Creature, object> Boxes = new(ReferenceEqualityComparer.Instance);
        internal readonly Dictionary<Creature, List<(object Power, Variant Pulse)>> PowerOrder = new(ReferenceEqualityComparer.Instance);
        internal readonly Dictionary<Creature, Dictionary<string, (string, float)>> CreatureLoops = new(ReferenceEqualityComparer.Instance);
        internal readonly List<(object Holder, FieldInfo Field, Node? Node)> Holds = new();
        internal readonly List<(Creature Creature, FieldInfo Event, Delegate Handler)> Handlers = new();
        internal List<CardModel> Hand = new();
        internal SoundNotes.Sounds Sounds = new();
    }

    private static readonly object Background = new();

    /// <summary><c>--cairn-check-makes-nothing</c> (a test switch): as if every effect were one this does not know, so that such a Back
    /// loads.</summary>
    private static readonly bool MakesNothing = CheckRun.TestLaunch && OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs()).Contains("--cairn-check-makes-nothing");

    // ---------------------------------------------------------------- noting

    public static Scene? Take()
    {
        if (NCombatRoom.Instance is not { } room || !GodotObject.IsInstanceValid(room)) return null;
        var scene = new Scene { Sounds = SoundNotes.Now() };
        foreach (var node in room.CreatureNodes)
        {
            if (!GodotObject.IsInstanceValid(node)) continue;
            var cr = node.Entity;
            foreach (object model in HoldersOf(cr))
                foreach (var f in NodeFields(model.GetType()))
                    scene.Holds.Add((model, f, f.GetValue(model) is Node held && GodotObject.IsInstanceValid(held) && !held.IsQueuedForDeletion() ? held : null));
            foreach (var f in Events)
                if (f.GetValue(cr) is Delegate d)
                    foreach (var h in d.GetInvocationList())
                        if (h.Target is MonsterModel) scene.Handlers.Add((cr, f, h));
            if (PowerNodes(node) is { } icons) scene.PowerOrder[cr] = icons.Select(i => ((object)i.Model, PulseOf(i)?.GetShaderParameter("pulse") ?? default)).ToList();
            if (Loops?.GetValue(node) is Dictionary<string, (string, float)> loops) scene.CreatureLoops[cr] = new(loops);
            var tree = scene.Trees[cr] = TreeOf(node.Visuals);
            scene.Boxes[cr] = new Box(node.Hitbox.Position, node.Hitbox.Size, node.IntentContainer.Position, tree.AtRest ? null : CreaturePose.BoundsAhead(node));
        }
        if (room.Background is { } background && GodotObject.IsInstanceValid(background)) scene.Trees[Background] = TreeOf(background);
        var heldNodes = new HashSet<Node>(scene.Holds.Where(h => h.Node != null).Select(h => h.Node!), ReferenceEqualityComparer.Instance);
        foreach (var part in scene.Trees.Values.SelectMany(t => t.Parts.Values)) part.Held = heldNodes.Contains(part.Node);
        scene.Hand = HandOrder().Select(h => h.CardNode!.Model!).ToList();
        return scene;
    }

    private static IEnumerable<object> HoldersOf(Creature cr) => (cr.Monster == null ? Array.Empty<object>() : new object[] { cr.Monster }).Concat(cr.Powers);

    private static Tree TreeOf(Node root)
    {
        var tree = new Tree();
        Walk(root, root, "", true, false, tree);
        return tree;
    }

    private static void Walk(Node root, Node n, string path, bool shown, bool animated, Tree tree)
    {
        var item = n as CanvasItem;
        shown &= item == null || item.Visible && item.Modulate.A >= 0.005f;
        var part = Of(root, n, shown, animated, ref tree.AtRest);
        tree.Parts[path] = part;
        if (part.Card != null) return;
        animated |= item != null && IsSprite(item);
        Dictionary<string, int>? used = null;
        int count = n.GetChildCount();
        for (int i = 0; i < count; i++)
        {
            var child = n.GetChild(i);
            if (!GodotObject.IsInstanceValid(child) || child.IsQueuedForDeletion() || Passing(child)) continue;
            string name = Added(child) ? child.GetType().Name + (child is NCard { Model: { } card } ? " " + card.Id.Entry : "") : child.Name.ToString();
            used ??= new Dictionary<string, int>(StringComparer.Ordinal);
            int k = used[name] = used.GetValueOrDefault(name) + 1;
            Walk(root, child, $"{path}/{name}{(k > 1 ? "#" + k : "")}", shown, animated, tree);
        }
    }

    /// <summary>What belongs to a scene is owned by its root.</summary>
    private static bool Added(Node n) => n.Owner == null;

    /// <summary>Not looked at: nodes without a scene or script of their own (an animation's own meshes), and the arrows stuck in
    /// a creature, which follow the cards (<see cref="FoolArrows"/>).</summary>
    private static bool Passing(Node n) => Added(n) && (n.GetType().Namespace == "Godot" && n.SceneFilePath.Length == 0 || FoolArrows.IsStuck(n));

    private static bool IsSprite(CanvasItem item) => item.GetClass() == "SpineSprite";

    private static Part Of(Node root, Node n, bool shown, bool animated, ref bool atRest)
    {
        var part = new Part { Node = n, Added = n != root && Added(n), Shown = shown };
        if (n is NCard card) { part.Card = card.Model; return part; }
        if (n is not NCreatureVisuals) part.Values = SimpleFields(n.GetType()).Select(f => (f, f.GetValue(n))).ToArray();
        if (n is not CanvasItem item) return part;
        part.Visible = item.Visible;
        part.Modulate = item.Modulate;
        part.Self = item.SelfModulate;
        // Where the animation moves a node, only the size of a bone the game's code sets is the game's own.
        bool own = root is NCreatureVisuals && !animated && n != root;
        if (item is Node2D n2)
        {
            if (own) (part.Place, part.Size) = (n2.Position, n2.Scale);
            else if (n != root && item.GetClass() == "SpineBoneNode" && item.Get("bone_mode").AsInt32() == 1) part.Size = n2.Scale;
        }
        else if (own && item is Control c) (part.Place, part.Size) = (c.Position, c.Scale);
        if (item is GpuParticles2D { OneShot: false } g) part.Particles = (g.Emitting, g.Amount);
        else if (item is CpuParticles2D { OneShot: false } p) part.Particles = (p.Emitting, p.Amount);
        if (IsSprite(item) && new MegaSprite(item).GetAnimationState() is { } anim)
        {
            part.Rests = new Track?[Tracks];
            for (int i = 0; i < Tracks; i++)
            {
                var names = anim.GetQueuedAnimationNames(i);
                if (names.Count == 0) continue;
                using var entry = anim.GetCurrent(i);
                bool loop = entry?.IsLoop() == true;
                if (shown && (names.Count > 1 || !loop && entry?.IsComplete() == false)) atRest = false;
                // Behind another animation the game queues only loops. An empty one is none.
                if (names[^1] != "<empty>") part.Rests[i] = new Track(names[^1], names.Count > 1 || loop);
            }
        }
        return part;
    }

    private static readonly Dictionary<Type, FieldInfo[]> Simple = new(), NodeHolding = new();

    private static IEnumerable<FieldInfo> FieldsOf(Type t)
    {
        for (var c = t; c != null && c != typeof(object) && c.Namespace != "Godot"; c = c.BaseType)
            foreach (var f in c.GetFields(Any | BindingFlags.DeclaredOnly)) yield return f;
    }

    /// <summary>The simple values the game's own scripts keep on a node (an arm is charging, a form is active).</summary>
    private static FieldInfo[] SimpleFields(Type t)
    {
        if (Simple.TryGetValue(t, out var fields)) return fields;
        bool games = t.Namespace?.StartsWith("MegaCrit.Sts2", StringComparison.Ordinal) == true;
        return Simple[t] = !games ? Array.Empty<FieldInfo>() : FieldsOf(t).Where(f => !f.IsInitOnly && (f.FieldType.IsPrimitive || f.FieldType.IsEnum
            || f.FieldType == typeof(string) || f.FieldType == typeof(Vector2) || f.FieldType == typeof(Color))).ToArray();
    }

    private static FieldInfo[] NodeFields(Type t) => NodeHolding.TryGetValue(t, out var f) ? f
        : NodeHolding[t] = FieldsOf(t).Where(x => typeof(Node).IsAssignableFrom(x.FieldType) && !x.IsInitOnly).ToArray();

    private static readonly FieldInfo[] Events = typeof(Creature).GetFields(Any).Where(f => typeof(Delegate).IsAssignableFrom(f.FieldType)).ToArray();

    private static readonly FieldInfo? Loops = typeof(NCreature).GetField("_sfxLoops", Any);
    private static readonly FieldInfo? Display = typeof(NCreature).GetField("_stateDisplay", Any);
    private static readonly FieldInfo? Reticle = typeof(NCreature).GetField("_selectionReticle", Any);
    private static readonly FieldInfo? Icons = typeof(NCreatureStateDisplay).GetField("_powerContainer", Any);
    private static readonly FieldInfo? IconNodes = typeof(NPowerContainer).GetField("_powerNodes", Any);
    private static readonly MethodInfo? PlaceIcons = typeof(NPowerContainer).GetMethod("UpdatePositions", Any);

    private static readonly MethodInfo? RedrawOverlay = typeof(NCard).GetMethod("ReloadOverlay", Any);

    private static List<NPower>? PowerNodes(NCreature node) =>
        Display?.GetValue(node) is { } display && Icons?.GetValue(display) is { } icons ? IconNodes?.GetValue(icons) as List<NPower> : null;

    private static List<NHandCardHolder> HandOrder() => NPlayerHand.Instance is { } hand
        ? hand.CardHolderContainer.GetChildren().OfType<NHandCardHolder>().Where(h => !h.IsQueuedForDeletion() && h.CardNode?.Model != null).ToList() : new();

    private static string NameOf(object owner) => owner is Creature c ? c.Monster?.Id.Entry ?? "the player's character" : "the background";

    private static Node? RootOf(NCombatRoom room, object owner)
    {
        Node? root = owner is Creature c ? room.GetCreatureNode(c)?.Visuals : room.Background;
        return root != null && GodotObject.IsInstanceValid(root) ? root : null;
    }

    // ---------------------------------------------------------------- putting back

    /// <summary>
    /// The scene as noted. <paramref name="fight"/>: the fight's notes in order, <paramref name="at"/> this one's place among
    /// them. Returns what could not be put back.
    /// </summary>
    public static List<string> Put(Scene was, IReadOnlyList<Scene?> fight, int at)
    {
        var wrong = new List<string>();
        if (NCombatRoom.Instance is not { } room) return wrong;
        var replaced = new Dictionary<Node, Node>(ReferenceEqualityComparer.Instance);
        var stale = StaleHolds(was);
        foreach (object owner in was.Trees.Keys)
        {
            if (RootOf(room, owner) is not { } root) continue;
            var creature = owner as Creature;
            var node = room.GetCreatureNode(creature);
            var noted = Settle(fight, at, owner);
            EndMoves(root, node);
            var live = TreeOf(root).Parts;
            foreach (var (path, part) in live)
                if (part.Added && (!noted.TryGetValue(path, out var w) || stale.Contains(part.Node) || w.Card != null && !ReferenceEquals(w.Card, part.Card))) TakeOff(part.Node);
            foreach (var (path, part) in noted)
            {
                if (!Lasts(part) || live.TryGetValue(path, out var there) && !there.Node.IsQueuedForDeletion()) continue;
                int slash = path.LastIndexOf('/');
                if (live.TryGetValue(path[..slash], out var parent) && Make(part, parent.Node, creature) is { } made) replaced[part.Node] = made;
                else wrong.Add($"{NameOf(owner)}: {path[(slash + 1)..]} is gone");
            }
            live = TreeOf(root).Parts;
            foreach (var (path, part) in noted)
                if (live.TryGetValue(path, out var l)) Wear(l, part, isRoot: path.Length == 0, isBody: node != null && ReferenceEquals(l.Node, node.Visuals.Body));
            if (node == null || creature == null) continue;
            // One that fell and stays in the fight cannot be pointed at and has no health bar; a node made again has both on v0.111.
            if (creature.IsDead && !creature.IsPlayer && creature.PetOwner == null)
            {
                node.Hitbox.MouseFilter = Control.MouseFilterEnum.Ignore;
                node.Hitbox.FocusMode = Control.FocusModeEnum.None;
                (Display?.GetValue(node) as NCreatureStateDisplay)?.HideImmediately();
            }
            // Osty's follow its size, which follows its health (EnemyNodes).
            if (creature.Monster is not Osty && was.Boxes.GetValueOrDefault(creature) is Box box) PutBox(node, box);
            if (was.PowerOrder.TryGetValue(creature, out var order)) PutIcons(node, order);
        }
        foreach (var (holder, field, held) in was.Holds)
        {
            var now = held == null ? null : replaced.GetValueOrDefault(held, held);
            field.SetValue(holder, now != null && GodotObject.IsInstanceValid(now) && !now.IsQueuedForDeletion() ? now : null);
        }
        PutHandlers(was);
        PutHand(was);
        PutSounds(was, room);
        return wrong;
    }

    /// <summary>Added for good; any other node the game added is an effect passing by.</summary>
    private static bool Lasts(Part part) => part.Added && (part.Held || part.Card != null);

    /// <summary>Nodes a model held at the note and no longer does, though they can still be there: on their way out (a sleeper's
    /// last breath), so one is made anew.</summary>
    private static HashSet<Node> StaleHolds(Scene was)
    {
        var stale = new HashSet<Node>(ReferenceEqualityComparer.Instance);
        foreach (var (holder, field, held) in was.Holds)
            if (held != null && !ReferenceEquals(field.GetValue(holder), held)) stale.Add(held);
        return stale;
    }

    /// <summary>The noted parts, each value that was only passing replaced by the one the nearest note at rest has.</summary>
    private static Dictionary<string, Part> Settle(IReadOnlyList<Scene?> fight, int at, object owner)
    {
        var was = fight[at]!.Trees[owner];
        if (was.AtRest) return was.Parts;
        // The nearest first, the later of two as near: what a move does is there after it.
        var rests = Enumerable.Range(0, fight.Count).Where(i => i != at).OrderBy(i => Math.Abs(i - at)).ThenByDescending(i => i)
            .Select(i => fight[i]?.Trees.GetValueOrDefault(owner)).Where(t => t is { AtRest: true }).Select(t => t!.Parts).ToList();
        if (rests.Count == 0) return was.Parts;
        var settled = new Dictionary<string, Part>(StringComparer.Ordinal);
        foreach (var (path, part) in was.Parts)
        {
            var others = rests.Select(r => r.GetValueOrDefault(path)).Where(p => p != null).Select(p => p!).ToList();
            if (others.Count == 0) { settled[path] = part; continue; }
            T Of<T>(Func<Part, T> value) => others.Any(o => EqualityComparer<T>.Default.Equals(value(o), value(part))) ? value(part) : value(others[0]);
            settled[path] = new Part
            {
                Node = part.Node, Added = part.Added, Shown = part.Shown, Held = part.Held, Card = part.Card,
                Modulate = part.Modulate, Self = part.Self, Place = part.Place, Size = part.Size,
                Visible = Of(p => p.Visible), Particles = Of(p => p.Particles),
                // Of the background, one with nothing behind it is held for good (a dead arm).
                Rests = owner is not Creature ? part.Rests : part.Rests?.Select((r, i) => others.Any(o => o.Rests?[i] == r) ? r : others[0].Rests?[i]).ToArray(),
                Values = part.Values.Select((v, i) => i >= others[0].Values.Length || others.Any(o => i < o.Values.Length && Equals(o.Values[i].Value, v.Value)) ? v : others[0].Values[i]).ToArray(),
            };
        }
        return settled;
    }

    /// <summary>A move still playing belongs to what the Back undid: each animation goes to what it comes to rest in, or its
    /// later events would go on changing the creature.</summary>
    private static void EndMoves(Node root, NCreature? creature)
    {
        if (creature != null) CreaturePose.Rest(creature);
        foreach (var item in UiDriver.FindAll<Node2D>(root))
        {
            if (!IsSprite(item) || creature != null && ReferenceEquals(item, creature.Visuals.Body) || new MegaSprite(item).GetAnimationState() is not { } anim) continue;
            for (int i = 0; i < Tracks; i++) EndMove(anim, i);
        }
    }

    internal static void EndMove(MegaAnimationState anim, int track)
    {
        var names = anim.GetQueuedAnimationNames(track);
        if (names.Count == 0) return;
        if (names.Count > 1)
        {
            if (names[^1] == "<empty>") Clear(anim, track);
            else Play(anim, track, new Track(names[^1], true));
            return;
        }
        using var entry = anim.GetCurrent(track);
        if (entry != null && !entry.IsLoop() && !entry.IsComplete()) entry.SetTrackTime(entry.GetAnimationEnd());
    }

    private static void Clear(MegaAnimationState anim, int track) => anim.BoundObject.Call("set_empty_animation", track, 0f);

    private static void Play(MegaAnimationState anim, int track, Track to)
    {
        anim.SetAnimation(to.Name, to.Loop, track);
        using var entry = anim.GetCurrent(track);
        entry?.SetMixDuration(0);
        if (!to.Loop) entry?.SetTrackTime(entry.GetAnimationEnd());
    }

    /// <summary><paramref name="isRoot"/>: shakes and flights move the creature's own visuals, whose size others set.
    /// <paramref name="isBody"/>: its animations are the creature's pose (<see cref="CreaturePose"/>).</summary>
    private static void Wear(Part live, Part was, bool isRoot, bool isBody)
    {
        if (live.Card != null) return;
        if (live.Node is CanvasItem item)
        {
            if (!isBody && was.Rests != null && live.Rests != null && new MegaSprite(item).GetAnimationState() is { } anim)
                for (int i = 0; i < Tracks; i++)
                {
                    if (was.Rests[i]?.Name == live.Rests[i]?.Name) continue;
                    if (was.Rests[i] is { } rest) Play(anim, i, rest);
                    else Clear(anim, i);
                }
            // Starting an animation can itself change what follows, so the rest comes after it.
            if (item.Visible != was.Visible) item.Visible = was.Visible;
            if (item.Modulate != was.Modulate) item.Modulate = was.Modulate;
            if (item.SelfModulate != was.Self) item.SelfModulate = was.Self;
            if (!isRoot) PutPlace(item, was);
            if (was.Particles is { } p && live.Particles != null) Flow(item, p.On, p.Amount);
        }
        foreach (var (field, value) in was.Values)
            if (field.DeclaringType!.IsInstanceOfType(live.Node)) field.SetValue(live.Node, value);
    }

    private static void PutPlace(CanvasItem item, Part was)
    {
        if (item is Node2D n)
        {
            if (was.Place is { } place && n.Position != place) n.Position = place;
            if (was.Size is { } size && n.Scale != size) n.Scale = size;
        }
        else if (item is Control c)
        {
            if (was.Place is { } place && c.Position != place) c.Position = place;
            if (was.Size is { } size && c.Scale != size) c.Scale = size;
        }
    }

    private static void Flow(CanvasItem item, bool on, int amount)
    {
        if (item is GpuParticles2D g)
        {
            if (g.Amount != amount) g.Amount = amount;
            if (g.Emitting != on) g.Emitting = on;
        }
        else if (item is CpuParticles2D c)
        {
            if (c.Amount != amount) c.Amount = amount;
            if (c.Emitting != on) c.Emitting = on;
        }
    }

    private static void TakeOff(Node node)
    {
        if (node is CanvasItem item) item.Visible = false;
        node.QueueFreeSafely();
    }

    /// <summary>
    /// A node the game added and took away since, made again as the game makes it; null when this does not know how, and the Back
    /// loads. Each one known here only makes such a Back quicker.
    /// </summary>
    private static Node? Make(Part was, Node parent, Creature? creature)
    {
        if (MakesNothing) return null;
        if (was.Card is { } card)
        {
            if (NCard.Create(card) is not { } shown) return null;
            parent.AddChildSafely(shown);
            shown.Position += shown.Size * 0.5f;
            shown.UpdateVisuals(PileType.Deck, CardPreviewMode.Normal);
            return shown;
        }
        if (was.Node is NSleepingVfx)
        {
            if (parent is not Node2D place || NSleepingVfx.Create(place.GlobalPosition) is not { } breath) return null;
            parent.AddChildSafely(breath);
            breath.Position = Vector2.Zero;
            return breath;
        }
        // An effect that puts itself on its creature.
        return creature != null && was.Node.GetType().GetMethod("Create", BindingFlags.Static | BindingFlags.Public, new[] { typeof(Creature) }) is { } create
            && create.Invoke(null, new object[] { creature }) is Node self && ReferenceEquals(self.GetParent(), parent) ? self : null;
    }

    /// <summary>Where the creature can be pointed at, and its intent above it: some stand up or fly.</summary>
    private static void PutBox(NCreature node, Box was)
    {
        if (was.Ahead != null && node.Visuals.GetNodeOrNull<Control>(was.Ahead) != null && UpdateBounds != null)
        {
            UpdateBounds.Invoke(node, new object[] { was.Ahead });
            return;
        }
        if (node.Hitbox.Position.DistanceTo(was.Place) < 0.5f && node.Hitbox.Size.DistanceTo(was.Size) < 0.5f && node.IntentContainer.Position.DistanceTo(was.Intents) < 0.5f) return;
        node.Hitbox.Size = was.Size;
        node.Hitbox.Position = was.Place;
        if (Reticle?.GetValue(node) is Control reticle)
        {
            reticle.Size = was.Size;
            reticle.Position = was.Place;
            reticle.PivotOffset = was.Size * 0.5f;
        }
        node.IntentContainer.Position = was.Intents;
        (Display?.GetValue(node) as NCreatureStateDisplay)?.SetCreatureBounds(node.Hitbox);
    }

    private static readonly MethodInfo? UpdateBounds = typeof(NCreature).GetMethod("UpdateBounds", Any, new[] { typeof(string) });
    private static readonly FieldInfo? IconOf = typeof(NPower).GetField("_icon", Any);

    private static ShaderMaterial? PulseOf(NPower icon) => (IconOf?.GetValue(icon) as CanvasItem)?.Material as ShaderMaterial;

    /// <summary>In the noted order, each pulsing or not as it was.</summary>
    private static void PutIcons(NCreature node, List<(object Power, Variant Pulse)> order)
    {
        if (PowerNodes(node) is not { } icons) return;
        int Rank(NPower icon) { int i = order.FindIndex(o => ReferenceEquals(o.Power, icon.Model)); return i < 0 ? int.MaxValue : i; }
        foreach (var icon in icons)
            if (Rank(icon) is var at && at < order.Count && PulseOf(icon) is { } material) material.SetShaderParameter("pulse", order[at].Pulse);
        var sorted = icons.OrderBy(Rank).ToList();
        if (sorted.SequenceEqual(icons)) return;
        icons.Clear();
        icons.AddRange(sorted);
        foreach (var icon in sorted) icon.GetParent()?.MoveChild(icon, -1);
        PlaceIcons?.Invoke(icons[0].Container, null);
    }

    /// <summary>A monster listens to its creature, and stops for good at some point (its death).</summary>
    private static void PutHandlers(Scene was)
    {
        foreach (var cr in was.Trees.Keys.OfType<Creature>())
            foreach (var f in Events)
            {
                var wanted = was.Handlers.Where(h => ReferenceEquals(h.Creature, cr) && h.Event == f).Select(h => h.Handler).ToList();
                var now = (f.GetValue(cr) as Delegate)?.GetInvocationList() ?? Array.Empty<Delegate>();
                var mine = now.Where(h => h.Target is MonsterModel).ToList();
                if (mine.Count == wanted.Count && mine.All(wanted.Contains)) continue;
                f.SetValue(cr, Delegate.Combine(now.Where(h => h.Target is not MonsterModel).Concat(wanted).ToArray()));
            }
    }

    private static void PutHand(Scene was)
    {
        if (NPlayerHand.Instance is not { } hand) return;
        var now = HandOrder();
        // What lies over a card (bound, ringing) follows an event a write-back does not raise.
        foreach (var h in now) RedrawOverlay?.Invoke(h.CardNode, null);
        int Rank(NHandCardHolder h) => was.Hand.FindIndex(c => ReferenceEquals(c, h.CardNode!.Model));
        var sorted = now.OrderBy(Rank).ToList();
        if (now.Count == was.Hand.Count && now.All(h => Rank(h) >= 0) && !sorted.SequenceEqual(now))
        {
            foreach (var holder in sorted) hand.CardHolderContainer.MoveChild(holder, -1);
            hand.ForceRefreshCardIndices();
        }
        DrawGlows();
    }

    /// <summary>A card's glow in the hand (playable, or its condition met) is drawn only as the card is told to.</summary>
    internal static void DrawGlows()
    {
        foreach (var holder in HandOrder()) holder.UpdateCard();
    }

    private static void PutSounds(Scene was, NCombatRoom room)
    {
        foreach (var (label, value) in SoundNotes.MusicToPut(was.Sounds)) NRunMusicController.Instance?.UpdateMusicParameter(label, value);
        foreach (var node in room.CreatureNodes)
            if (Loops?.GetValue(node) is Dictionary<string, (string, float)> loops)
                foreach (string path in loops.Keys.ToList())
                    if (was.CreatureLoops.GetValueOrDefault(node.Entity)?.ContainsKey(path) != true) node.StopSfxLoop(path);
        // A setting given since cannot be taken back: such a loop starts again.
        foreach (var (path, (settings, _)) in SoundNotes.Now().Loops)
            if (!was.Sounds.Loops.TryGetValue(path, out var then) || settings.Keys.Except(then.Settings.Keys).Any()) SfxCmd.StopLoop(path);
        foreach (var (cr, loops) in was.CreatureLoops)
            foreach (var (path, (param, stop)) in loops)
            {
                if (room.GetCreatureNode(cr) is not { } node || Loops?.GetValue(node) is not Dictionary<string, (string, float)> has) continue;
                // The game can stop a loop without telling the creature it is of.
                has.TryAdd(path, (param, stop));
            }
        foreach (var (path, (settings, usesLoop)) in was.Sounds.Loops)
        {
            bool sounds = SoundNotes.Now().Loops.TryGetValue(path, out var now);
            if (!sounds) NAudioManager.Instance?.PlayLoop(path, usesLoop);
            foreach (var (param, value) in settings)
                if (!sounds || !now.Settings.TryGetValue(param, out float has) || has != value) NAudioManager.Instance?.SetParam(path, param, value);
        }
    }

    // ---------------------------------------------------------------- comparing

    /// <summary>What is not as noted, right after <see cref="Put"/> or a few frames later.</summary>
    public static List<string> Differences(Scene was, IReadOnlyList<Scene?> fight, int at)
    {
        var found = new List<string>();
        if (NCombatRoom.Instance is not { } room) return found;
        foreach (object owner in was.Trees.Keys)
        {
            if (RootOf(room, owner) is not { } root) continue;
            string who = NameOf(owner);
            var noted = Settle(fight, at, owner);
            var live = TreeOf(root).Parts;
            foreach (var (path, l) in live)
                if (l.Added && l.Shown && !noted.ContainsKey(path)) found.Add($"{who}: {path} is left over");
            foreach (var (path, w) in noted)
            {
                if (!live.TryGetValue(path, out var l))
                {
                    if (Lasts(w)) found.Add($"{who}: {path} is gone");
                    continue;
                }
                // Noted in the middle of a move, what an animation switches is not known for sure.
                if (!w.Shown && !l.Shown || !was.Trees[owner].AtRest) continue;
                void Is<T>(string what, T now, T then) { if (!EqualityComparer<T>.Default.Equals(now, then)) found.Add($"{who}: {path} {what} is {now}, was {then}"); }
                Is("shown", l.Visible, w.Visible);
                if (!Near(l.Modulate, w.Modulate) || !Near(l.Self, w.Self)) Is("colour", (l.Modulate, l.Self), (w.Modulate, w.Self));
                if (path.Length > 0 && l.Size is { } a && w.Size is { } b && a.DistanceTo(b) > 0.01f) Is("size", a, b);
                if (l.Particles?.On == true || w.Particles?.On == true) Is("particles", l.Particles, w.Particles);
                if (l.Rests != null && w.Rests != null)
                    for (int i = 0; i < Tracks; i++) Is($"animation {i}", l.Rests[i]?.Name, w.Rests[i]?.Name);
            }
            if (owner is Creature cr && cr.Monster is not Osty && room.GetCreatureNode(cr) is { } node && was.Boxes.GetValueOrDefault(cr) is Box { Ahead: null } box
                && (node.Hitbox.Size.DistanceTo(box.Size) > 1f || node.Hitbox.Position.DistanceTo(box.Place) > 1f || node.IntentContainer.Position.DistanceTo(box.Intents) > 1f))
                found.Add($"{who}: is pointed at {node.Hitbox.Position} {node.Hitbox.Size} with its intent at {node.IntentContainer.Position}, was {box.Place} {box.Size}, {box.Intents}");
        }
        foreach (var (holder, field, held) in was.Holds)
            if (held != null != (field.GetValue(holder) is Node n && GodotObject.IsInstanceValid(n))) found.Add($"{holder.GetType().Name}.{field.Name} is {(held != null ? "gone" : "still there")}");
        found.AddRange(SoundNotes.Differences(was.Sounds));
        return found;
    }

    private static bool Near(Color a, Color b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) + Math.Abs(a.A - b.A) < 0.02f;
}
