using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Vise;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Framework;

internal readonly record struct NearbyEntity(NativeHandle Handle, Vector3 Position, float Distance, ulong Model);

// Pool layouts and managed scrArray format from scarlett_runtime.cpp (VISE / ACDevkit Kerosene, MIT).
internal sealed class Nearby(Menu menu)
{
    private GameMemory Memory => menu.Memory;

    // The returned pointer is borrowed from the game. Copy it before making another native call.
    internal NativeHandle[] Managed(ulong address, int limit = 256)
    {
        if (limit <= 0 || !GameMemory.Pointer(address) || !Memory.Read(address + 16, out ulong count) ||
            count is 0 or > 512) return [];
        var handles = new NativeHandle[(int)count];
        if (!Memory.ReadBytes(address + 0x28, MemoryMarshal.AsBytes(handles.AsSpan())) ||
            !Memory.Read(address + 16, out ulong after) || count != after) return [];
        return handles.Where(Entities.Settled).Take(limit).ToArray();
    }

    private unsafe NativeHandle[] FromPed(NativeHandle ped, EntityKind kind)
    {
        if (!Memory.Available || !menu.Exists(ped)) return [];
        // The upstream handler takes eight aligned cells, larger than a NativeOut<T>.
        byte* storage = stackalloc byte[64 + 15];
        var buffer = (ulong*)(((nuint)storage + 15) & ~(nuint)15);
        new Span<ulong>(buffer, 8).Clear();
        var result = kind == EntityKind.Ped
            ? menu.Context.Call(GET_PED_NEARBY_PEDS, ped, (ulong)buffer, -1)
            : menu.Context.Call(GET_PED_NEARBY_VEHICLES, ped, (ulong)buffer);
        return result.Ok ? Managed(buffer[0], 512) : [];
    }

    internal NearbyEntity[] Peds(NativeHandle player, Vector3 center, float radius = 120, int limit = 32) =>
        Scan(EntityKind.Ped, player, center, radius, limit, player, null);

    internal NearbyEntity[] Vehicles(NativeHandle player, Vector3 center, float radius = 100, int limit = 32) =>
        Scan(EntityKind.Vehicle, player, center, radius, limit, menu.Entities.Vehicle(player), null);

    // Without a guarded pool-to-GUID bridge, query one closest object per distinct model.
    internal NearbyEntity[] Objects(Vector3 center, float radius, int limit = 32, IEnumerable<ulong>? models = null) =>
        Scan(EntityKind.Object, default, center, radius, limit, default, models);

    private NearbyEntity[] Scan(EntityKind kind, NativeHandle player, Vector3 center, float radius,
        int limit, NativeHandle exclude, IEnumerable<ulong>? models)
    {
        if (limit <= 0 || !Entities.Finite(center) || !float.IsFinite(radius) || radius <= 0) return [];
        var candidates = new HashSet<NativeHandle>();
        var timer = Stopwatch.StartNew();
        if (kind != EntityKind.Object) candidates.UnionWith(FromPed(player, kind));
        if (menu.Calls.Available || (kind == EntityKind.Object && models == null))
            Pool(kind, candidates, center, radius, timer);
        if (models != null)
        {
            var seen = new HashSet<ulong>();
            foreach (ulong hash in models.Take(2048))
            {
                if (timer.Elapsed.TotalMilliseconds >= 4) break;
                if (hash != 0 && seen.Add(hash)) candidates.Add(Closest(center, radius, hash));
            }
        }
        var found = new List<NearbyEntity>();
        foreach (var handle in candidates)
        {
            if (handle == exclude || !menu.Entities.Position(handle, out var position)) continue;
            float distance = Vector3.Distance(position, center);
            if (!float.IsFinite(distance) || distance > radius) continue;
            ulong model = menu.Context.Call(GET_ENTITY_MODEL, handle).Low;
            if (kind != EntityKind.Ped || model != 0) found.Add(new(handle, position, distance, model));
        }
        return found.OrderBy(e => e.Distance).Take(Math.Min(limit, 512)).ToArray();
    }

    private NativeHandle Closest(Vector3 center, float radius, ulong hash) =>
        menu.Context.Call(GET_CLOSEST_OBJECT_OF_TYPE, center, radius, hash, 0UL, false).Handle;

    [StructLayout(LayoutKind.Explicit, Size = 0x38)]
    private struct RawPool
    {
        [FieldOffset(0)] public ulong Storage;
        [FieldOffset(8)] public uint Stride;
        [FieldOffset(12)] public uint Capacity;
        [FieldOffset(0x28)] public ulong Slots;
        [FieldOffset(0x30)] public uint Mask;
    }

    private void Pool(EntityKind kind, HashSet<NativeHandle> output, Vector3 center, float radius, Stopwatch timer)
    {
        ulong rva = kind switch { EntityKind.Ped => 0x0ABB6918, EntityKind.Vehicle => 0x0ABBE8C8, _ => 0x0ABBE2E8 };
        if (!Memory.ReadRva(rva, out ulong address) || !Memory.Read(address, out RawPool pool) ||
            !GameMemory.Pointer(pool.Storage) || !GameMemory.Pointer(pool.Slots) || pool.Mask == 0 ||
            pool.Capacity == 0 || pool.Capacity > (kind == EntityKind.Object ? 65536 : 16384) ||
            pool.Stride is < 0x40 or > 0x4000 ||
            (kind == EntityKind.Vehicle && (pool.Stride != 0x100 || pool.Mask != 0x1ffff))) return;
        var states = new uint[pool.Capacity];
        if (!Memory.ReadBytes(pool.Slots, MemoryMarshal.AsBytes(states.AsSpan()))) return;
        var seen = new HashSet<ulong>();
        int active = 0;
        for (int i = 0; i < states.Length && output.Count < 512 && active < 2048; i++)
        {
            if (timer.Elapsed.TotalMilliseconds >= 4) break;
            bool masked = (states[i] & pool.Mask) == pool.Mask;
            if (masked == (kind == EntityKind.Vehicle)) continue;
            active++;
            ulong slot = pool.Storage + (ulong)i * pool.Stride;
            if (kind == EntityKind.Vehicle && (!Memory.Read(slot + 0x30, out byte type) || type != 2)) continue;
            if (kind == EntityKind.Object && (!Memory.Read(slot + 0x28, out ulong draw) || !GameMemory.Pointer(draw))) continue;
            if (menu.Calls.Available)
            {
                // The bridge must validate the reverse lookup and EXISTS vtable before returning a GUID.
                if (menu.Calls.TryEntityHandle(slot, out var handle) && Entities.Settled(handle) &&
                    Memory.Read(pool.Slots + (ulong)i * 4, out uint current) && current == states[i])
                    output.Add(handle);
            }
            else if (kind == EntityKind.Object && Memory.Read(slot + 0x20, out ulong model) &&
                GameMemory.Pointer(model) && Memory.Read(model + 0x99, out byte flags) && (flags & 7) == 1 &&
                Memory.Read(model + 0x60, out ulong hash) && hash != 0 && seen.Add(hash))
                output.Add(Closest(center, radius, hash));
        }
    }
}
