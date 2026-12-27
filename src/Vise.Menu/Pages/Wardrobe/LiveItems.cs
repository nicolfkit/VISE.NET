// VISE 2b9fe256 scarlett_runtime.cpp live outfit catalog (letilav0, MIT).
using System.Globalization;
using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Wardrobe;

internal sealed partial class Wardrobe
{
    private sealed record LiveItem(uint Hash, uint Variant, bool Kit, string Label);

    private const int MaxLiveItems = 512;
    private readonly List<LiveItem> _items = [];

    private void ScanItems()
    {
        _items.Clear();
        uint body = (_closet?.Male ?? CurrentCharacter() != Lucia) ? 0u : 1u;
        var seen = new HashSet<uint>();
        ScanTable(0x0AB5672C, 0x0AB56730, body, true, MaxLiveItems / 2 + 32, seen);
        ScanTable(0x0AB566BC, 0x0AB566C0, body, false, MaxLiveItems, seen);
    }

    // One catalog per body type: a Swiss table of {hash, dense index} over an array of entries.
    private void ScanTable(uint countRva, uint pointerRva, uint body, bool kits, int limit, HashSet<uint> seen)
    {
        var memory = _menu.Memory;
        if (!memory.ReadRva(countRva, out uint bodies) || body >= bodies || bodies > 4 ||
            !memory.ReadRva(pointerRva, out ulong catalogs) || !GameMemory.Pointer(catalogs)) return;
        Span<byte> catalog = stackalloc byte[0x30];
        if (!memory.ReadBytes(catalogs + body * 0x30ul, catalog)) return;
        bool ready = catalog[0x28] == 1;
        ulong dense = BitConverter.ToUInt64(catalog[0x10..]), groups = BitConverter.ToUInt64(catalog[0x20..]);
        uint count = BitConverter.ToUInt32(catalog[0x0C..]), groupCount = BitConverter.ToUInt32(catalog[0x18..]);
        if (!ready || !GameMemory.Pointer(groups) || !GameMemory.Pointer(dense) || groupCount is 0 or > 65536 || count == 0) return;
        Span<byte> group = stackalloc byte[0xD0];
        for (uint g = 0; g < groupCount && _items.Count < limit; g++)
        {
            if (!memory.ReadBytes(groups + g * 0xD0ul, group)) break;
            for (int s = 0; s < 16 && _items.Count < limit; s++)
            {
                if (group[s] >= 0x80) continue;
                uint hash = BitConverter.ToUInt32(group[(0x10 + s * 12)..]);
                uint index = BitConverter.ToUInt32(group[(0x14 + s * 12)..]);
                if (hash == 0 || index >= count || !seen.Add(hash)) continue;
                if (kits)
                {
                    uint pieces = memory.Read(dense + index * 0x50ul + 0x3C, out uint n) ? n : 0;
                    _items.Add(new(hash, 0, true, pieces > 0 ? $"Kit 0x{hash:X8} ({pieces} pcs)" : $"Kit 0x{hash:X8}"));
                    continue;
                }
                ulong entry = dense + index * 0x58ul;
                uint variant = 0;
                if (memory.Read(entry + 0x0C, out int variants) && variants is > 0 and <= 256 &&
                    memory.Read(entry + 0x10, out ulong table) && GameMemory.Pointer(table) && !memory.Read(table, out variant))
                    variant = 0;
                _items.Add(new(hash, variant, false, $"Item 0x{hash:X8}"));
            }
        }
    }

    private uint Collection()
    {
        var request = C.Call(REQUEST_OUTFIT_COLLECTION);
        return request.Ok && request.Count > 0 && (request.UInt32 & 0xFFFF) != 0xFFFF ? request.UInt32 : uint.MaxValue;
    }

    private void EquipLive(uint hash, uint variant, string label) => WithPlayer(ped =>
    {
        if (variant == 0 && (_menu.Calls.Available || Reload() != null))
        {
            Wear(hash, label);
            return;
        }
        uint id = Collection();
        if (id == uint.MaxValue)
        {
            _menu.Toast("Failed to allocate outfit collection");
            return;
        }
        C.Call(COPY_PED_OUTFIT_TO_COLLECTION, ped, id);
        if (C.Call(INSERT_OUTFIT_COLLECTION_ITEM, id, hash | (ulong)variant << 32).Bool)
        {
            Apply(ped, id);
            Outfits.Defer(id);
            return;
        }
        C.Call(RELEASE_OUTFIT_COLLECTION, id);
        _menu.Toast("Item incompatible with ped: " + label);
    });

    private void RemoveLive(uint hash, string label) => WithPlayer(ped =>
    {
        C.Call(REMOVE_OUTFIT_KIT_FROM_PED, ped, hash);
        uint id = Collection();
        if (id != uint.MaxValue)
        {
            if (C.Call(COPY_PED_OUTFIT_TO_COLLECTION, ped, id).Bool && C.Call(REMOVE_OUTFIT_COLLECTION_ITEM, id, hash).Bool)
            {
                C.Call(FORCE_APPLY_OUTFIT_AND_OV_FROM_COLL, id, 0UL, ped, 0UL, 0UL, 0u);
                Outfits.Defer(id);
            }
            else C.Call(RELEASE_OUTFIT_COLLECTION, id);
        }
        _menu.Toast("Removed " + label);
    });

    private static uint ParseHash(string raw)
    {
        string key = raw.Trim();
        if (key.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return uint.TryParse(key.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint hex) ? hex : 0;
        return key.Length == 0 ? 0 : ViseContext.Joaat(key);
    }
}
