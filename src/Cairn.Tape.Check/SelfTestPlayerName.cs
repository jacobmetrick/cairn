using System.Text;
using Cairn.Tape;

// Player names (format spec 5.16): a stranger's text made plain, IDs refused, and who played which part of a branch.
static partial class SelfTest
{
    static void PlayerNames()
    {
        void Is(string raw, string? expect, string what)
        {
            string? got = PlayerName.Clean(raw);
            Ok(got == expect, $"name: {what}: \"{got}\"");
            Ok(got == null || PlayerName.Clean(got) == got, $"name: {what}: cleaning twice changes nothing");
        }
        Is("Ann", "Ann", "a plain one");
        Is("  Ann \t of\r\n\u2028the\u00A0Spire \u3000", "Ann of the Spire", "spaces, tabs and line breaks");
        Is("\u202Ennan\u202C\u2066A\u2069\u200B\u200D\uFEFF", "nnanA", "direction overrides and zero-width characters");
        Is("\u0000A\u0007\u001B[31mB\u009F", "A(31mB", "control characters");
        Is("[gold][b]Ann[/b][/gold]", "(gold)(b)Ann(/b)(/gold)", "the game's markup");
        Is("[url=https://example.com]x[/url]", "(url=https://example.com)x(/url)", "a link in markup");
        Is("安妮的塔", "安妮的塔", "Chinese");
        Is("Zoë \U0001F600", "Zoë \U0001F600", "an accent and an emoji");
        Is("e" + new string('\u0301', 40) + "x", "e\u0301\u0301\u0301x", "a tower of marks");
        Is("\u0301\u0301Ann", "Ann", "marks on nothing");
        Is("A \u0301B", "A B", "a mark after a space");
        Is("\u3164\u2800\uFFA0\u115F\uFE0F\U000E0100", null, "letters that draw nothing");
        Is("\uE000\uFFFF\uFFFD\uD800A\uDC00", "A", "private, unassigned and broken characters");
        Is("", null, "nothing");
        Is(" \r\n ", null, "only spaces");
        Is(new string('x', 5000), new string('x', 32), "a very long one");
        Is(string.Concat(Enumerable.Repeat("\U0001F600", 40)), string.Concat(Enumerable.Repeat("\U0001F600", 32)), "never half a character at the cut");
        Is(new string('x', 31) + " y", new string('x', 31), "no space at the end of a cut one");

        // Made-up numbers of the shape of a Steam ID, an account number, and the other written forms.
        string wide = string.Concat("76561198000266030".Select(c => (char)(c - '0' + 0xFF10)));
        foreach (string id in new[] { "76561198000266030", "Ann 76561198000266030", "7656 1198 0002 66030", "7656-1198-0002-66030", wide, "0110000102fb3a1e", "1100001 02FB3A1E",
                     "STEAM_0:1:12345678", "[U:1:12345678]", "u:1:22", "12345678", "1234 5678 90", "7656\u200B1198000266030" })
            Ok(PlayerName.LooksLikeId(id) && PlayerName.ToCbor(id) == null && PlayerName.Read(CborValue.Str(id)) == null, $"name: shaped like an ID: {id}");
        foreach (string ok in new[] { "Ann", "Ann 2026", "1234567", "Player 12", "A20", "xX_Ann_1999_Xx", "5000 HP Ironclad", "Steam_fan:1", "20:15" })
            Ok(!PlayerName.LooksLikeId(ok) && PlayerName.ToCbor(ok) is not null, $"name: no ID: {ok}");
        Ok(PlayerName.Read(null) == null && PlayerName.Read(CborValue.UInt(5)) == null && PlayerName.Read(CborValue.Arr()) == null && PlayerName.Read(CborValue.Str("")) == null, "name: another type or nothing is no name");

        // The last check for IDs still passes a header with a name.
        var named = Header().Set(PlayerName.HeaderKey, PlayerName.ToCbor("Ann"));
        Ok(new Cairn.Tape.IdScan(new[] { A, B }).Find(named.Encode()) == null, "name: the last check passes a named header");

        // Branches: Ann's run, taken over by Bob at 6, that by nobody named at 9, that by Cy at 12.
        var run = Run(8, 9);
        string Parts(CborValue h) => string.Join(" ", PlayedParts.Of(h).Select(p => $"{p.First}:{p.Name ?? "-"}"));
        byte[] Tape(CborValue header, IReadOnlyList<byte[]>? records = null)
        {
            var s = new MemoryTapeStorage();
            using (var w = TapeWriter.Create(s, "t.cairn", header))
            {
                if (records != null) foreach (var r in records) w.Append(r);
                w.Cut();
                Write(w, run, records?.Count ?? 0);
                w.Close(CborValue.NewMap());
            }
            return s.Read("t.cairn")!;
        }
        BranchStart Take(byte[] source, long at, string? name) => TapeBranch.Build(source, null, "t.cairn", at, "again", 1797100000, "cairn-recorder", "selftest", name);
        byte[] ann = Tape(named), nobody = Tape(Header());
        var bob = Take(ann, 6, "Bob");
        Ok(Parts(bob.Header) == "0:Ann 6:Bob" && bob.Header.Get(121)!.Get(9) == null, "name: a branch names both: " + Parts(bob.Header));
        byte[] bobs = Tape(bob.Header, bob.Records);
        var none = Take(bobs, 9, null);
        Ok(Parts(none.Header) == "0:Ann 6:Bob 9:-", "name: a branch by a player without a name: " + Parts(none.Header));
        var cy = Take(Tape(none.Header, none.Records), 12, "Cy");
        Ok(Parts(cy.Header) == "0:Ann 6:Bob 9:- 12:Cy", "name: three hand-offs: " + Parts(cy.Header));
        Ok(PlayedParts.NameAt(PlayedParts.Of(cy.Header), 5) == "Ann" && PlayedParts.NameAt(PlayedParts.Of(cy.Header), 6) == "Bob"
            && PlayedParts.NameAt(PlayedParts.Of(cy.Header), 11) == null && PlayedParts.NameAt(PlayedParts.Of(cy.Header), 99) == "Cy", "name: the name at a record");
        Ok(Parts(Take(bobs, 4, "Cy").Header) == "0:Ann 4:Cy", "name: a hand-off after the copied records is gone");
        Ok(Parts(Take(bobs, 6, "Cy").Header) == "0:Ann 6:Cy", "name: so is one right at their end");
        Ok(Parts(Take(ann, 6, "Ann").Header) == "0:Ann", "name: the player's own replay taken over");
        var unnamed = Take(nobody, 6, null).Header;
        Ok(unnamed.Get(147) == null && unnamed.Get(121)!.Get(8) == null && unnamed.Get(121)!.Get(9) == null && Parts(unnamed) == "0:-", "name: without names a branch has none of the keys");
        var twice = Take(Tape(unnamed, Take(nobody, 6, null).Records), 9, "Cy").Header;
        Ok(twice.Get(121)!.Get(9) == null && Parts(twice) == "0:- 9:Cy", "name: no list of hand-offs when nobody before had a name");
        var late = Take(nobody, 6, "Bob");
        Ok(Parts(Take(Tape(late.Header, late.Records), 9, null).Header) == "0:- 6:Bob 9:-", "name: only the middle player has one");

        // A stranger's header: cleaned as a branch copies it, and as it is read.
        var bad = Header().Set(147, "\u202E[gold]Ann\n[/gold]").Set(121, CborDiag.Parse("{1: \"x\", 3: 9, 8: \"[b]Bob\\u202e\", 9: [[4, \"[i]Cy\"], [2, \"Out of order\"], 5, [\"x\", \"y\"], [6], [7, 8], [-1, \"z\"]]}"));
        Ok(Parts(bad) == "0:(gold)Ann (/gold) 4:(i)Cy 7:- 9:(b)Bob", "name: a hostile header reads plain: " + Parts(bad));
        var from = Take(Tape(bad), 10, "Dee").Header;
        Ok(from.GetText(147) == "(gold)Ann (/gold)" && !CborDiag.Print(from).Contains("[i]"), "name: a branch of it holds only plain names");
        Ok(Take(Tape(Header().Set(147, "76561198000266030")), 6, "Bob").Header.Get(147) == null, "name: an ID as a name is not copied");
        var many = CborValue.Arr(Enumerable.Range(1, 100000).Select(i => CborValue.Arr(CborValue.UInt((ulong)i), CborValue.Str("n" + i))).ToArray());
        Ok(PlayedParts.Of(Header().Set(121, CborValue.NewMap().Set(1, "x").Set(3, 200000).Set(9, many))).Count == PlayedParts.MaxEarlier + 2, "name: a very long list of hand-offs is cut");
        var full = CborValue.Arr(Enumerable.Range(1, PlayedParts.MaxEarlier).Select(i => CborValue.Arr(CborValue.UInt((ulong)i), CborValue.Str("n" + i))).ToArray());
        var more = BranchInfo.Of(Take(Tape(Header().Set(121, CborValue.NewMap().Set(1, "x").Set(3, 34).Set(9, full))), 40, "Dee").Header)!.Earlier;
        Ok(more.Count == PlayedParts.MaxEarlier && more[0].First == 1 && more[0].Name == null && more[1].Name == "n3", "name: too many hand-offs: the oldest go without a name");
    }
}
