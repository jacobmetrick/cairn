using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;

namespace CairnRecorder;

/// <summary>
/// Raw inputs (format spec 5.7, design 6): the local player's out-of-combat inputs the game sends as messages, captured
/// where the game's synchronizers hand them to the network service. A transpiler on the synchronizers' methods (their
/// async state machines included) that send one of <see cref="Records.RawInputMessageTypes"/> turns each such
/// <c>INetGameService.SendMessage&lt;T&gt;(T)</c> call into <see cref="Send{T}"/>, which records the message and then
/// sends it as before. Not a patch on <c>SendMessage&lt;T&gt;</c> itself: the message classes share one compiled
/// generic body, and Harmony's replacement of it casts every call to the one instantiation it was made from (tried in
/// 1.5.0's first build: <c>InvalidCastException</c> on every other message, and the reward screens never opened).
/// </summary>
[HarmonyPatch]
internal static class RawInputPatch
{
    /// <summary>Whether the patch is on: capability 6 is promised only then.</summary>
    public static bool Active { get; private set; }

    /// <summary>The game's synchronizers that send the local player's input messages (design 6's table).</summary>
    private static readonly Type[] Hosts =
    {
        typeof(RewardsSetSynchronizer), typeof(MerchantSynchronizer), typeof(RewardSynchronizer), typeof(EventSynchronizer),
        typeof(RestSiteSynchronizer), typeof(OneOffSynchronizer),
    };

    private static readonly MethodInfo SendHook = AccessTools.Method(typeof(RawInputPatch), nameof(Send));

    private static List<MethodBase>? _targets;

    /// <summary>The input message type a call sends, or null when it is not such a call.</summary>
    private static Type? SentType(object? operand) =>
        operand is MethodInfo { Name: nameof(INetGameService.SendMessage), IsGenericMethod: true } m
        && typeof(INetGameService).IsAssignableFrom(m.DeclaringType) && m.GetParameters().Length == 1
        && m.GetGenericArguments()[0] is var t && Records.RawInputMessageTypes.Contains(t.Name) && t.Assembly == typeof(INetMessage).Assembly
            ? t
            : null;

    private static List<MethodBase> Targets()
    {
        if (_targets != null) return _targets;
        var candidates = new List<MethodBase>();
        foreach (var host in Hosts)
        {
            candidates.AddRange(AccessTools.GetDeclaredMethods(host).Where(m => !m.IsAbstract && !m.IsGenericMethodDefinition));
            foreach (var nested in host.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public))
                if (typeof(IAsyncStateMachine).IsAssignableFrom(nested) && AccessTools.DeclaredMethod(nested, nameof(IAsyncStateMachine.MoveNext)) is { } moveNext)
                    candidates.Add(moveNext);
        }
        _targets = new List<MethodBase>();
        foreach (var method in candidates)
        {
            try
            {
                if (PatchProcessor.ReadMethodBody(method).Any(op => SentType(op.Value) != null)) _targets.Add(method);
            }
            catch (Exception ex)
            {
                ModEntry.LogError($"Raw inputs: could not read {method.DeclaringType?.Name}.{method.Name} ({ex.Message}).");
            }
        }
        return _targets;
    }

    private static bool Prepare()
    {
        var found = typeof(INetMessage).Assembly.GetTypes().Where(t => Records.RawInputMessageTypes.Contains(t.Name)).Select(t => t.Name).ToHashSet();
        var missing = Records.RawInputMessageTypes.Where(n => !found.Contains(n)).ToList();
        if (missing.Count > 0)
            ModEntry.LogError($"Raw inputs: the game has no {string.Join(", ", missing)}; those inputs have no RawInput record.");
        Active = Targets().Count > 0;
        if (!Active) ModEntry.LogError("Raw inputs: no synchronizer sends an input message this recorder knows; raw inputs are not recorded.");
        return Active;
    }

    private static IEnumerable<MethodBase> TargetMethods() => Targets();

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        foreach (var ins in instructions)
        {
            if ((ins.opcode == OpCodes.Callvirt || ins.opcode == OpCodes.Call) && SentType(ins.operand) is { } type)
            {
                // Same stack (service, message), same labels and blocks: only the callee changes.
                ins.opcode = OpCodes.Call;
                ins.operand = SendHook.MakeGenericMethod(type);
            }
            yield return ins;
        }
    }

    /// <summary>What a rewritten call runs: the RawInput record first, then the game's own send.</summary>
    private static void Send<T>(INetGameService service, T message) where T : INetMessage
    {
        RecordingSession.Current?.RecordRawInput(message);
        service.SendMessage(message);
    }
}

/// <summary>
/// The optional round-trip check (<c>check_raw_inputs</c>): each raw form (an Action's net action, a Choice's
/// <c>NetPlayerChoiceResult</c>, a RawInput's message) is read back with the game's <c>PacketReader</c> into a new
/// instance of its type and written again; the bytes must be the same. A type that fails gets one Fault record (the
/// session goes on recording) and a log line.
/// </summary>
internal sealed class RawRoundTrip
{
    private readonly PacketWriter _writer = new();
    private readonly PacketReader _reader = new();
    private readonly HashSet<string> _failedTypes = new(StringComparer.Ordinal);

    public int Checked { get; private set; }
    public int Failed { get; private set; }

    /// <summary>Null when the bytes round-trip; otherwise why not.</summary>
    public string? Check(Type type, byte[] bytes)
    {
        Checked++;
        string? why;
        try
        {
            if (Activator.CreateInstance(type) is not IPacketSerializable copy) why = "not packet-serializable";
            else
            {
                _reader.Reset(bytes);
                copy.Deserialize(_reader);
                _writer.Reset();
                copy.Serialize(_writer);
                var again = _writer.Buffer.AsSpan(0, _writer.BytePosition);
                why = again.SequenceEqual(bytes) ? null : $"{bytes.Length} bytes written, {again.Length} after reading back, not the same";
            }
        }
        catch (Exception ex)
        {
            why = $"{ex.GetType().Name}: {ex.Message}";
        }
        if (why == null) return null;
        Failed++;
        return _failedTypes.Add(type.Name) ? why : null;
    }
}
