using System.Threading.Tasks;

namespace MegaCrit.Fake;

public class Shop
{
    public ShopMode Mode;
#if NEWER
    public int Buy(int entry) => entry + 1;
    public void Open() { }
    private int _inFlight = 1;
    public int Leave() => _inFlight;
    public static Task<Receipt> Receipts() => Task.FromResult(new Receipt());
#else
    public int Buy(int slot) => slot + 1;
    private void Open() { }
    public int Leave() { Open(); return 0; }
#endif
}

#if NEWER
public class Receipt { public int Total = 1; }
#endif

#if NEWER
public enum ShopMode { None, Standard, Daily, Dread, Blitz }
#else
public enum ShopMode { None, Standard, Daily, Custom }
#endif
