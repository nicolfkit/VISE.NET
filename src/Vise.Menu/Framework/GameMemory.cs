using System.Runtime.InteropServices;
using Vise;

namespace ViseMenu.Framework;

[StructLayout(LayoutKind.Explicit, Size = 48)]
internal struct MemoryInfo
{
    [FieldOffset(0)] public ulong Base;
    [FieldOffset(8)] public ulong AllocationBase;
    [FieldOffset(24)] public ulong Size;
    [FieldOffset(32)] public uint State;
    [FieldOffset(36)] public uint Protect;
    [FieldOffset(40)] public uint Type;
}

// The OS calls behind GameMemory. Tests supply a fake address space.
internal interface IProcessMemory
{
    bool Query(ulong address, out MemoryInfo info);
    bool Read(ulong address, Span<byte> destination);
    bool Write(ulong address, ReadOnlySpan<byte> data);
}

// Only the current process. The host can map the game as a library, so never use the process base.
internal sealed unsafe class GameMemory(ViseContext context, TargetImageInfo? image, IProcessMemory? backend = null)
{
    private readonly IProcessMemory _os = backend ?? new Win32Memory();

    internal const string SupportedBuild = "1.0.2.1";
    internal ulong BaseAddress { get; } = image is { Build: SupportedBuild } target &&
        Range(target.BaseAddress, target.ImageSize) ? target.BaseAddress : 0;
    internal bool Available => (backend != null || OperatingSystem.IsWindows() && Environment.Is64BitProcess) &&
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
        if (_os.Read(address, destination)) return true;
        destination.Clear();
        return false;
    }

    // Reads part of a heap that has reserved holes: pages that are not committed writable data of one of
    // the two allocations read as zero. False when a committed page cannot be read.
    internal bool ReadHeap(ulong address, Span<byte> destination, params ReadOnlySpan<(ulong Base, ulong Size)> heaps)
    {
        destination.Clear();
        if (!Available || !Range(address, (ulong)destination.Length)) return false;
        for (int done = 0; done < destination.Length;)
        {
            ulong at = address + (ulong)done;
            if (!_os.Query(at, out var region) || at < region.Base || at - region.Base >= region.Size) return false;
            int step = (int)Math.Min((ulong)(destination.Length - done), region.Size - (at - region.Base));
            // A hole stays zero. A committed page that cannot be read fails the pass.
            if (HeapData(region, at, heaps) && !ReadBytes(at, destination.Slice(done, step))) return false;
            done += step;
        }
        return true;
    }

    // Committed writable data of one of the heap allocations. The fixed GC window can reach past them,
    // and an unrelated allocation there is never followed.
    private static bool HeapData(in MemoryInfo region, ulong at, ReadOnlySpan<(ulong Base, ulong Size)> heaps)
    {
        bool ours = false;
        foreach (var (start, size) in heaps)
            ours |= region.AllocationBase <= start && start <= at && at - start < size;
        return ours && region.State == 0x1000 && region.Type is 0x20000 or 0x40000 && (region.Protect & 0x101) == 0 &&
            (region.Protect & 0x4C) != 0;
    }

    // Strict counterpart of ReadHeap for following pointers: every byte must be heap data.
    internal bool ReadRecord<T>(ulong address, out T value, params ReadOnlySpan<(ulong Base, ulong Size)> heaps)
        where T : unmanaged
    {
        value = default;
        if (!Available || !Range(address, (ulong)sizeof(T))) return false;
        for (ulong done = 0; done < (ulong)sizeof(T);)
        {
            ulong at = address + done;
            if (!_os.Query(at, out var region) || at < region.Base || at - region.Base >= region.Size ||
                !HeapData(region, at, heaps)) return false;
            done += region.Size - (at - region.Base);
        }
        return Read(address, out value);
    }

    // The write goes through only if the query made for it still shows heap data.
    internal bool WriteRecord<T>(ulong address, T value, params ReadOnlySpan<(ulong Base, ulong Size)> heaps)
        where T : unmanaged =>
        Region(address, sizeof(T), out var region) && HeapData(region, address, heaps) &&
        (region.Protect & 0xff) is 4 or 8 && _os.Write(address, new ReadOnlySpan<byte>(&value, sizeof(T)));

    internal bool Prologue(ulong rva, ReadOnlySpan<byte> expected)
    {
        if (expected.Length is 0 or > 256 || !Resolve(rva, (ulong)expected.Length, out ulong address) ||
            !Region(address, expected.Length, out var region) || (region.Protect & 0xff) is not (0x20 or 0x40 or 0x80))
            return false;
        Span<byte> actual = stackalloc byte[expected.Length];
        return ReadBytes(address, actual) && actual.SequenceEqual(expected);
    }

    // Only committed writable data. No changes to page protections or executable memory.
    internal bool Write<T>(ulong address, T value) where T : unmanaged =>
        WriteBytes(address, new ReadOnlySpan<byte>(&value, sizeof(T)));

    internal bool WriteBytes(ulong address, ReadOnlySpan<byte> data)
    {
        if (!Region(address, data.Length, out var region) || (region.Protect & 0xff) is not (4 or 8))
            return false;
        return _os.Write(address, data);
    }

    private bool Region(ulong address, int size, out MemoryInfo region)
    {
        region = default;
        return Available && Range(address, (ulong)size) && _os.Query(address, out region) &&
            region.State == 0x1000 && (region.Protect & 0x100) == 0 && address >= region.Base &&
            address - region.Base < region.Size && (ulong)size <= region.Size - (address - region.Base);
    }
}

internal sealed unsafe class Win32Memory : IProcessMemory
{
    public bool Query(ulong address, out MemoryInfo info) =>
        VirtualQuery(address, out info, (nuint)sizeof(MemoryInfo)) == (nuint)sizeof(MemoryInfo);

    public bool Read(ulong address, Span<byte> destination)
    {
        fixed (byte* buffer = destination)
            return ReadProcessMemory(-1, address, buffer, (nuint)destination.Length, out var read) &&
                read == (nuint)destination.Length;
    }

    public bool Write(ulong address, ReadOnlySpan<byte> data)
    {
        fixed (byte* buffer = data)
            return WriteProcessMemory(-1, address, buffer, (nuint)data.Length, out var written) &&
                written == (nuint)data.Length;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nuint VirtualQuery(ulong address, out MemoryInfo info, nuint size);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool ReadProcessMemory(nint process, ulong address, byte* buffer, nuint length, out nuint read);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool WriteProcessMemory(nint process, ulong address, byte* buffer, nuint length, out nuint written);
}
