#nullable disable
using System;
using System.Collections.Generic;
using System.Security.Cryptography;

namespace Cairn.Tape
{
    /// <summary>Header key 121's map (format spec 5.11, registry 1.2): where a branched tape came from.</summary>
    public sealed class BranchInfo
    {
        public const ulong HeaderKey = 121;

        /// <summary>1: the source tape's file name.</summary>
        public string SourceName = "";
        /// <summary>2: SHA-256 of the source's records' bytes in record order (index key 5's definition).</summary>
        public byte[] SourceHash;
        /// <summary>3: records copied; from this record number on, the live play.</summary>
        public long Copied;
        /// <summary>4: the source's record count when it was branched.</summary>
        public long SourceRecords;
        /// <summary>5: why the replay handed the run over.</summary>
        public string Reason = "";
        /// <summary>6: when, Unix seconds.</summary>
        public long Unix;
        /// <summary>7: the recorder that wrote the branch, <c>[name, version]</c>, or null.</summary>
        public string RecorderName, RecorderVersion;

        public CborValue ToCbor()
        {
            var m = CborValue.NewMap().Set(1, SourceName);
            if (SourceHash != null) m.Set(2, CborValue.Bin(SourceHash));
            m.Set(3, (ulong)Math.Max(0, Copied)).Set(4, (ulong)Math.Max(0, SourceRecords)).Set(5, Reason ?? "").Set(6, (ulong)Math.Max(0, Unix));
            if (RecorderName != null) m.Set(7, CborValue.Arr(CborValue.Str(RecorderName), CborValue.Str(RecorderVersion ?? "")));
            return m;
        }

        /// <summary>The header's key 121, or null when the tape is not a branch.</summary>
        public static BranchInfo Of(CborValue header)
        {
            var v = header?.Get(HeaderKey);
            if (v == null || !v.IsMap) return null;
            var r = v.Get(7);
            return new BranchInfo
            {
                SourceName = v.GetText(1) ?? "",
                SourceHash = v.Get(2) is CborValue h && h.Type == CborType.Bytes ? h.Bytes : null,
                Copied = v.GetInt(3) ?? 0,
                SourceRecords = v.GetInt(4) ?? 0,
                Reason = v.GetText(5) ?? "",
                Unix = v.GetInt(6) ?? 0,
                RecorderName = r != null && r.IsArray && r.Items.Count > 0 ? r.Items[0].Text : null,
                RecorderVersion = r != null && r.IsArray && r.Items.Count > 1 ? r.Items[1].Text : null,
            };
        }
    }

    /// <summary>The start of a branched tape: its header and the source's records to copy, in order.</summary>
    public sealed class BranchStart
    {
        public CborValue Header;
        public List<byte[]> Records = new List<byte[]>();
        public BranchInfo Info;
        /// <summary>The actions the source has after the copy end and before its next Session, as (game action ID, type name).</summary>
        public List<(ulong Id, string Type)> ActionsAfter = new List<(ulong, string)>();

        /// <summary>
        /// Those whose ID the game had given out already at the hand-off (<paramref name="nextActionId"/>: the next one it gives):
        /// cards clicked behind one that waits for a choice and keeps them (Headbutt). The player took over before they ran, so
        /// no copied record says where their IDs went; the branch notes them as cancelled (format spec 5.11).
        /// </summary>
        public List<(ulong Id, string Type)> LeftBehind(ulong nextActionId) => ActionsAfter.FindAll(a => a.Id < nextActionId);
    }

    /// <summary>
    /// Builds the start of a branched tape (format spec 5.11) from the tape a replay handed over: the source's header with
    /// key 121 set, and its records 0 to <c>copyEnd - 1</c> byte for byte, so record numbers (Session key 43, Boundary key
    /// 41) keep their meaning. Game-free; the source is only read.
    /// </summary>
    public static class TapeBranch
    {
        public static BranchStart Build(byte[] sourceFile, byte[] sourceTail, string sourceName, long copyEnd, string reason, long unix,
            string recorderName = null, string recorderVersion = null)
        {
            var tape = TapeReader.Read(sourceFile ?? throw new ArgumentNullException(nameof(sourceFile)), sourceTail);
            if (tape.Header == null || !tape.Header.IsMap) throw new TapeFormatException("the source has no header");
            long end = Math.Max(0, Math.Min(copyEnd, tape.Records.Count));
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var start = new BranchStart();
            bool sameSession = true; // a Session can restart the action IDs
            foreach (var r in tape.Records)
            {
                sha.AppendData(r.Bytes);
                if (r.Number < end) { start.Records.Add(r.Bytes); continue; }
                if (r.Superseded || !sameSession) continue;
                if (r.Kind == Kind.Session) sameSession = false;
                else if (r.Kind == Kind.Action && r.Value.GetUInt(6) is ulong id && r.Value.GetText(5) is string net)
                    start.ActionsAfter.Add((id, net.StartsWith("Net", StringComparison.Ordinal) ? net.Substring(3) : net));
                else if (r.Kind == Kind.Aux && r.Value.GetText(2) == "action_cancelled" && r.Value.GetUInt(8) is ulong cancelled)
                    start.ActionsAfter.Add((cancelled, r.Value.GetText(4) ?? ""));
            }
            start.Info = new BranchInfo
            {
                SourceName = sourceName ?? "",
                SourceHash = sha.GetHashAndReset(),
                Copied = start.Records.Count,
                SourceRecords = tape.Records.Count,
                Reason = reason ?? "",
                Unix = unix,
                RecorderName = recorderName,
                RecorderVersion = recorderVersion,
            };
            // A copy of the header (the reader's value is not changed), key 121 set or replaced in its place.
            start.Header = CborDecoder.DecodeOne(tape.Header.Encode());
            start.Header.Set(BranchInfo.HeaderKey, start.Info.ToCbor());
            return start;
        }
    }
}
