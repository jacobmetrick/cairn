using System.Collections;
using System.Reflection;
using MegaCrit.Sts2.Core.Animation;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace CairnPlayback;

/// <summary>
/// How a creature holds itself between its moves (0.50.14). A move can leave its creature in another standing animation: the
/// animator's own state (asleep or awake, burrowed or not), and animations on the tracks above it (Vantom's tail, raised further
/// each turn until it strikes). The game changes them as moves are played and never looks back, so after a Back to turn 2 Vantom
/// still held its tail as on turn 3. The fight copy notes both, as what they come to rest in, and a Back puts them back.
/// </summary>
internal static class CreaturePose
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly FieldInfo? AnimatorOf = typeof(NCreature).GetField("_spineAnimator", Any);
    private static readonly FieldInfo? Current = typeof(CreatureAnimator).GetField("_currentState", Any);
    private static readonly FieldInfo? AnyState = typeof(CreatureAnimator).GetField("_anyState", Any);
    private static readonly MethodInfo? SetNext = typeof(CreatureAnimator).GetMethod("SetNextState", Any);
    private static readonly FieldInfo? Nexts = typeof(AnimState).GetField("_nextStates", Any);
    private static readonly FieldInfo? Branches = typeof(AnimState).GetField("_triggerBranchedStates", Any);

    /// <summary>The tracks above the animator's own. The game uses the first only.</summary>
    private const int Tracks = 3;

    /// <summary><see cref="State"/>: the animator's resting state. <see cref="Over"/>: what each higher track comes to rest in,
    /// null for an empty one.</summary>
    public sealed record Pose(CreatureAnimator? Animator, AnimState? State, (string Name, bool Loop)?[] Over)
    {
        public override string ToString() => string.Join("+", new[] { State?.Id ?? "-" }.Concat(Over.Where(o => o != null).Select(o => o!.Value.Name)));
    }

    /// <summary>Null for a creature without a skeleton.</summary>
    public static Pose? Of(NCreature node)
    {
        if (!node.HasSpineAnimation || node.SpineAnimation.GetAnimationState() is not { } anim) return null;
        var over = new (string, bool)?[Tracks];
        for (int i = 0; i < Tracks; i++)
        {
            var names = anim.GetQueuedAnimationNames(i + 1);
            if (names.Count == 0) continue;
            // Behind another animation the game queues only loops; one alone can be held at its end.
            using var entry = anim.GetCurrent(i + 1);
            over[i] = (names[^1], names.Count > 1 || entry?.IsLoop() == true);
        }
        var animator = AnimatorOf?.GetValue(node) as CreatureAnimator;
        return new Pose(animator, Resting(animator), over);
    }

    /// <summary>Where the animator's current state leads by itself.</summary>
    private static AnimState? Resting(CreatureAnimator? animator)
    {
        var state = animator == null ? null : Current?.GetValue(animator) as AnimState;
        var seen = new HashSet<AnimState>(ReferenceEqualityComparer.Instance);
        while (state != null && seen.Add(state) && state.GetNextState() is { } next) state = next;
        return state;
    }

    public static bool Same(Pose? a, Pose? b) => a?.ToString() == b?.ToString();

    /// <summary>Where the creature can be pointed at once the move still playing has ended, as the game names it; null when that stays as it is.</summary>
    public static string? BoundsAhead(NCreature node)
    {
        var state = AnimatorOf?.GetValue(node) is CreatureAnimator animator ? Current?.GetValue(animator) as AnimState : null;
        string? bounds = null;
        var seen = new HashSet<AnimState>(ReferenceEqualityComparer.Instance);
        for (; state != null && seen.Add(state); state = state.GetNextState()) bounds = state.BoundsContainer ?? bounds;
        return bounds;
    }

    /// <summary>A move still playing is ended: each animation goes to what it comes to rest in.</summary>
    public static void Rest(NCreature node)
    {
        if (!node.HasSpineAnimation || node.SpineAnimation.GetAnimationState() is not { } anim) return;
        if (AnimatorOf?.GetValue(node) is CreatureAnimator animator && Current?.GetValue(animator) is AnimState now && Resting(animator) is { } rest)
        {
            if (!ReferenceEquals(now, rest)) SetNext?.Invoke(animator, new object[] { rest });
            else if (!rest.IsLooping) LastingLook.EndMove(anim, 0);
        }
        for (int i = 1; i <= Tracks; i++) LastingLook.EndMove(anim, i);
    }

    public static void Put(NCreature node, Pose? was)
    {
        if (was == null || Of(node) is not { } now || Same(was, now)) return;
        if (was.State != null && was.State.Id != now.State?.Id && AnimatorOf?.GetValue(node) is CreatureAnimator animator && (ReferenceEquals(animator, was.Animator) ? was.State : Find(animator, was.State)) is { } state)
            SetNext?.Invoke(animator, new object[] { state });
        if (node.SpineAnimation.GetAnimationState() is not { } anim) return;
        for (int i = 0; i < Tracks; i++)
        {
            if (was.Over[i]?.Name == now.Over[i]?.Name) continue;
            if (was.Over[i] is { } over)
            {
                anim.SetAnimation(over.Name, over.Loop, i + 1);
                using var entry = anim.GetCurrent(i + 1);
                entry?.SetMixDuration(0);
            }
            else anim.BoundObject.Call("set_empty_animation", i + 1, 0f);
        }
    }

    /// <summary>The state's like in the animator of a node made again. Only for one: nothing leads back to some states (a
    /// Slumbering Beetle's sleep once it woke).</summary>
    private static AnimState? Find(CreatureAnimator animator, AnimState wanted)
    {
        var seen = new HashSet<AnimState>(ReferenceEqualityComparer.Instance);
        var open = new Stack<AnimState?>();
        open.Push(Current?.GetValue(animator) as AnimState);
        open.Push(AnyState?.GetValue(animator) as AnimState);
        AnimState? like = null;
        while (open.TryPop(out var s))
        {
            if (s == null || !seen.Add(s)) continue;
            if (s.Id == wanted.Id) like ??= s;
            open.Push(s.NextState);
            foreach (var b in Nexts?.GetValue(s) as IEnumerable ?? Array.Empty<object>()) open.Push(StateOf(b));
            if (Branches?.GetValue(s) is IDictionary byTrigger)
                foreach (IEnumerable list in byTrigger.Values)
                    foreach (var b in list) open.Push(StateOf(b));
        }
        return like;
    }

    private static AnimState? StateOf(object branch) => branch.GetType().GetField("state", Any)?.GetValue(branch) as AnimState;
}
