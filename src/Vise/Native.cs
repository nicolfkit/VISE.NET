using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Vise.Interop;

namespace Vise;

/// <summary>A two-cell game handle. Both halves are significant.</summary>
public readonly record struct NativeHandle(ulong Low, ulong High)
{
    public bool IsValid => (Low | High) != 0;
}

/// <summary>One logical argument. Strings and out pointers live only for the synchronous call.</summary>
public readonly struct NativeArg
{
    internal readonly ulong Low, High;
    internal readonly bool Pair;
    internal readonly object? Reference;

    private NativeArg(ulong low, ulong high = 0, bool pair = false, object? reference = null) =>
        (Low, High, Pair, Reference) = (low, high, pair, reference);

    public static implicit operator NativeArg(int value) => new(unchecked((uint)value));
    public static implicit operator NativeArg(uint value) => new(value);
    public static implicit operator NativeArg(ulong value) => new(value);
    public static implicit operator NativeArg(bool value) => new(value ? 1u : 0u);
    public static implicit operator NativeArg(float value) => new(BitConverter.SingleToUInt32Bits(value));
    public static implicit operator NativeArg(string value) => new(0, reference: value ?? throw new ArgumentNullException(nameof(value)));
    public static implicit operator NativeArg(NativeHandle value) => new(value.Low, value.High, true);
    public static implicit operator NativeArg(Vector3 value) =>
        new(BitConverter.SingleToUInt32Bits(value.X) | ((ulong)BitConverter.SingleToUInt32Bits(value.Y) << 32),
            BitConverter.SingleToUInt32Bits(value.Z), true);
    public static implicit operator NativeArg(NativeOut value) => new(0, reference: value ?? throw new ArgumentNullException(nameof(value)));
}

public abstract class NativeOut
{
    private protected NativeOut() { }
    internal abstract void Initialize(Span<byte> buffer);
    internal abstract void Read(ReadOnlySpan<byte> buffer);
}

/// <summary>Receives one native output of up to 16 bytes, e.g. a float, Vector3 or NativeHandle.</summary>
public sealed class NativeOut<T> : NativeOut where T : unmanaged
{
    public T Value { get; private set; }

    public unsafe NativeOut()
    {
        if (sizeof(T) > 16)
            throw new ArgumentException("Native outputs must fit in 16 bytes.");
    }

    /// <summary>Provide an initial value for an in/out parameter, such as a blip id.</summary>
    public NativeOut(T initial) : this() => _initial = initial;
    private readonly T _initial;
    internal override void Initialize(Span<byte> buffer) => MemoryMarshal.Write(buffer, in _initial);
    internal override void Read(ReadOnlySpan<byte> buffer) => Value = MemoryMarshal.Read<T>(buffer);
}

/// <summary>Check Ok and Count before consuming a return value. Missing cells read as zero.</summary>
public readonly record struct NativeResult(Status Status, int Count, ulong Low, ulong High)
{
    public bool Ok => Status == Status.Ok;
    public uint UInt32 => (uint)Low;
    public int Int32 => unchecked((int)Low);
    public bool Bool => UInt32 != 0;
    public float Float => BitConverter.UInt32BitsToSingle(UInt32);
    public NativeHandle Handle => Count >= 2 ? new(Low, High) : default;
    public Vector3 Vector => Count >= 2 ? new(Float, BitConverter.UInt32BitsToSingle((uint)(Low >> 32)),
        BitConverter.UInt32BitsToSingle((uint)High)) : default;
}

public sealed unsafe partial class ViseContext
{
    /// <summary>VISE's case-insensitive ASCII Jenkins one-at-a-time hash.</summary>
    public static uint Joaat(string name)
    {
        unchecked
        {
            uint h = 0;
            foreach (byte ch in Encoding.UTF8.GetBytes(name))
            {
                h += (uint)(ch is >= 65 and <= 90 ? ch + 32 : ch);
                h += h << 10;
                h ^= h >> 6;
            }
            h += h << 3;
            h ^= h >> 11;
            return h + (h << 15);
        }
    }

    /// <summary>Invoke a native on the script tick. Use only signatures verified for the target build.</summary>
    public NativeResult Call(ulong hash, params ReadOnlySpan<NativeArg> args)
    {
        const int max = NativeCtxV1.MaxArgs;
        Span<ulong> slots = stackalloc ulong[max];
        Span<ulong> result = stackalloc ulong[NativeCtxV1.MaxReturns];
        int used = 0, strings = 0;
        Span<nint> allocated = stackalloc nint[max];
        // Some handlers use aligned 16-byte stores even for three-component vectors.
        byte* storage = stackalloc byte[16 * max + 15];
        byte* outputs = (byte*)(((nuint)storage + 15) & ~(nuint)15);
        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                ref readonly var arg = ref args[i];
                if (used + (arg.Pair ? 2 : 1) > max)
                    return new(Status.InvalidArg, 0, 0, 0);
                if (arg.Reference is string text)
                {
                    nint ptr = Marshal.StringToCoTaskMemUTF8(text);
                    allocated[strings++] = ptr;
                    slots[used++] = (ulong)ptr;
                }
                else if (arg.Reference is NativeOut output)
                {
                    var ptr = outputs + 16 * i;
                    new Span<byte>(ptr, 16).Clear();
                    output.Initialize(new Span<byte>(ptr, 16));
                    slots[used++] = (ulong)ptr;
                }
                else
                {
                    slots[used++] = arg.Low;
                    if (arg.Pair)
                        slots[used++] = arg.High;
                }
            }

            var status = InvokeNative(hash, slots[..used], result, out int count);
            if (status == Status.Ok)
                for (int i = 0; i < args.Length; ++i)
                    if (args[i].Reference is NativeOut output)
                        output.Read(new ReadOnlySpan<byte>(outputs + 16 * i, 16));
            return new(status, count, count > 0 ? result[0] : 0, count > 1 ? result[1] : 0);
        }
        finally
        {
            for (int i = 0; i < strings; ++i)
                Marshal.FreeCoTaskMem(allocated[i]);
        }
    }
}
