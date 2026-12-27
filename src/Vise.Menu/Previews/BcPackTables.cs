namespace ViseMenu.Previews;

// Data/BcPackTables.json, written by tools/gen_bcpack_tables.py.
internal static class BcPackTables
{
    internal static readonly ushort[] Base, Freq, Rn, Control;
    internal static readonly uint[] Rf, Partition2, Partition3;
    internal static readonly byte[] Rs, Dictionary, Anchor2, Anchor3A, Anchor3B;

    static BcPackTables()
    {
        using var stream = typeof(BcPackTables).Assembly.GetManifestResourceStream("ViseMenu.Data.BcPackTables.json")!;
        using var json = System.Text.Json.JsonDocument.Parse(stream);
        using var reader = new BinaryReader(new MemoryStream(json.RootElement.GetBytesFromBase64()));
        ushort[] Words(int n)
        {
            var values = new ushort[n];
            for (int i = 0; i < n; i++) values[i] = reader.ReadUInt16();
            return values;
        }
        uint[] Dwords(int n)
        {
            var values = new uint[n];
            for (int i = 0; i < n; i++) values[i] = reader.ReadUInt32();
            return values;
        }
        Base = Words(1440);
        Freq = Words(1440);
        Rf = Dwords(1440);
        Rs = reader.ReadBytes(1440);
        Rn = Words(1440);
        Control = Words(512);
        Dictionary = reader.ReadBytes(255 * 24);
        Anchor2 = reader.ReadBytes(64);
        Anchor3A = reader.ReadBytes(64);
        Anchor3B = reader.ReadBytes(64);
        Partition2 = Dwords(64);
        Partition3 = Dwords(64);
    }
}
