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
        /// <summary>8: the name the player who took over typed (spec 5.16), cleaned, or null. The original player's stays in header key 147.</summary>
        public string PlayerName;
        /// <summary>9: a branch of a branch: the hand-offs among the copied records, oldest first, each with its player's name or null.</summary>
        public List<PlayedPart> Earlier = new List<PlayedPart>();

        public CborValue ToCbor()
        {
            var m = CborValue.NewMap().Set(1, SourceName);
            if (SourceHash != null) m.Set(2, CborValue.Bin(SourceHash));
            m.Set(3, (ulong)Math.Max(0, Copied)).Set(4, (ulong)Math.Max(0, SourceRecords)).Set(5, Reason ?? "").Set(6, (ulong)Math.Max(0, Unix));
            if (RecorderName != null) m.Set(7, CborValue.Arr(CborValue.Str(RecorderName), CborValue.Str(RecorderVersion ?? "")));
            if (Cairn.Tape.PlayerName.ToCbor(PlayerName) is CborValue name) m.Set(8, name);
            if (Earlier.Count > 0)
                m.Set(9, CborValue.Arr(Earlier.ConvertAll(e => CborValue.Arr(CborValue.UInt((ulong)Math.Max(0, e.First)),
                    Cairn.Tape.PlayerName.ToCbor(e.Name) ?? CborValue.Str(""))).ToArray()));
            return m;
        }

        private static List<PlayedPart> EarlierOf(CborValue v)
        {
            var list = new List<PlayedPart>();
            if (v == null || !v.IsArray) return list;
            foreach (var e in v.Items)
            {
                if (list.Count >= PlayedParts.MaxEarlier) break;
                if (e.IsArray && e.Items.Count >= 2 && e.Items[0].IsUInt && e.Items[0].U <= long.MaxValue)
                    list.Add(new PlayedPart((long)e.Items[0].U, Cairn.Tape.PlayerName.Read(e.Items[1])));
            }
            return list;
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
                PlayerName = Cairn.Tape.PlayerName.Read(v.Get(8)),
                Earlier = EarlierOf(v.Get(9)),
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
            string recorderName = null, string recorderVersion = null, string playerName = null)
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
                PlayerName = playerName,
            };
            // A copy of the header (the reader's value is not changed), key 121 set or replaced in its place.
            start.Header = CborDecoder.DecodeOne(tape.Header.Encode());
            string original = PlayerName.Read(start.Header.Get(PlayerName.HeaderKey));
            start.Info.Earlier = EarlierHandOffs(BranchInfo.Of(start.Header), original, end);
            // The name comes from a file: written as it would be read (spec 5.16), or not at all.
            if (original != null) start.Header.Set(PlayerName.HeaderKey, CborValue.Str(original));
            else start.Header.Pairs.RemoveAll(p => p.Key.IsUInt && p.Key.U == PlayerName.HeaderKey);
            start.Header.Set(BranchInfo.HeaderKey, start.Info.ToCbor());
            return start;
        }

        /// <summary>The source's own hand-offs that lie in the copied records, kept only when somebody before the new player gave a name:
        /// without them a player in the middle would pass for the first.</summary>
        private static List<PlayedPart> EarlierHandOffs(BranchInfo source, string original, long end)
        {
            var list = new List<PlayedPart>();
            if (source == null) return list;
            list.AddRange(source.Earlier);
            list.Add(new PlayedPart(source.Copied, source.PlayerName));
            list.RemoveAll(e => e.First >= end);
            if (original == null && list.TrueForAll(e => e.Name == null)) list.Clear();
            // Too many (nobody does this): the oldest become one part without a name, never one with a wrong name.
            while (list.Count > PlayedParts.MaxEarlier)
            {
                list[0] = new PlayedPart(list[0].First, null);
                list.RemoveAt(1);
            }
            return list;
        }
    }
}
