using System.Globalization;
using System.Text.RegularExpressions;
using Cairn.Tape;

namespace CairnTool;

/// <summary>Keeps platform account IDs out of the output (format/registry.md: a co-op net ID can be one, so tools must
/// not print it). A masked ID prints as `player#N`, the same N for the same ID throughout one tape. Small net IDs (1 in
/// single player) are not account IDs and print as they are. Byte strings (saves, packets, dumps) can hold IDs too:
/// they print only as their length unless asked for.</summary>
public sealed class PlayerIds
{
    /// <summary>Net IDs from here up are taken to be account IDs.</summary>
    const ulong AccountIdFrom = 1UL << 32;
    /// <summary>The range of individual SteamID64s, masked wherever they appear, known position or not.</summary>
    const ulong SteamFirst = 76561197960265728, SteamEnd = SteamFirst + (1UL << 32);
    static readonly Regex Digits = new(@"[0-9]{10,20}", RegexOptions.Compiled);

    readonly Dictionary<ulong, string> _alias = new();
    readonly bool _show;

    public PlayerIds(Tape t, bool show)
    {
        _show = show;
        if (show) return;
        var h = t.Header;
        Add(h.Get(142));
        Keys(h.Get(120));
        foreach (var r in t.Records)
        {
            if (r.Kind < 0) continue;
            var v = r.Value;
            switch (r.Kind)
            {
                case 1: case 2: case 5: Add(v.Get(3)); break;
                case 8: Add(v.Get(9)); break;
                case 9: Add(v.Get(8)); break;
                case 10: Add(v.Get(5)); break;
                case 13: case 18: Add(v.Get(2)); break;
                case 15: Add(v.Get(4)); break;
                case 16: Add(v.Get(2)); Keys(v.Get(11)); break;
                case 21: case 22: Add(v.Get(1)); break;
                case 3: Keys(v.Get(4)); Keys(v.Get(12)); break;
                case 4: Keys(v.Get(4)); Keys(v.Get(20)); break;
                case 20: Keys(v.Get(5)?.Get(3)); Keys(v.Get(6)); break;
            }
        }
    }

    void Keys(CborValue? map)
    {
        if (map is { IsMap: true })
            foreach (var p in map.Pairs) Add(p.Key);
    }

    void Add(CborValue? v)
    {
        if (v is { IsUInt: true } && v.U >= AccountIdFrom && !_alias.ContainsKey(v.U))
            _alias[v.U] = "player#" + (_alias.Count + 1);
    }

    /// <summary>The alias of an integer that must not be printed, or null when it may be.</summary>
    public string? Mask(ulong v)
    {
        if (_show) return null;
        if (_alias.TryGetValue(v, out var a)) return a;
        if (v < SteamFirst || v >= SteamEnd) return null;
        return _alias[v] = "player#" + (_alias.Count + 1);
    }

    /// <summary>Text with any account ID in it replaced.</summary>
    public string Clean(string s) => _show ? s : Digits.Replace(s, m =>
        ulong.TryParse(m.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? Mask(v) ?? m.Value : m.Value);
}
