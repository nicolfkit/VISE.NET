using T = ViseMenu.Previews.BcPackTables;

namespace ViseMenu.Previews;

// BCPack BC7 chunks: sixteen interleaved rANS lanes of symbols, then blocks rebuilt from deltas against
// recent blocks and a fixed dictionary. Port of upstream ttpf.cpp (itself after bcpack-rs, MIT).
internal static class BcPack
{
    private const uint L = 1u << 24;
    private const int FeedWindow = 8, LaneCount = 16;
    private static readonly byte[] AlphabetBits = [3, 3, 7, 7, 7, 7, 7, 6, 6, 4, 5, 7, 7, 7, 7, 4];

    private static bool LegalEnd(uint x) => x is L or L >> 8 or L >> 16;

    private enum State : byte { Idle, Header0, Header1, Header2, Process, Drain }

    private struct Lane
    {
        internal uint P1, InRemaining, OutRemaining, FinalState;
        internal int OutIndex, Model;
        internal byte Input, AlphabetBits, Q, Alphabet;
        internal State State;
        internal bool InputFull, SymbolFull, ThreeByteHeader, Flush, Done, Go;

        internal readonly bool NeedByte => !InputFull &&
            (State is State.Header0 or State.Header1 or State.Header2 || State == State.Process && InRemaining > 0);

        internal readonly ushort Inverse(uint cf)
        {
            int segment = 0;
            for (int k = 1; k < 10; k++)
                if (cf >= (k < (Model / 160) + 2 ? T.Base[Model + k] : 0x10000u)) segment++;
            uint baseValue = (1u << segment) >> 1;
            uint distance = (cf - T.Base[Model + segment] + T.Rn[Model + segment]) & 0xFFFF;
            uint steps = ((distance * T.Rf[Model + segment] >> 15) >> T.Rs[Model + segment]) & 0x1FF;
            return (ushort)((baseValue + steps) & 0x1FF);
        }

        internal readonly (uint F, uint Cf) Forward(ushort symbol)
        {
            int segment = 0;
            while ((uint)symbol >> segment != 0) segment++;
            uint start = segment == 0 ? 0 : 1u << (segment - 1);
            uint f = T.Freq[Model + segment];
            uint cf = (T.Base[Model + segment] + f * (symbol - start)) & 0xFFFF;
            return cf == 0 ? ((f - 1) & 0xFFFF, 1u) : (f, cf);
        }
    }

    private static uint Step(ref Lane lane, bool take, ushort[] symbols)
    {
        uint x = take ? (lane.P1 << 8) | lane.Input : lane.P1;
        if (take)
        {
            lane.InputFull = false;
            lane.InRemaining--;
        }
        lane.SymbolFull = x > L && lane.OutRemaining != 0;
        lane.P1 = x;
        if (lane.SymbolFull)
        {
            ushort symbol = lane.Inverse(x & 0xFFFF);
            var (f, cf) = lane.Forward(symbol);
            symbols[lane.OutIndex++] = symbol;
            lane.OutRemaining--;
            lane.P1 = unchecked(f * (x >> 16) + (x & 0xFFFF) - cf);
        }
        return x;
    }

    private static void Transition(ref Lane lane, uint x)
    {
        if (lane.State == State.Drain && lane.Flush && x <= L && !LegalEnd(x))
            throw new InvalidDataException("BCPack: lane ended in an illegal rANS state");
        if (lane.OutRemaining == 0)
        {
            lane.Done = true;
            lane.State = State.Idle;
            lane.FinalState = lane.P1;
        }
        else if (lane.State == State.Process && x != L) lane.State = State.Drain;
        else
        {
            lane.State = State.Header0;
            if (lane.Flush) lane.P1 = 0;
        }
    }

    private static void Header(ref Lane lane, uint target)
    {
        if (lane.State == State.Idle && lane.Go)
        {
            lane.Go = false;
            lane.State = State.Header0;
            lane.OutRemaining = target;
            lane.P1 = 0;
        }
        else if (lane.State == State.Header0 && lane.InputFull)
        {
            byte b = lane.Input;
            lane.InputFull = false;
            lane.InRemaining = 0;
            lane.State = State.Header1;
            lane.Q = (byte)(b & 15);
            lane.ThreeByteHeader = (b & 0x20) != 0;
            lane.Flush = (b & 0x10) != 0;
            int e = (lane.AlphabetBits - (b >> 6)) & 15;
            lane.Alphabet = (byte)(e < 10 ? e : 9);
            if (lane.Alphabet > 8) throw new InvalidDataException("BCPack: fragment header selects a bad alphabet");
        }
        else if (lane.State == State.Header1 && lane.InputFull)
        {
            lane.InputFull = false;
            lane.Model = (lane.Alphabet * 16 + lane.Q) * 10;
            lane.InRemaining = lane.ThreeByteHeader ? lane.Input : (uint)lane.Input + 1;
            lane.State = lane.ThreeByteHeader ? State.Header2 : State.Process;
        }
        else if (lane.State == State.Header2 && lane.InputFull)
        {
            lane.InputFull = false;
            lane.InRemaining = (((uint)lane.Input << 8) | (lane.InRemaining & 0xFF)) + 257;
            lane.State = State.Process;
        }
    }

    // The hardware feeds up to eight bytes a cycle to the lanes that ask, so the order matters.
    private static ushort[] Lanes(byte[] data, int target, out int consumed)
    {
        var symbols = new ushort[LaneCount * target];
        var lanes = new Lane[LaneCount];
        for (int i = 0; i < LaneCount; i++)
            lanes[i] = new() { AlphabetBits = AlphabetBits[i], OutIndex = i * target, Go = true };
        uint slots = 0, stateSum = 0, pending = (1u << LaneCount) - 1, needs = 0, full = 0;
        int position = 0;
        long cycle = 0, lastChange = 0, maxCycles = 64L * ((long)LaneCount * target + data.Length) + 1000;
        while (cycle < maxCycles)
        {
            int before = position;
            uint previousSum = stateSum, blocked = full & slots, requests = needs & ~blocked;
            int end = Math.Min(position + FeedWindow, data.Length);
            for (int i = 0; i < LaneCount && position < end; i++)
            {
                if ((requests >> i & 1) == 0) continue;
                requests &= ~(1u << i);
                lanes[i].Input = data[position++];
                lanes[i].InputFull = true;
            }
            uint stalled = blocked | requests, pushes = full & ~stalled;
            slots |= pushes;
            needs &= stalled;
            full &= stalled;
            uint run = pending & ~stalled;
            for (int i = 0; i < LaneCount; i++)
            {
                if ((run >> i & 1) == 0) continue;
                ref Lane lane = ref lanes[i];
                uint bit = 1u << i;
                var old = lane.State;
                if (old == State.Process)
                {
                    bool take = lane.P1 < L;
                    uint x = Step(ref lane, take, symbols);
                    if (lane.SymbolFull) full |= bit;
                    if (lane.InRemaining != 0)
                    {
                        if (take) needs |= bit;
                        continue;
                    }
                    Transition(ref lane, x);
                }
                else if (old == State.Drain)
                {
                    uint x = Step(ref lane, false, symbols);
                    if (lane.SymbolFull) full |= bit;
                    if (x > L) continue;
                    Transition(ref lane, x);
                }
                else
                {
                    lane.SymbolFull = false;
                    Header(ref lane, (uint)target);
                }
                stateSum = unchecked(stateSum - (uint)old + (uint)lane.State);
                if (lane.Done && !lane.SymbolFull) pending &= ~bit;
                if (lane.NeedByte) needs |= bit;
            }
            if ((slots & pending) == pending) slots = 0;
            cycle++;
            if (pending == 0)
            {
                foreach (var lane in lanes)
                    if (!LegalEnd(lane.FinalState))
                        throw new InvalidDataException("BCPack: lane ended in an illegal rANS state");
                consumed = position;
                return symbols;
            }
            if (cycle == 1 || position != before || pushes != 0 || stateSum != previousSum) lastChange = cycle;
            else if (cycle - lastChange > 64)
                throw new InvalidDataException("BCPack: stream stalled (truncated or not BCPack)");
        }
        throw new InvalidDataException("BCPack: cycle limit reached");
    }

    private static uint Interleave(int even, int odd)
    {
        int result = 0;
        for (int k = 0; k < 4; k++) result |= ((even >> k) & 1) << (2 * k) | ((odd >> k) & 1) << (2 * k + 1);
        return (uint)result;
    }

    private static (int Even, int Odd) Deinterleave(int b)
    {
        int even = 0, odd = 0;
        for (int k = 0; k < 4; k++)
        {
            even |= ((b >> (2 * k)) & 1) << k;
            odd |= ((b >> (2 * k + 1)) & 1) << k;
        }
        return (even, odd);
    }

    private static int Unzigzag(int v) => (v & 1) != 0 ? -((v + 1) >> 1) : v >> 1;
    private static int Residual(int v, int bits) => Unzigzag(v) & ((1 << bits) - 1);

    private static int EndpointLane(int subsets, int row, int channel)
    {
        if (row is 0 or 1 && channel == 3 && subsets == 3) return -1;
        if (row == 0) return 2 + channel;
        if (row == 1) return 6 + channel;
        if (row == 2 && channel == 0) return 10;
        if (row == 2 && channel == 1 && subsets == 3) return 5;
        if (row == 2 && channel == 2 && subsets == 3) return 9;
        return -1;
    }

    private static readonly int[][] IndexLanes = [[11, 12, 13, 14], [6, 7, 8, 10]];

    internal static void Decode(byte[] data, byte[] output)
    {
        if (data.Length == 0 || output.Length == 0 || output.Length % 16 != 0)
            throw new InvalidDataException("BCPack: bad chunk size");
        int n = output.Length / 16, target = n * 2;
        var symbols = Lanes(data, target, out int consumed);
        for (int k = consumed; k < data.Length; k++)
            if (data[k] != 0) throw new InvalidDataException("BCPack: data after the end of the stream");
        for (int lane = 0; lane < LaneCount; lane++)
            for (int k = 0; k < target; k++)
                if (symbols[lane * target + k] >= 1 << (AlphabetBits[lane] + 1))
                    throw new InvalidDataException("BCPack: symbol outside the codec alphabet");
        for (int k = 1; k < target; k += 2)
            if ((symbols[15 * target + k] & 16) != 0)
                throw new InvalidDataException("BCPack BC7: control has the reserved high bit");
        Assemble(symbols, target, output);
    }

    private static void Assemble(ushort[] symbols, int target, byte[] output)
    {
        var dictionary = new Bc7.Block[255];
        for (int k = 0; k < 255; k++)
        {
            var block = dictionary[k] = new() { Subsets = 1 };
            for (int j = 0; j < 8; j++) block.Endpoints[j] = T.Dictionary[k * 24 + j];
            for (int j = 0; j < 16; j++)
            {
                int v = T.Dictionary[k * 24 + 8 + j];
                block.Indices[j / 8 * 16 + 2 * j % 16] = (byte)(v & 15);
                block.Indices[j / 8 * 16 + 2 * j % 16 + 1] = (byte)(v >> 4);
            }
        }
        var history = new Bc7.Block[256];
        var zero = new Bc7.Block();
        Span<byte> precision = stackalloc byte[4];
        int Symbol(int lane, int at) => symbols[lane * target + at];
        for (int i = 0; i < target / 2; i++)
        {
            int d = (int)Interleave(Symbol(0, 2 * i), Symbol(0, 2 * i + 1));
            int x = (int)Interleave(Symbol(1, 2 * i), Symbol(1, 2 * i + 1));
            int code = (Symbol(15, 2 * i + 1) & 15) << 5 | (Symbol(15, 2 * i) & 31);
            ushort control = T.Control[code];
            if (control == 0xFFFF) throw new InvalidDataException("BCPack BC7: unknown control code");
            var st = new Bc7.Block
            {
                Mode = control & 7, Partition = (control >> 3) & 63,
                Rotation = (control >> 9) & 3, IndexSelection = (control >> 11) & 1,
            };
            var es = Pick((x + Unzigzag(d)) & 0xFF);
            var xs = Pick(x);
            st.Subsets = Bc7.SubsetCounts[st.Mode];
            st.Precision(precision);
            int common = Math.Min(st.Subsets, es.Subsets);
            for (int channel = 0; channel < 4; channel++)
            {
                int p = precision[channel];
                if (p == 0) continue;
                for (int row = 0; row < st.Subsets; row++)
                {
                    int from = row < common ? row : 0, lane = EndpointLane(st.Subsets, row, channel);
                    for (int e = 0; e < 2; e++)
                    {
                        int column = 2 * channel + e;
                        int residual = lane >= 0 ? Residual(Symbol(lane, 2 * i + e), p) : 0;
                        int value = es.Endpoints[from * 8 + column] >> (8 - p);
                        st.Endpoints[row * 8 + column] = (byte)(((value + residual) & (0xFF >> (8 - p))) << (8 - p));
                    }
                }
            }
            for (int set = 0; set < 2; set++)
            {
                int b = Bc7.IndexBits[st.Mode][set];
                if (b == 0) continue;
                for (int row = 0; row < 4; row++)
                    for (int half = 0; half < 2; half++)
                    {
                        var (even, odd) = Deinterleave(Symbol(IndexLanes[set][row], 2 * i + half) & 0xFF);
                        for (int h = 0; h < 2; h++)
                        {
                            int p = 4 * row + 2 * half + h;
                            int residual = Residual((h == 0) == (row < 3) ? odd : even, b);
                            int value = xs.Indices[set * 16 + p] >> (4 - b);
                            st.Indices[set * 16 + p] = (byte)(((value + residual) & (0xF >> (4 - b))) << (4 - b));
                        }
                    }
            }
            Bc7.Pack(st, output.AsSpan(i * 16, 16));
            history[i & 255] = st;

            Bc7.Block Pick(int r) => r == 0 ? zero : r <= i ? history[(i - r) & 255] : dictionary[r - i - 1];
        }
    }
}
