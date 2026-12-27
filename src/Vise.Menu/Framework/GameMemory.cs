using System.Runtime.InteropServices;
using Vise;

namespace ViseMenu.Framework;

// Only the current process. The host can map the game as a library, so never use the process base.
internal sealed unsafe class GameMemory(ViseContext context, TargetImageInfo? image)
{
    internal const string SupportedBuild = "1.0.2.1";
    internal ulong BaseAddress { get; } = image is { Build: SupportedBuild } target &&
        Range(target.BaseAddress, target.ImageSize) ? target.BaseAddress : 0;
    internal bool Available => OperatingSystem.IsWindows() && Environment.Is64BitProcess &&
        BaseAddress != 0 && context.CanInvokeNatives;

    internal static bool Pointer(ulong address) => Range(address, 8) && (address & 7) == 0;

    private static bool Range(ulong address, ulong bytes) =>
        address >= 0x10000 && address < 0x800000000000 && bytes != 0 && bytes <= 0x800000000000 - address;

    internal bool Resolve(ulong rva, ulong bytes, out ulong address)
    {
        address = 0;
        if (BaseAddress == 0 || bytes == 0 || rva >= image!.Value.ImageSize || bytes > image.Value.ImageSize - rva)
            return false;
        address = BaseAddress + rva;
        return true;
    }

    internal bool ReadRva<T>(ulong rva, out T value) where T : unmanaged
    {
        value = default;
        return Resolve(rva, (ulong)sizeof(T), out ulong address) && Read(address, out value);
    }

    internal bool Read<T>(ulong address, out T value) where T : unmanaged
    {
        T copy = default;
        bool ok = ReadBytes(address, new Span<byte>(&copy, sizeof(T)));
        value = ok ? copy : default;
        return ok;
    }

    internal bool ReadBytes(ulong address, Span<byte> destination)
    {
        if (!Available || !Range(address, (ulong)destination.Length)) return false;
        fixed (byte* buffer = destination)
            if (ReadProcessMemory(-1, address, buffer, (nuint)destination.Length, out var read) &&
                read == (nuint)destination.Length)
                return true;
        destination.Clear();
        return false;
    }

    internal bool Prologue(ulong rva, ReadOnlySpan<byte> expected)
    {
        if (expected.Length is 0 or > 256 || !Resolve(rva, (ulong)expected.Length, out ulong address) ||
            !Region(address, expected.Length, out uint protection) || protection is not (0x20 or 0x40 or 0x80))
            return false;
        Span<byte> actual = stackalloc byte[expected.Length];
        return ReadBytes(address, actual) && actual.SequenceEqual(expected);
    }

    // Only committed writable data. No changes to page protections or executable memory.
    internal bool Write<T>(ulong address, T value) where T : unmanaged =>
        WriteBytes(address, new ReadOnlySpan<byte>(&value, sizeof(T)));

    internal bool WriteBytes(ulong address, ReadOnlySpan<byte> data)
    {
        if (!Region(address, data.Length, out uint protection) || protection is not (4 or 8))
            return false;
        fixed (byte* buffer = data)
            return WriteProcessMemory(-1, address, buffer, (nuint)data.Length, out var written) &&
                written == (nuint)data.Length;
    }

    private bool Region(ulong address, int size, out uint protection)
    {
        protection = 0;
        if (!Available || !Range(address, (ulong)size) ||
            VirtualQuery(address, out var region, (nuint)sizeof(MemoryInfo)) != (nuint)sizeof(MemoryInfo) ||
            region.State != 0x1000 || (region.Protect & 0x100) != 0 || address < region.Base ||
            address - region.Base >= region.Size || (ulong)size > region.Size - (address - region.Base))
            return false;
        protection = region.Protect & 0xff;
        return true;
    }

    [StructLayout(LayoutKind.Explicit, Size = 48)]
    private struct MemoryInfo
    {
        [FieldOffset(0)] public ulong Base;
        [FieldOffset(24)] public ulong Size;
        [FieldOffset(32)] public uint State;
        [FieldOffset(36)] public uint Protect;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nuint VirtualQuery(ulong address, out MemoryInfo info, nuint size);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool ReadProcessMemory(nint process, ulong address, byte* buffer, nuint length, out nuint read);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool WriteProcessMemory(nint process, ulong address, byte* buffer, nuint length, out nuint written);
}
