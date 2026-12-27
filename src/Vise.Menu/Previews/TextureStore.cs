using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace ViseMenu.Previews;

internal sealed record TextureImage(int Width, int Height, uint[] Argb);

// Reads the game's own UI texture pack (data/ttdb/ui/ttdb_ui.ttpf): an RDS5 chunk store with an ETPF index.
// Port of upstream ttpf.cpp. Every failure is an InvalidDataException or IOException.
internal sealed class TextureStore : IDisposable
{
    private const int MaxEntries = 1 << 22, MaxTextures = 1 << 21, MaxSide = 4096;
    private const long MaxChunkBytes = 64L << 20;

    private readonly record struct Texture(uint D0, uint D1, uint D2);

    private readonly FileStream _file;
    private readonly uint[] _entries;
    private readonly long[] _starts;
    private readonly Dictionary<ulong, Texture> _textures = [];

    public void Dispose() => _file.Dispose();

    private byte[] Read(long offset, long count)
    {
        var bytes = new byte[checked((int)count)];
        _file.Position = offset;
        _file.ReadExactly(bytes);
        return bytes;
    }

    private static uint U32(byte[] data, long at) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan((int)at));
    private static InvalidDataException Bad(string why) => new(why);

    internal TextureStore(string path)
    {
        _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        try
        {
            long size = _file.Length;
            if (size < 0x18) throw Bad("texture store too short");
            var header = Read(0, 0x18);
            if (!header.AsSpan(0, 4).SequenceEqual("RDS5"u8)) throw Bad("not an RDS5 texture store");
            uint n = U32(header, 4);
            long index = (long)U32(header, 16) << 8;
            if (n < 2 || n > MaxEntries) throw Bad("bad RDS5 chunk count");
            if (0x18 + (long)n * 8 > size) throw Bad("RDS5 chunk table past the end of the file");
            var table = Read(0x18, (long)n * 8);
            _entries = new uint[n * 2];
            _starts = new long[n];
            for (int i = 0; i < n; i++)
            {
                uint a = _entries[2 * i] = U32(table, 8L * i), b = _entries[2 * i + 1] = U32(table, 8L * i + 4);
                _starts[i] = ((long)(a >> 30) | (long)(b & 0xFFFFF) << 2) << 12;
            }
            if (index + 16 > size) throw Bad("no ETPF texture index");
            var head = Read(index, 16);
            if (!head.AsSpan(0, 4).SequenceEqual("ETPF"u8)) throw Bad("no ETPF texture index");
            uint count = U32(head, 8);
            if (count == 0 || count > MaxTextures || index + 16 + (long)count * 24 > size)
                throw Bad("bad ETPF texture index");
            var data = Read(index + 16, (long)count * 24);
            for (int i = 0; i < count; i++)
                _textures.TryAdd(BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan((int)(16L * count + 8L * i))),
                    new(U32(data, 16L * i), U32(data, 16L * i + 4), U32(data, 16L * i + 8)));
        }
        catch
        {
            _file.Dispose();
            throw;
        }
    }

    // The low 64 bits of MurmurHash3 x64 128 (seed 0) of the lower-case name.
    internal static ulong Name64(string name)
    {
        var data = Encoding.UTF8.GetBytes(name);
        for (int i = 0; i < data.Length; i++)
            if (data[i] is >= (byte)'A' and <= (byte)'Z') data[i] += 32;
        const ulong c1 = 0x87c37b91114253d5, c2 = 0x4cf5ad432745937f;
        static ulong Mix(ulong k)
        {
            k ^= k >> 33;
            k *= 0xff51afd7ed558ccd;
            k ^= k >> 33;
            k *= 0xc4ceb9fe1a85ec53;
            return k ^ k >> 33;
        }
        ulong h1 = 0, h2 = 0;
        unchecked
        {
            int blocks = data.Length / 16;
            for (int i = 0; i < blocks; i++)
            {
                ulong k1 = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(16 * i));
                ulong k2 = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(16 * i + 8));
                h1 ^= ulong.RotateLeft(k1 * c1, 31) * c2;
                h1 = (ulong.RotateLeft(h1, 27) + h2) * 5 + 0x52dce729;
                h2 ^= ulong.RotateLeft(k2 * c2, 33) * c1;
                h2 = (ulong.RotateLeft(h2, 31) + h1) * 5 + 0x38495ab5;
            }
            Span<byte> tail = stackalloc byte[16];
            data.AsSpan(blocks * 16).CopyTo(tail);
            h1 ^= ulong.RotateLeft(BinaryPrimitives.ReadUInt64LittleEndian(tail) * c1, 31) * c2;
            h2 ^= ulong.RotateLeft(BinaryPrimitives.ReadUInt64LittleEndian(tail[8..]) * c2, 33) * c1;
            h1 ^= (ulong)data.Length;
            h2 ^= (ulong)data.Length;
            h1 += h2;
            h2 += h1;
            return Mix(h1) + Mix(h2);
        }
    }

    private static string Pattern(int element, int tileMode) => element == 8
        ? tileMode == 0 ? "xyxxyyxyxyxyx" : "xyyxxyxyx"
        : tileMode == 0 ? "xyxyyxyxyxyx" : "yyxxyxyx";

    private static (int Width, int Height) TileSize(ReadOnlySpan<char> pattern)
    {
        int xs = pattern.Count('x');
        return (1 << xs, 1 << (pattern.Length - xs));
    }

    // Where mip 0 lies in the tiled allocation: its bytes, padded pixel size and offset inside a mip tail.
    private readonly record struct Place(int Width, int Height, long Offset, long Length, int PadWidth, int PadHeight,
        int X, int Y);

    private static (Place Level0, long Stride) Mip0(int element, int tileMode, int w, int h, int mips, int nonTail)
    {
        var fail = Bad("unsupported mip layout");
        if (nonTail > mips) throw fail;
        var (bw, bh) = TileSize(Pattern(element, tileMode));
        int tw = bw * 4, th = bh * 4, maxInTail = tileMode == 0 ? 12 : 8;
        long tileBytes = (long)bw * bh * element;
        int Width(int i) => Math.Max(w >> i, 1);
        int Height(int i) => Math.Max(h >> i, 1);
        int Columns(int i) => (Width(i) + 3) / 4;
        int Rows(int i) => (Height(i) + 3) / 4;
        int tail = mips;
        for (int i = nonTail; i < mips; i++)
            if (Columns(i) <= bw / 2 && Rows(i) <= bh && mips - i <= maxInTail)
            {
                tail = i;
                break;
            }
        Place? level0 = null;
        long position = 0;
        if (tail < mips)
        {
            position = tileBytes;
            for (int i = tail; i < mips; i++)
            {
                int slot = maxInTail - 1 - (i - tail);
                int morton = (slot > 6 ? 16 << slot : slot << 8) >> 8, mx = 0, my = 0;
                for (int bit = 0; bit < 8; bit++)
                {
                    my |= ((morton >> (2 * bit)) & 1) << bit;
                    mx |= ((morton >> (2 * bit + 1)) & 1) << bit;
                }
                int ox = mx * (64 / element), oy = my * 4;
                if (ox + Columns(i) > bw || oy + Rows(i) > bh) throw fail;
                if (i == 0) level0 = new(Width(0), Height(0), 0, tileBytes, tw, th, ox * 4, oy * 4);
            }
        }
        for (int i = tail - 1; i >= 0; i--)
        {
            int nx = (Columns(i) + bw - 1) / bw, ny = (Rows(i) + bh - 1) / bh;
            long length = (long)nx * ny * tileBytes;
            if (i == 0) level0 = new(Width(0), Height(0), position, length, nx * tw, ny * th, 0, 0);
            position += length;
        }
        return (level0 ?? throw fail, position);
    }

    private static byte[] Detile(int element, byte[] data, Place place, int tileMode)
    {
        int pw = place.PadWidth / 4, ph = place.PadHeight / 4, bw = (place.Width + 3) / 4, bh = (place.Height + 3) / 4;
        int ox = place.X / 4, oy = place.Y / 4;
        if (place.PadWidth % 4 != 0 || place.PadHeight % 4 != 0 || place.X % 4 != 0 || place.Y % 4 != 0 ||
            (long)pw * ph * element != data.Length || ox + bw > pw || oy + bh > ph || data.Length == 0)
            throw Bad("invalid tiled mip dimensions");
        int n = data.Length / element, bits = System.Numerics.BitOperations.Log2((uint)n);
        var pattern = Pattern(element, tileMode);
        int length = Math.Min(pattern.Length, bits);
        var (tw, th) = TileSize(pattern.AsSpan(0, length));
        var xs = new int[1 << length];
        var ys = new int[1 << length];
        for (int j = 0; j < xs.Length; j++)
        {
            int x = 0, y = 0, xi = 0, yi = 0;
            for (int b = 0; b < length; b++)
            {
                int bit = (j >> b) & 1;
                if (pattern[b] == 'x') x |= bit << xi++;
                else y |= bit << yi++;
            }
            xs[j] = x;
            ys[j] = y;
        }
        int mask = (1 << length) - 1, tilesPerRow = Math.Max((pw + tw - 1) / tw, 1);
        var linear = new byte[data.Length];
        for (int i = 0; i < n; i++)
        {
            int k = i >> length;
            int x = k % tilesPerRow * tw + xs[i & mask], y = k / tilesPerRow * th + ys[i & mask];
            if (x >= pw || y >= ph) throw Bad("tiled allocation does not cover its grid");
            data.AsSpan(i * element, element).CopyTo(linear.AsSpan((y * pw + x) * element));
        }
        var result = new byte[bw * bh * element];
        for (int y = 0; y < bh; y++)
            linear.AsSpan(((y + oy) * pw + ox) * element, bw * element).CopyTo(result.AsSpan(y * bw * element));
        return result;
    }

    private readonly record struct Chunk(long Offset, long FileLength, long Start, long Length, uint Codec);

    private Chunk ChunkAt(int i)
    {
        if (i + 1 >= _starts.Length) throw Bad("chunk index out of range");
        uint a = _entries[2 * i], b = _entries[2 * i + 1], next = _entries[2 * i + 2];
        long offset = (long)(a & 0x3FFFFFF) << 8, end = (long)(next & 0x3FFFFFF) << 8;
        long start = _starts[i], stop = _starts[i + 1], pad = b >> 20;
        if (end < offset || stop < start || pad > end - offset || end > _file.Length) throw Bad("invalid chunk extent");
        if (end - offset > MaxChunkBytes || stop - start > MaxChunkBytes) throw Bad("chunk too large");
        return new(offset, end - offset, start, stop - start, (a >> 24) & 0x3C);
    }

    // The chunks that hold the virtual range [from, to).
    private List<(int Chunk, long From, long To)> Locate(long from, long to)
    {
        var spans = new List<(int, long, long)>();
        for (long position = from; position < to;)
        {
            // The last chunk entry only closes the previous one.
            int low = 0, high = _starts.Length - 1;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (_starts[middle] <= position) low = middle + 1;
                else high = middle;
            }
            if (low == 0) throw Bad("texture lies before the first chunk");
            var chunk = ChunkAt(low - 1);
            if (chunk.Length == 0 || position < chunk.Start || position >= chunk.Start + chunk.Length)
                throw Bad("texture range not covered by chunks");
            long end = Math.Min(to, chunk.Start + chunk.Length);
            spans.Add((low - 1, position - chunk.Start, end - chunk.Start));
            position = end;
            if (spans.Count > 65536) throw Bad("texture spans too many chunks");
        }
        return spans;
    }

    private byte[] ChunkData(int i, int element)
    {
        var chunk = ChunkAt(i);
        var raw = Read(chunk.Offset, chunk.FileLength);
        var output = new byte[chunk.Length];
        switch (chunk.Codec)
        {
            case 0x00:
                if (raw.Length < output.Length) throw Bad("stored chunk shorter than its size");
                raw.AsSpan(0, output.Length).CopyTo(output);
                break;
            case 0x20:
                using (var zlib = new ZLibStream(new MemoryStream(raw), CompressionMode.Decompress))
                    if (zlib.ReadAtLeast(output, output.Length, false) != output.Length)
                        throw Bad("zlib stream shorter than the chunk");
                break;
            case 0x1C:
                if (element != 16) throw Bad("BCPack BC7 chunk in a non-BC7 texture");
                BcPack.Decode(raw, output);
                break;
            default:
                throw Bad($"unsupported chunk codec 0x{chunk.Codec:X2}");
        }
        return output;
    }

    // Mip 0 of a BC1 or BC7 2D texture, or null when the store has no such name.
    internal TextureImage? Decode(ulong key)
    {
        if (!_textures.TryGetValue(key, out var t)) return null;
        int w = (int)(t.D0 & 0x3FFF) + 1, h = (int)((t.D0 >> 14) & 0x3FFF) + 1;
        int mips = (int)Math.Max((t.D0 >> 28) + (t.D1 & 7), 1), nonTail = (int)(t.D1 & 7);
        uint dimension = (t.D1 >> 21) & 3, format = (t.D1 & 0x3FF) >> 3, layers = ((t.D1 >> 10) & 0x7FF) + 1;
        int tileMode = (int)((t.D1 >> 24) & 0xF);
        long start = (long)(t.D2 & 0x1FFFFF) << 12;
        bool bc7 = format is >= 97 and <= 99;
        if (!bc7 && format is not (>= 70 and <= 72)) throw Bad($"unsupported texture format (DXGI {format})");
        int element = bc7 ? 16 : 8;
        if (dimension != 1 || layers != 1 || tileMode > 3) throw Bad("unsupported texture layout");
        if (w > MaxSide || h > MaxSide) throw Bad("texture too large");
        if (mips > System.Numerics.BitOperations.Log2((uint)Math.Max(w, h)) + 1) throw Bad("invalid mip count");
        var (level0, stride) = Mip0(element, tileMode, w, h, mips, nonTail);
        if (level0.Length > MaxChunkBytes || stride > 1L << 36) throw Bad("texture too large");
        var tiled = new byte[level0.Length];
        int written = 0;
        foreach (var span in Locate(start + level0.Offset, start + level0.Offset + level0.Length))
        {
            var bytes = ChunkData(span.Chunk, element);
            int count = (int)(span.To - span.From);
            bytes.AsSpan((int)span.From, count).CopyTo(tiled.AsSpan(written));
            written += count;
        }
        var blocks = Detile(element, tiled, level0, tileMode);
        var pixels = new uint[w * h];
        int bw = (w + 3) / 4, bh = (h + 3) / 4;
        Span<uint> block = stackalloc uint[16];
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                var data = blocks.AsSpan((by * bw + bx) * element, element);
                if (bc7) Bc7.Decode(data, block);
                else Bc7.DecodeBc1(data, block);
                for (int i = 0; i < 16; i++)
                {
                    int x = bx * 4 + i % 4, y = by * 4 + i / 4;
                    if (x < w && y < h) pixels[y * w + x] = block[i];
                }
            }
        return new(w, h, pixels);
    }
}
