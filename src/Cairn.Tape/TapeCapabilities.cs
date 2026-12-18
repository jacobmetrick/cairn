#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Cairn.Tape
{
    /// <summary>
    /// Capability flags (header key 141; format spec 5.10, registry 6): the flags this reader knows, and the kind of a flag
    /// it does not know, from its number. A flag from 1 to 99 is must-understand: a replayer refuses a tape holding one it
    /// does not know. From 100 up it is may-ignore: the tape plays as without it. The one list of known flags: a change that
    /// teaches the readers a new flag adds it here, in the same branch as the registry.
    /// </summary>
    public static class TapeCapabilities
    {
        /// <summary>Flags from here up are may-ignore; below, must-understand.</summary>
        public const ulong MayIgnoreFrom = 100;

        /// <summary>The flags this reader knows: the first release's 1–14 but 6 (freed, registry 7).</summary>
        public static readonly IReadOnlyList<ulong> Known = new ulong[] { 1, 2, 3, 4, 5, 7, 8, 9, 10, 11, 12, 13, 14 };

        private static readonly HashSet<ulong> KnownSet = new HashSet<ulong>(Known);

        public static bool IsKnown(ulong flag) => KnownSet.Contains(flag);

        /// <summary>The kind of a flag, read from its number (0 counts as must-understand).</summary>
        public static bool MustUnderstand(ulong flag) => flag < MayIgnoreFrom;

        /// <summary>The flags the header lists, in its order; an entry that is not an unsigned integer is no flag.</summary>
        public static IReadOnlyList<ulong> Of(CborValue header) =>
            header?.Get(141) is CborValue caps && caps.IsArray ? caps.Items.Where(c => c.IsUInt).Select(c => c.U).ToList() : new List<ulong>();

        /// <summary>The header promises <paramref name="flag"/>.</summary>
        public static bool Has(CborValue header, ulong flag) => Of(header).Contains(flag);

        /// <summary>The must-understand flags of the header this reader does not know, ascending, each once. Not empty:
        /// a replayer refuses the tape (it was made by a newer recorder).</summary>
        public static IReadOnlyList<ulong> UnknownMustUnderstand(CborValue header) =>
            Of(header).Where(f => !IsKnown(f) && MustUnderstand(f)).Distinct().OrderBy(f => f).ToList();

        /// <summary>The may-ignore flags of the header this reader does not know, ascending, each once (information only).</summary>
        public static IReadOnlyList<ulong> UnknownMayIgnore(CborValue header) =>
            Of(header).Where(f => !IsKnown(f) && !MustUnderstand(f)).Distinct().OrderBy(f => f).ToList();
    }
}
