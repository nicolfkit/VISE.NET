using Vise;
using ViseMenu.Framework;

// Game calls that always succeed. Vehicle parts are whatever the scenario says.
internal sealed class FakeCalls : GameCalls
{
    private ulong _ticket;
    private int _next = 1000;
    public uint[] Parts = [11, 12];
    public NativeHandle LastSpawned;
    public bool Available => true;

    // Weapon attachments: an add delivers an owned child, an equip wears it.
    public readonly Dictionary<uint, bool> Children = [];
    public readonly List<string> Transactions = [];
    public int Mounts;
    public readonly List<string> Flags = [];
    public bool GiveStuck;
    public TaskResult SetResetFlags(NativeHandle ped, PlayerResetFlags flags)
    {
        Flags.Add($"set {ped.Low}:{flags}");
        return TaskResult.Complete;
    }
    public TaskResult ClearResetFlags(NativeHandle ped, PlayerResetFlags flags)
    {
        Flags.Add($"clear {ped.Low}:{flags}");
        return TaskResult.Complete;
    }
    public TaskResult GiveItem(NativeHandle ped, uint item, int quantity, GiveFit fit, out ulong ticket)
    {
        ticket = GiveStuck ? 9999UL : 0;
        return GiveStuck ? TaskResult.Pending : TaskResult.Unavailable;
    }
    public WeaponCustomizer? Customizer(NativeHandle ped) => new(55, "Gun", new NativeHandle(55, 1),
        Children.Select(x => new WeaponMod(x.Key, 100 + x.Key, 1, true, x.Value, x.Value, "part" + x.Key, "test"))
            .ToArray());
    public NativeHandle? WeaponGuid(NativeHandle ped, int inventory, uint weapon, bool active) => new NativeHandle(weapon, 1);
    public (NativeHandle Guid, bool Worn)? FindChild(int inventory, NativeHandle parent, uint item) =>
        Children.TryGetValue(item, out bool worn) ? (new NativeHandle(item, 2), worn) : null;
    public bool AddAttachment(NativeHandle ped, NativeHandle parent, uint item, uint slot)
    {
        Transactions.Add("add " + item);
        Children[item] = false;
        return true;
    }
    public bool EquipItem(int inventory, NativeHandle item, bool equip)
    {
        Transactions.Add((equip ? "equip " : "unequip ") + item.Low);
        Children[(uint)item.Low] = equip;
        return true;
    }
    public bool WeaponComponents(NativeHandle ped, int inventory, NativeHandle weapon, bool active, bool add,
        ReadOnlySpan<uint> items)
    {
        Mounts += items.Length;
        return true;
    }
    public TaskResult Submit(SpawnRequest request, out ulong ticket)
    {
        ticket = ++_ticket;
        return TaskResult.Pending;
    }
    public TaskResult Poll(ulong ticket, out NativeHandle entity)
    {
        entity = default;
        if (ticket == 9999) return TaskResult.Pending;
        entity = LastSpawned = new NativeHandle((ulong)++_next, 0);
        return TaskResult.Complete;
    }
    public void Retire(ulong ticket) { }
    public bool TryEntityHandle(ulong address, out NativeHandle entity) { entity = default; return false; }
    public VehicleModList? VehicleMods(NativeHandle vehicle) => new(Parts, 0);
    public string? ReadPlate(NativeHandle vehicle) => "PLATE1";
    public string? SetPlate(NativeHandle vehicle, string text) => text;
    public uint[]? LightGroups() => [];
    public int TrackerRemovals { get; private set; }
    public int RemoveTrackers(NativeHandle vehicle)
    {
        TrackerRemovals++;
        return 0;
    }
}

// A sparse address space. Addresses outside every region are free pages.
internal sealed class FakeMemory : IProcessMemory
{
    internal sealed record Region(ulong Base, ulong AllocationBase, byte[] Bytes)
    {
        internal uint Protect = 4;
    }
    internal readonly List<Region> Regions = [];
    internal Action<ulong, int>? BeforeRead;
    internal Func<ulong, bool>? RefuseWrite;

    internal Region Map(ulong address, int size, ulong allocation = 0)
    {
        var region = new Region(address, allocation == 0 ? address : allocation, new byte[size]);
        Regions.Add(region);
        return region;
    }

    private Region? At(ulong address) =>
        Regions.Find(r => address >= r.Base && address - r.Base < (ulong)r.Bytes.Length);

    internal unsafe void Put<T>(ulong address, T value) where T : unmanaged
    {
        var region = At(address)!;
        new ReadOnlySpan<byte>(&value, sizeof(T)).CopyTo(region.Bytes.AsSpan((int)(address - region.Base)));
    }

    internal unsafe T Get<T>(ulong address) where T : unmanaged
    {
        var region = At(address)!;
        T value;
        region.Bytes.AsSpan((int)(address - region.Base), sizeof(T)).CopyTo(new Span<byte>(&value, sizeof(T)));
        return value;
    }

    public bool Query(ulong address, out MemoryInfo info)
    {
        info = At(address) is { } region
            ? new() { Base = region.Base, AllocationBase = region.AllocationBase, Size = (ulong)region.Bytes.Length,
                State = 0x1000, Protect = region.Protect, Type = 0x20000 }
            : new() { Base = address & ~0xFFFUL, Size = 0x1000, State = 0x10000, Protect = 1 };
        return true;
    }

    public bool Read(ulong address, Span<byte> destination)
    {
        BeforeRead?.Invoke(address, destination.Length);
        while (destination.Length > 0)
        {
            if (At(address) is not { } region) return false;
            int step = Math.Min(destination.Length, region.Bytes.Length - (int)(address - region.Base));
            region.Bytes.AsSpan((int)(address - region.Base), step).CopyTo(destination);
            destination = destination[step..];
            address += (ulong)step;
        }
        return true;
    }

    public bool Write(ulong address, ReadOnlySpan<byte> data)
    {
        if (RefuseWrite?.Invoke(address) == true || At(address) is not { } region ||
            (ulong)data.Length > (ulong)region.Bytes.Length - (address - region.Base)) return false;
        data.CopyTo(region.Bytes.AsSpan((int)(address - region.Base)));
        return true;
    }
}
