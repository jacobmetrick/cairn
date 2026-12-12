using MegaCrit.Sts2.Core.Multiplayer.Serialization;

namespace CairnRecorder;

/// <summary>
/// The optional round-trip check (<c>check_round_trip</c>): the game's bytes an Action (its net action) or a Choice
/// (its <c>NetPlayerChoiceResult</c>) holds are read back with the game's <c>PacketReader</c> into a new instance of
/// their type and written again; the bytes must be the same. A type that fails gets one Fault record (the session goes
/// on recording) and a log line.
/// </summary>
internal sealed class RoundTrip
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
