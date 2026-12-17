using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Runs;

namespace CairnRecorder;

/// <summary>
/// <c>RunManager.Launch</c> releases the messages the lobby buffered while the run loaded, then raises
/// <c>RunStarted</c>, which starts the recording. Mods' messages released in between are held for the new session and
/// written right after its start records (E1 key 8). Ported from cairn-old-spgn's <c>LaunchPatch</c>.
/// </summary>
[HarmonyPatch(typeof(RunManager), nameof(RunManager.Launch))]
internal static class LaunchPatch
{
    [ThreadStatic] internal static int Launching;

    private static void Prefix()
    {
        Launching++;
        RecordingSession.ClearHeldBeforeRun();
    }

    private static void Finalizer()
    {
        if (Launching > 0) Launching--;
        RecordingSession.ClearHeldBeforeRun();
    }
}

internal sealed partial class RecordingSession
{
    private sealed record HeldMessage(ulong Sender, string TypeName, byte[] Payload, int TypeId, string Mod, Type Type);
    private static readonly List<HeldMessage> HeldBeforeRun = new();

    /// <summary>A mod's message the bus released inside <c>RunManager.Launch</c>: serialized now, written by the next session.</summary>
    public static void HoldBeforeRun(INetMessage message, ulong senderId)
    {
        var type = message.GetType();
        var writer = new PacketWriter();
        message.Serialize(writer);
        var payload = writer.Buffer.AsSpan(0, writer.BytePosition).ToArray();
        lock (HeldBeforeRun) HeldBeforeRun.Add(new HeldMessage(senderId, type.Name, payload, message.ToId(), ModNetMessages.OwnerOf(type), type));
    }

    public static void ClearHeldBeforeRun()
    {
        lock (HeldBeforeRun) HeldBeforeRun.Clear();
    }

    /// <summary>Writes the held messages (E1 key 8) after the session's start records.</summary>
    private void WriteHeldBeforeRun()
    {
        List<HeldMessage> held;
        lock (HeldBeforeRun) { held = HeldBeforeRun.ToList(); HeldBeforeRun.Clear(); }
        foreach (var m in held)
            Guarded("mod net message", () => { var (payload, leftOut) = ModPayload(m.Type, m.Payload); Emit(Records.MakeNetMessage(m.Sender, m.TypeName, payload, m.TypeId, deferred: false,
                mod: m.Mod, beforeRun: true, leftOut: leftOut)); });
    }
}
