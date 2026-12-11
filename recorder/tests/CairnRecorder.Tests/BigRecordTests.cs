using System.Text;
using Cairn.Tape;
using CairnRecorder;
using Xunit;

namespace CairnRecorder.Tests;

public class BigRecordTests
{
    [Theory]
    [InlineData(40_000, false)]
    [InlineData(70_000, false)]
    [InlineData(70_000, true)]
    [InlineData(200_000, true)]
    public void Save_sized_records_read_back(int size, bool incompressible)
    {
        var mem = new MemoryTapeStorage();
        var rnd = new Random(size);
        using (var w = TapeWriter.Create(mem, "t.cairn", CborValue.NewMap().Set(1, "S")))
        {
            for (int room = 0; room < 6; room++)
            {
                w.Cut();
                var b = new byte[size + room * 1000];
                if (incompressible) rnd.NextBytes(b);
                else for (int i = 0; i < b.Length; i++) b[i] = (byte)"{\"abc\":123,"[(i + room) % 11];
                w.Append(Records.MakeCheckpoint(1, room, b, 8, null, null));
                for (int i = 0; i < 20; i++) w.Append(Records.MakeAction(1, 1, new byte[] { (byte)i }, "X", (uint)i));
            }
            w.Close(null);
        }
        var t = TapeReader.Read(mem.Read("t.cairn"));
        Assert.Empty(t.Problems);
        Assert.Equal(6 * 21, t.Records.Count);
    }
}
