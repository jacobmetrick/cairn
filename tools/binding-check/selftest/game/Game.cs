using System.Threading.Tasks;

namespace MegaCrit.Fake;

public class Shop
{
    public ShopMode Mode;
#if NEWER
    public enum Kind { Card, Potion, Blitz }
    public Kind EntryKind;
    public int Buy(int entry) => entry + 1;
    public void Open() { }
    private int _inFlight = 1;
    public int Leave() => _inFlight;
    public static Task<Receipt> Receipts() => Task.FromResult(new Receipt());
#else
    public enum Kind { Card, Relic, Potion }
    public Kind EntryKind;
    public int Buy(int slot) => slot + 1;
    private void Open() { }
    public int Leave() { Open(); return 0; }
#endif
}

public class Other
{
    // Same short nested enum name as Shop.Kind, but unchanged across versions (must not collide with Shop+Kind).
    public enum Kind { Alpha, Beta }
    public Kind Tag;
}

#if NEWER
public class Receipt { public int Total = 1; }
#endif

#if NEWER
public enum ShopMode { None, Standard, Daily, Dread, Blitz }
#else
public enum ShopMode { None, Standard, Daily, Custom }
#endif
