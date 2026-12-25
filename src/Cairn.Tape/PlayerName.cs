#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Cairn.Tape
{
    /// <summary>
    /// The name a player typed for their tapes (format spec 5.16, header key 147 and key 121's keys 8 and 9). It is a claim: anybody can
    /// type any name. It is also a stranger's text, so it goes through <see cref="Clean"/> before it is written and again as it is read.
    /// Game-free.
    /// </summary>
    public static class PlayerName
    {
        /// <summary>Header key 147: the name of the player whose machine recorded the tape (their seat is header key 142).</summary>
        public const ulong HeaderKey = 147;

        /// <summary>The longest name, in Unicode code points.</summary>
        public const int MaxLength = 32;

        private const int MaxMarksInARow = 3;
        /// <summary>No more of a text than this is looked at (a tape can hold a very long one).</summary>
        private const int MaxLookedAt = 1024;

        /// <summary>
        /// One line of plain text: line breaks, tabs and every kind of space become one space; control and format characters (direction
        /// overrides, zero-width ones), private, unassigned and broken ones, and letters that draw nothing are left out; at most three
        /// combining marks in a row; square brackets become round ones, so no part can be read as the game's markup; at most
        /// <see cref="MaxLength"/> code points. Null when nothing is left. Cleaning a cleaned name changes nothing.
        /// </summary>
        public static string Clean(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            if (raw.Length > MaxLookedAt) raw = raw.Substring(0, MaxLookedAt);
            var sb = new StringBuilder();
            int length = 0, marks = 0;
            bool space = false;
            foreach (Rune r in raw.EnumerateRunes())
            {
                int v = r.Value;
                var cat = Rune.GetUnicodeCategory(r);
                if (cat == UnicodeCategory.SpaceSeparator || cat == UnicodeCategory.LineSeparator || cat == UnicodeCategory.ParagraphSeparator
                    || (v >= 0x09 && v <= 0x0D) || v == 0x85)
                {
                    space = length > 0;
                    continue;
                }
                if (cat == UnicodeCategory.Control || cat == UnicodeCategory.Format || cat == UnicodeCategory.PrivateUse
                    || cat == UnicodeCategory.Surrogate || cat == UnicodeCategory.OtherNotAssigned || v == 0xFFFD || DrawsNothing(v))
                    continue;
                bool mark = cat == UnicodeCategory.NonSpacingMark || cat == UnicodeCategory.EnclosingMark || cat == UnicodeCategory.SpacingCombiningMark;
                if (mark && (length == 0 || space || marks >= MaxMarksInARow)) continue;
                if (length + (space ? 1 : 0) >= MaxLength) break;
                if (space) { sb.Append(' '); length++; space = false; }
                marks = mark ? marks + 1 : 0;
                sb.Append(v == '[' ? "(" : v == ']' ? ")" : r.ToString());
                length++;
            }
            return length == 0 ? null : sb.ToString();
        }

        /// <summary>Letters and marks that are drawn as nothing at all: Hangul fillers, the empty Braille pattern, variation selectors, the
        /// Khmer inherent vowels and the grapheme joiner.</summary>
        private static bool DrawsNothing(int v) =>
            v == 0x3164 || v == 0xFFA0 || v == 0x115F || v == 0x1160 || v == 0x2800 || v == 0x034F || v == 0x17B4 || v == 0x17B5
            || (v >= 0x180B && v <= 0x180F) || (v >= 0xFE00 && v <= 0xFE0F) || (v >= 0xE0100 && v <= 0xE01EF);

        private static readonly Regex Id = new Regex(
            "7656119[0-9]{10}|1100001[0-9a-f]{8}|steam_?[0-9]:[0-9]:[0-9]+|u:[0-9]:[0-9]+", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        /// <summary>
        /// The text holds something shaped like a Steam ID in any of its written forms, also with spaces or signs between its digits or with
        /// another script's digits, or it is nothing but a number of eight digits or more (an account number). Such a name is refused, never shortened.
        /// </summary>
        public static bool LooksLikeId(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (text.Length > MaxLookedAt) text = text.Substring(0, MaxLookedAt);
            var plain = new StringBuilder(text.Length);  // digits as 0-9, full-width letters and signs as ASCII, nothing else changed
            var joined = new StringBuilder(text.Length); // the same without what could stand between digits
            int digits = 0, others = 0;
            foreach (Rune r in text.EnumerateRunes())
            {
                int v = r.Value;
                int digit = Rune.GetUnicodeCategory(r) == UnicodeCategory.DecimalDigitNumber ? (int)Rune.GetNumericValue(r) : -1;
                string s = digit >= 0 ? ((char)('0' + digit)).ToString() : v >= 0xFF01 && v <= 0xFF5E ? ((char)(v - 0xFEE0)).ToString() : r.ToString();
                plain.Append(s);
                if (digit >= 0) digits++;
                else if (!Rune.IsLetter(r)) continue;
                else others++;
                joined.Append(s);
            }
            return (others == 0 && digits >= 8) || Id.IsMatch(plain.ToString()) || Id.IsMatch(joined.ToString());
        }

        /// <summary>A name from a tape as it may be shown: cleaned, and null when it is no text, empty or shaped like a Steam ID.</summary>
        public static string Read(CborValue v)
        {
            if (v == null || v.Type != CborType.Text || LooksLikeId(v.Text)) return null;
            string s = Clean(v.Text);
            return LooksLikeId(s) ? null : s;
        }

        /// <summary>A name as a value to write; null when there is none (the key is then left out).</summary>
        public static CborValue ToCbor(string name)
        {
            string s = LooksLikeId(name) ? null : Clean(name);
            return s == null || LooksLikeId(s) ? null : CborValue.Str(s);
        }
    }

    /// <summary>One player's stretch of a tape: from <see cref="First"/> on, until the next one's.</summary>
    public readonly struct PlayedPart
    {
        public readonly long First;
        /// <summary>The name they typed, cleaned, or null.</summary>
        public readonly string Name;
        public PlayedPart(long first, string name) { First = first; Name = name; }
    }

    /// <summary>Who says they played which part of a tape (format spec 5.16).</summary>
    public static class PlayedParts
    {
        /// <summary>At most this many earlier hand-offs are written or read.</summary>
        public const int MaxEarlier = 32;

        /// <summary>
        /// The parts in tape order, the first from record 0. One part for a tape that is no branch; a branch has one more for each hand-off.
        /// Neighbours with the same name are one part (a player who took over their own replay). Never empty.
        /// </summary>
        public static List<PlayedPart> Of(CborValue header)
        {
            var parts = new List<PlayedPart> { new PlayedPart(0, header != null && header.IsMap ? PlayerName.Read(header.Get(PlayerName.HeaderKey)) : null) };
            if (BranchInfo.Of(header) is BranchInfo b)
            {
                foreach (var e in b.Earlier) Add(parts, e);
                Add(parts, new PlayedPart(b.Copied, b.PlayerName));
            }
            return parts;
        }

        private static void Add(List<PlayedPart> parts, PlayedPart p)
        {
            var last = parts[parts.Count - 1];
            if (p.First < last.First) return; // out of order: not a hand-off this tape can have
            if (p.First == last.First) parts.RemoveAt(parts.Count - 1);
            if (parts.Count > 0 && string.Equals(parts[parts.Count - 1].Name, p.Name, StringComparison.Ordinal)) return;
            parts.Add(p);
        }

        /// <summary>The name for a record, or null.</summary>
        public static string NameAt(IReadOnlyList<PlayedPart> parts, long record)
        {
            string name = null;
            foreach (var p in parts) if (p.First <= record) name = p.Name;
            return name;
        }
    }
}
