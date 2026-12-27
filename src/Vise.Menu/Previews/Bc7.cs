using T = ViseMenu.Previews.BcPackTables;

namespace ViseMenu.Previews;

// BC7 and BC1 blocks. Pixels come out as 0xAARRGGBB. Port of upstream ttpf.cpp.
internal static class Bc7
{
    internal static readonly int[] SubsetCounts = [3, 2, 3, 2, 1, 1, 1, 2];
    private static readonly byte[][] ChannelBits =
        [[4, 4, 4, 0], [6, 6, 6, 0], [5, 5, 5, 0], [7, 7, 7, 0], [5, 5, 5, 6], [7, 7, 7, 8], [7, 7, 7, 7], [5, 5, 5, 5]];
    internal static readonly int[][] IndexBits = [[3, 0], [3, 0], [2, 0], [2, 0], [3, 2], [2, 2], [4, 0], [2, 0]];
    private static readonly int[] PartitionBits = [4, 6, 6, 6, 0, 0, 0, 6];
    private static readonly byte[] Weights2 = [0, 21, 43, 64];
    private static readonly byte[] Weights3 = [0, 9, 18, 27, 37, 46, 55, 64];
    private static readonly byte[] Weights4 = [0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64];
    private static readonly int[] ScalarChannel = [3, 0, 1, 2];

    // Endpoints are [row][two per channel], left aligned in a byte. Indices are left aligned in a nibble.
    internal sealed class Block
    {
        internal int Mode, Partition, Rotation, IndexSelection, Subsets;
        internal readonly byte[] Endpoints = new byte[3 * 8];
        internal readonly byte[] Indices = new byte[2 * 16];

        internal bool HasPBits => Mode is 0 or 1 or 3 or 6 or 7;

        internal void Precision(Span<byte> p)
        {
            ChannelBits[Mode].CopyTo(p);
            if (Rotation != 0) (p[3], p[Rotation - 1]) = (p[Rotation - 1], p[3]);
            else if (HasPBits) p[0]++;
        }

        internal int Anchors
        {
            get
            {
                int part = Partition & 63;
                return SubsetCounts[Mode] switch
                {
                    2 => 1 | 1 << T.Anchor2[part],
                    3 => 1 | 1 << T.Anchor3A[part] | 1 << T.Anchor3B[part],
                    _ => 1,
                };
            }
        }
    }

    private static void ChannelOrder(int rotation, Span<int> order)
    {
        for (int k = 0; k < 4; k++) order[k] = k;
        if (rotation != 0) (order[3], order[rotation - 1]) = (order[rotation - 1], order[3]);
    }

    private static void Put(ref UInt128 bits, ref int at, int value, int n)
    {
        if (n > 0 && at < 128) bits |= (UInt128)((ulong)value & ((1ul << n) - 1)) << at;
        at += n;
    }

    private static int Take(UInt128 bits, ref int at, int n)
    {
        int value = n > 0 && at < 128 ? (int)((ulong)(bits >> at) & ((1ul << n) - 1)) : 0;
        at += n;
        return value;
    }

    internal static void Pack(Block c, Span<byte> output)
    {
        int mode = c.Mode, subsets = SubsetCounts[mode], at = 0;
        Span<byte> precision = stackalloc byte[4];
        c.Precision(precision);
        UInt128 w = 0;
        Put(ref w, ref at, 1 << mode, mode + 1);
        Put(ref w, ref at, c.Partition, PartitionBits[mode]);
        if (mode is 4 or 5) Put(ref w, ref at, c.Rotation, 2);
        if (mode == 4) Put(ref w, ref at, c.IndexSelection, 1);
        int Field(int row, int column, int p) => c.Endpoints[row * 8 + column] >> (8 - p);
        Span<int> order = stackalloc int[4];
        ChannelOrder(c.Rotation, order);
        foreach (int channel in order)
        {
            int p = precision[channel];
            if (p == 0) continue;
            int drop = channel == 0 && c.HasPBits ? 1 : 0;
            for (int e = 0; e < 2 * subsets; e++) Put(ref w, ref at, Field(e / 2, 2 * channel + e % 2, p) >> drop, p - drop);
        }
        if (mode == 1)
            for (int row = 0; row < subsets; row++) Put(ref w, ref at, Field(row, 0, precision[0]) & 1, 1);
        else if (c.HasPBits)
            for (int e = 0; e < 2 * subsets; e++) Put(ref w, ref at, Field(e / 2, e % 2, precision[0]) & 1, 1);
        int anchors = c.Anchors;
        int first = mode == 4 ? 1 : 0, sets = mode is 4 or 5 ? 2 : 1;
        for (int i = 0; i < sets; i++)
        {
            int set = first ^ i, b = IndexBits[mode][set];
            for (int p = 0; p < 16; p++) Put(ref w, ref at, c.Indices[set * 16 + p] >> (4 - b), b - (anchors >> p & 1));
        }
        System.Buffers.Binary.BinaryPrimitives.WriteUInt128LittleEndian(output, w);
    }

    private static Block? Unpack(ReadOnlySpan<byte> data)
    {
        int low = data[0];
        if (low == 0) return null;
        var r = System.Buffers.Binary.BinaryPrimitives.ReadUInt128LittleEndian(data);
        int mode = System.Numerics.BitOperations.TrailingZeroCount(low), at = mode + 1;
        var c = new Block { Mode = mode, Subsets = SubsetCounts[mode] };
        c.Partition = Take(r, ref at, PartitionBits[mode]);
        if (mode is 4 or 5) c.Rotation = Take(r, ref at, 2);
        if (mode == 4) c.IndexSelection = Take(r, ref at, 1);
        Span<byte> precision = stackalloc byte[4];
        c.Precision(precision);
        var raw = new int[24];
        Span<int> order = stackalloc int[4];
        ChannelOrder(c.Rotation, order);
        foreach (int channel in order)
        {
            int p = precision[channel];
            if (p == 0) continue;
            int drop = channel == 0 && c.HasPBits ? 1 : 0;
            for (int e = 0; e < 2 * c.Subsets; e++) raw[e / 2 * 8 + 2 * channel + e % 2] = Take(r, ref at, p - drop) << drop;
        }
        if (mode == 1)
            for (int row = 0; row < c.Subsets; row++)
            {
                int bit = Take(r, ref at, 1);
                raw[row * 8] |= bit;
                raw[row * 8 + 1] |= bit;
            }
        else if (c.HasPBits)
            for (int e = 0; e < 2 * c.Subsets; e++) raw[e / 2 * 8 + e % 2] |= Take(r, ref at, 1);
        for (int row = 0; row < c.Subsets; row++)
            for (int column = 0; column < 8; column++)
                if (precision[column / 2] is var p && p != 0)
                    c.Endpoints[row * 8 + column] = (byte)(raw[row * 8 + column] << (8 - p));
        int anchors = c.Anchors;
        int first = mode == 4 ? 1 : 0, sets = mode is 4 or 5 ? 2 : 1;
        for (int i = 0; i < sets; i++)
        {
            int set = first ^ i, b = IndexBits[mode][set];
            for (int p = 0; p < 16; p++) c.Indices[set * 16 + p] = (byte)(Take(r, ref at, b - (anchors >> p & 1)) << (4 - b));
        }
        return c;
    }

    private static int Endpoint(Block c, ReadOnlySpan<byte> precision, int row, int channel, int k)
    {
        static int Repeat(int top, int p) => p >= 8 ? top : (top | (top >> p)) & 0xFF;
        int raw = c.Endpoints[row * 8 + 2 * channel + k];
        if (!c.HasPBits) return precision[channel] == 0 ? 255 : Repeat(raw, precision[channel]);
        if (channel == 0) return Repeat(raw, precision[0]);
        int bits = precision[channel];
        if (bits == 0) return 255;
        int pbit = (c.Endpoints[row * 8 + k] >> (8 - precision[0])) & 1;
        int full = (((raw >> (8 - bits)) << 1) | pbit) << (8 - bits - 1);
        return Repeat(full & 0xFF, bits + 1);
    }

    internal static void Decode(ReadOnlySpan<byte> data, Span<uint> pixels)
    {
        if (Unpack(data) is not { } c)
        {
            pixels[..16].Clear();
            return;
        }
        var bits = IndexBits[c.Mode];
        Span<byte> precision = stackalloc byte[4];
        c.Precision(precision);
        Span<int> e = stackalloc int[3 * 4 * 2];
        for (int row = 0; row < c.Subsets; row++)
            for (int channel = 0; channel < 4; channel++)
                for (int k = 0; k < 2; k++) e[(row * 4 + channel) * 2 + k] = Endpoint(c, precision, row, channel, k);
        int part = c.Partition & 63, colorSet = 0, alphaSet = 1;
        if (c.Mode == 4 && c.IndexSelection != 1) (colorSet, alphaSet) = (1, 0);
        int scalar = ScalarChannel[c.Rotation & 3];
        Span<int> v = stackalloc int[4];
        for (int p = 0; p < 16; p++)
        {
            int subset = c.Subsets == 3 ? (int)(T.Partition3[part] >> (2 * p)) & 3
                : c.Subsets == 2 ? (int)(T.Partition2[part] >> (2 * p)) & 3 : 0;
            for (int channel = 0; channel < 4; channel++)
            {
                int set = 0, b = bits[0];
                if (bits[1] != 0)
                {
                    set = channel == scalar ? alphaSet : colorSet;
                    b = bits[set];
                }
                var weights = b == 2 ? Weights2 : b == 3 ? Weights3 : Weights4;
                int w = weights[(c.Indices[set * 16 + p] >> (4 - b)) & ((1 << b) - 1)];
                int at = (subset * 4 + channel) * 2;
                v[channel] = (e[at] * (64 - w) + e[at + 1] * w + 32) >> 6;
            }
            pixels[p] = (uint)(v[3] << 24 | v[0] << 16 | v[1] << 8 | v[2]);
        }
    }

    internal static void DecodeBc1(ReadOnlySpan<byte> data, Span<uint> pixels)
    {
        int c0 = data[0] | data[1] << 8, c1 = data[2] | data[3] << 8;
        uint indices = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
        static (uint R, uint G, uint B) Color(int c)
        {
            int r = (c >> 11) & 31, g = (c >> 5) & 63, b = c & 31;
            return ((uint)((r << 3) | (r >> 2)), (uint)((g << 2) | (g >> 4)), (uint)((b << 3) | (b >> 2)));
        }
        static uint Argb(uint a, (uint R, uint G, uint B) c) => a << 24 | c.R << 16 | c.G << 8 | c.B;
        var a = Color(c0);
        var z = Color(c1);
        bool four = c0 > c1;
        var two = four ? ((2 * a.R + z.R + 1) / 3, (2 * a.G + z.G + 1) / 3, (2 * a.B + z.B + 1) / 3)
            : ((a.R + z.R) / 2, (a.G + z.G) / 2, (a.B + z.B) / 2);
        var three = four ? ((a.R + 2 * z.R + 1) / 3, (a.G + 2 * z.G + 1) / 3, (a.B + 2 * z.B + 1) / 3) : (0u, 0u, 0u);
        Span<uint> palette = [Argb(255, a), Argb(255, z), Argb(255, two), Argb(four ? 255u : 0, three)];
        for (int p = 0; p < 16; p++) pixels[p] = palette[(int)(indices >> (2 * p)) & 3];
    }
}
