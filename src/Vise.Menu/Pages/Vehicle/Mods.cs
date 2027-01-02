using Vise;
using ViseMenu.Framework;
using ViseMenu.Previews;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Vehicle;

// Mod parts and paint. The paint and tint lists come from the game's mod item catalog in memory.
internal sealed partial class VehicleArea
{
    private const ulong ModCatalogRva = 0x0AB83EB8, ItemDatabaseRva = 0x0AB83EC0;
    private const uint Paint1 = 0xFDB508CB, Paint2 = 0x96853611, Paint3 = 0x5A3D8325, PaintAccent = 0x32A87BF6,
        TrackerSlot = 0x8C570222, TintTrait = 0x86;

    private readonly record struct PaintItem(uint Hash, uint Slot, int R, int G, int B);
    private sealed record PaintPreset(string Name, string Help, int R, int G, int B, int R2, int G2, int B2);

    private static readonly PaintPreset[] PaintPresets =
    [
        new("Vice Sunset", "Leonida magenta-pink primary with warm sunset orange accent.", 255, 62, 142, 255, 158, 44),
        new("Midnight Chrome", "Deep midnight steel primary with crisp silver-chrome accent.", 26, 34, 51, 200, 214, 232),
        new("Matte Stealth", "Low-sheen charcoal primary with dark graphite secondary.", 22, 24, 29, 36, 40, 48),
        new("Pearlescent Cyan", "Oceanic indigo primary with electric Vice cyan secondary.", 13, 76, 115, 46, 232, 255),
        new("Neon Blue", "Vibrant neon cobalt primary with bright aqua accent.", 10, 102, 255, 0, 229, 255),
        new("Classic Red", "Iconic Rosso Corsa red primary with jet black secondary.", 200, 29, 37, 30, 30, 36),
        new("Leonida Emerald", "Rich tropical emerald primary with champagne gold accent.", 20, 138, 82, 212, 175, 55),
        new("Sunset Gold", "Metallic gold primary with deep espresso-bronze secondary.", 230, 168, 23, 32, 26, 20),
        new("Matte Black", "Black body and charcoal accent, matched to available shop paints.", 12, 12, 13, 30, 30, 31),
        new("Candy Red", "Deep cherry red with a brighter red accent.", 154, 9, 29, 224, 29, 58),
        new("Vice Pink", "Hot pink body with a pastel pink accent.", 255, 35, 136, 255, 149, 207),
        new("Gold Chrome", "Bright gold body with a warm silver accent.", 220, 178, 69, 220, 208, 168),
        new("White Pearl", "Warm white body with a cool pearl accent.", 244, 240, 233, 220, 231, 245)
    ];

    private static readonly (uint Hash, string Internal, string Name, string Help)[] ModParts =
    [
        (NitrousPart, "NITROUS_BOOST_BASIC", "Nitrous Boost (Basic)", "Installs binary-verified 1.0.2.1 nitrous boost part in BOOST slot."),
        (0x8BC8BE8D, "BASIC_TRACKER", "Basic Tracker (Tier 1)", "Installs binary-verified 1.0.2.1 Tier 1 tracker (flag 0x2000)."),
        (0x3A402C7E, "TRACKER_TIER_2", "Tracker Tier 2 (0x3A402C7E)", "Installs binary-verified 1.0.2.1 Tier 2 tracker (flag 0x4000)."),
        (0xBCD8A25F, "ADVANCED_TRACKER", "Advanced Tracker (Tier 3)", "Installs binary-verified 1.0.2.1 Tier 3 tracker (flag 0x8000)."),
        (0x2147F71C, "TRACKER_TIER_4", "Tracker Tier 4 (0x2147F71C)", "Installs binary-verified 1.0.2.1 Tier 4 tracker (flag 0x10000)."),
        (0x6CFDDD3E, "MILITARY_TRACKER", "Military Tracker (Tier 5)", "Installs binary-verified 1.0.2.1 Tier 5 tracker (flag 0x20000).")
    ];

    private List<PaintItem> _paints = [], _vehiclePaints = [];
    private NativeHandle _paintVehicle;
    private long _nextPaintScan, _nextVehicleScan;
    private bool _unbreakableLights, _wheelsBreak = true;

    // Walk the catalog of valid mod items. The callback gets each item's address.
    private void ModItems(Action<ulong> visit)
    {
        var memory = _menu.Memory;
        if (!memory.ReadRva(ModCatalogRva, out ulong catalog) || !memory.ReadRva(ItemDatabaseRva, out ulong heap) ||
            !memory.Read(catalog + 0x10, out uint capacity) || !memory.Read(catalog + 0x14, out uint count) ||
            !memory.Read(catalog + 0x18, out ulong offsets) || count > capacity || count > 1 << 20 ||
            heap < 0x10000 || offsets < 0x10000) return;
        var table = new uint[count];
        if (!memory.ReadBytes(offsets, System.Runtime.InteropServices.MemoryMarshal.AsBytes(table.AsSpan()))) return;
        foreach (uint offset in table)
            if (offset != 0 && memory.Read(heap + offset + 0x19, out byte valid) && valid == 1)
                visit(heap + offset);
    }

    private bool HasTrait(ulong item, uint trait)
    {
        var memory = _menu.Memory;
        if (!memory.Read(item + 0x2C, out uint total) || !memory.Read(item + 0x70, out byte start) ||
            !memory.Read(item + 0x71, out byte first) || !memory.Read(item + 0x50, out ulong traits) ||
            traits < 0x10000 || total <= start || total - start > 64) return false;
        for (uint i = 0; i < total - start; i++)
        {
            if (!memory.Read(traits + (first + i) * 4UL, out uint id)) return false;
            if (id == trait) return true;
        }
        return false;
    }

    private List<uint> Tints()
    {
        var tints = new List<uint>();
        ModItems(item =>
        {
            if (HasTrait(item, TintTrait) && _menu.Memory.Read(item + 0x20, out uint hash) && hash != 0) tints.Add(hash);
        });
        return tints;
    }

    private void AddPaint(List<PaintItem> list, uint slot, uint hash)
    {
        var r = new NativeOut<int>();
        var g = new NativeOut<int>();
        var b = new NativeOut<int>();
        if (hash != 0 && Context.Call(GET_PURCHASABLE_PAINT_RGB, hash, r, g, b).Bool)
            list.Add(new(hash, slot, Math.Clamp(r.Value, 0, 255), Math.Clamp(g.Value, 0, 255), Math.Clamp(b.Value, 0, 255)));
    }

    private void ScanPaints()
    {
        var found = new List<PaintItem>();
        var memory = _menu.Memory;
        ModItems(item =>
        {
            if (memory.Read(item + 0x10, out ulong metadata) && metadata >= 0x10000 &&
                memory.Read(metadata + 0x0C, out uint slot) && slot is Paint1 or Paint2 or Paint3 or PaintAccent &&
                memory.Read(item + 0x20, out uint hash))
                AddPaint(found, slot, hash);
        });
        _paints = found;
    }

    private unsafe void ScanVehiclePaints(NativeHandle vehicle)
    {
        var found = new List<PaintItem>();
        var memory = _menu.Memory;
        byte* storage = stackalloc byte[64 + 15];
        var buffer = (ulong*)(((nuint)storage + 15) & ~(nuint)15);
        foreach (uint slot in (uint[])[Paint1, Paint2])
        {
            new Span<ulong>(buffer, 8).Clear();
            if (!memory.Available || !Context.Call(GET_MOD_ITEMS_IN_VEHICLE_SLOT, vehicle, slot, (ulong)buffer).Ok) continue;
            ulong array = buffer[0];
            if (array < 0x10000 || !memory.Read(array + 8, out uint count) || !memory.Read(array + 12, out uint capacity) ||
                !memory.Read(array + 16, out uint stride) || count is 0 or > 4096 || count > capacity || stride is not (4 or 8)) continue;
            // Emergency and service vehicles store each hash in eight bytes.
            var hashes = new uint[count * (stride / 4)];
            if (!memory.ReadBytes(array + 0x28, System.Runtime.InteropServices.MemoryMarshal.AsBytes(hashes.AsSpan())))
                continue;
            for (int i = 0; i < hashes.Length; i += (int)stride / 4) AddPaint(found, slot, hashes[i]);
        }
        _vehiclePaints = found;
    }

    // Closest colour, preferring items made for the slot.
    private static uint Closest(List<PaintItem> items, uint slot, int r, int g, int b)
    {
        if (items.Count == 0) return 0;
        var pool = items.Exists(i => i.Slot == slot) ? items.Where(i => i.Slot == slot) : items;
        return pool.MinBy(i => (i.R - r) * (i.R - r) + (i.G - g) * (i.G - g) + (i.B - b) * (i.B - b)).Hash;
    }

    private bool Paint(NativeHandle vehicle, PaintPreset preset)
    {
        // Scans walk the whole catalog, so an empty result is retried at most every two seconds.
        if (_paints.Count == 0 && Environment.TickCount64 >= _nextPaintScan)
        {
            ScanPaints();
            _nextPaintScan = Environment.TickCount64 + 2000;
        }
        // The vehicle's own items come first: a service kit ignores a civilian catalog item.
        bool Slot(uint slot, int r, int g, int b)
        {
            if (_paintVehicle != vehicle) (_paintVehicle, _vehiclePaints, _nextVehicleScan) = (vehicle, [], 0);
            if (_vehiclePaints.Count == 0 && Environment.TickCount64 >= _nextVehicleScan)
            {
                ScanVehiclePaints(vehicle);
                _nextVehicleScan = Environment.TickCount64 + 2000;
            }
            bool Install(uint hash) => hash != 0 && Context.Call(SET_VEHICLE_MOD_ADD, vehicle, hash, false) is var added &&
                added.Ok && (added.Count == 0 || added.Bool);
            return Install(Closest(_vehiclePaints, slot, r, g, b)) || Install(Closest(_paints, slot, r, g, b));
        }
        bool primary = Slot(Paint1, preset.R, preset.G, preset.B);
        return Slot(Paint2, preset.R2, preset.G2, preset.B2) || primary;
    }

    private void RegisterMods(Page page)
    {
        page.Section("PAINT PRESETS (g_PaintCatalog + _ADD_MOD_ITEM)");
        foreach (var preset in PaintPresets)
        {
            Act(page, "Paint: " + preset.Name, preset.Help + " Uses the closest paint items available on this build.",
                vehicle => _menu.Toast(Paint(vehicle, preset) ? "Requested paint preset: " + preset.Name
                    : "No compatible paint items are available for this vehicle"),
                $"#{preset.R:X2}{preset.G:X2}{preset.B:X2}");
            page.Show(Picture.Paint(new((byte)preset.R, (byte)preset.G, (byte)preset.B),
                new((byte)preset.R2, (byte)preset.G2, (byte)preset.B2)));
        }

        page.Section("WINDOW TINT, ROOF, WHEELS & MUD");
        Act(page, "Apply Dark Window Tint",
            "Installs a loaded trait-0x86 window tint item from g_ModItemCatalog via _ADD_MOD_ITEM_TO_VEHICLE.", vehicle =>
            {
                var tints = Tints();
                if (tints.Count == 0) _menu.Toast("No loaded trait-0x86 window tint items found");
                else if (Context.Call(SET_VEHICLE_MOD_ADD, vehicle, tints[^1], false).Ok) _menu.Toast("Applied window tint");
            }, "Trait 0x86");
        Act(page, "Clear Window Tint",
            "Removes installed trait-0x86 window tint items via _REMOVE_MOD_ITEM_FROM_VEHICLE.", vehicle =>
            {
                int removed = 0;
                foreach (uint hash in Tints())
                    if (Context.Call(IS_MOD_INSTALLED_ON_VEHICLE, vehicle, hash).Bool)
                    {
                        Context.Call(SET_VEHICLE_MOD_REMOVE, vehicle, hash);
                        removed++;
                    }
                _menu.Toast(removed > 0 ? "Cleared window tint" : "No window tint installed");
            });
        Act(page, "Inspect Window Tint & Plate Type",
            "Queries _GET_VEHICLE_WINDOW_TINT (1=tinted, -1=clear), GET_VEHICLE_PLATE_TYPE, and wheel count.", vehicle =>
            {
                string tint = Context.Call(GET_VEHICLE_WINDOW_TINT, vehicle).Int32 == 1 ? "Tinted" : "Clear";
                string plates = Context.Call(GET_VEHICLE_PLATE_TYPE, vehicle).Int32 switch
                {
                    0 => "Front+Back", 1 => "Front", 2 => "Back", _ => "None"
                };
                _menu.Toast($"Tint: {tint} | Plates: {plates} | Wheels: {Context.Call(GET_VEHICLE_WHEEL_COUNT, vehicle).Int32}");
            });
        Dirt(page, "Mud Level", "Sets normalized vehicle mud level (0.00 clean to 1.00 caked) via _SET_MUD_LEVEL_FOR_VEHICLE.",
            () => _mud, v => _mud = v, SET_MUD_LEVEL_FOR_VEHICLE);
        Switch(page, "Unbreakable Lights",
            "Prevents headlights and taillights from breaking on impact via SET_VEHICLE_HAS_UNBREAKABLE_LIGHTS.",
            () => _unbreakableLights, v => _unbreakableLights = v,
            (vehicle, v) => Context.Call(SET_VEHICLE_HAS_UNBREAKABLE_LIGHTS, vehicle, v),
            "Unbreakable lights ON", "Unbreakable lights OFF");
        Switch(page, "Wheels Can Break Off",
            "Controls whether wheels can detach on heavy impacts via SET_VEHICLE_WHEELS_CAN_BREAK.",
            () => _wheelsBreak, v => _wheelsBreak = v,
            (vehicle, v) => Context.Call(SET_VEHICLE_WHEELS_CAN_BREAK, vehicle, v),
            "Wheels can break: ON", "Wheels indestructible");
        Act(page, "Reset Wheel Physics",
            "Resets wheel suspension and alignment state on CVehicleECS_C32 via RESET_VEHICLE_WHEELS.", vehicle =>
            {
                if (Context.Call(RESET_VEHICLE_WHEELS, vehicle, true).Ok) _menu.Toast("Reset vehicle wheels");
            });
        foreach (var (label, help, native, done) in ((string, string, ulong, string)[])
        [
            ("Lower Convertible Roof", "Lowers the convertible roof immediately via LOWER_CONVERTIBLE_ROOF (if convertible).",
                LOWER_CONVERTIBLE_ROOF, "Lowering convertible roof"),
            ("Raise Convertible Roof", "Raises the convertible roof via RAISE_CONVERTIBLE_ROOF (if convertible).",
                RAISE_CONVERTIBLE_ROOF, "Raising convertible roof")
        ])
            Act(page, label, help, vehicle =>
            {
                if (!Context.Call(IS_VEHICLE_A_CONVERTIBLE, vehicle, false).Bool) _menu.Toast("Vehicle is not a convertible");
                else if (Context.Call(native, vehicle, false).Ok) _menu.Toast(done);
            });
        page.Submenu("Loadout Presets...", "Save or restore complete vehicle + paint + plate + player loadout presets.",
            "loadouts");

        page.Section("INSTALL VERIFIED MOD PARTS");
        foreach (var part in ModParts)
            Act(page, "Install " + part.Name, part.Help, vehicle =>
            {
                if (Context.Call(SET_VEHICLE_MOD_ADD, vehicle, part.Hash, false).Ok)
                    _menu.Toast("Installed mod part: " + part.Name);
            }, $"0x{part.Hash:X8}");
        page.Section("REMOVE VERIFIED MOD PARTS");
        foreach (var part in ModParts)
            Act(page, "Remove " + part.Name, $"Removes {part.Internal} via _REMOVE_MOD_ITEM_FROM_VEHICLE.", vehicle =>
            {
                if (Context.Call(SET_VEHICLE_MOD_REMOVE, vehicle, part.Hash).Ok)
                    _menu.Toast("Removed mod part: " + part.Name);
            }, $"0x{part.Hash:X8}");

        page.Section("SLOT INSPECTION");
        Act(page, "Remove Active Tracker (Any Tier)",
            "Queries TRACKER slot (0x8C570222) and removes whichever tracker item is installed.", vehicle =>
            {
                uint active = Context.Call(GET_CURRENT_MOD_ITEM_IN_SLOT, vehicle, TrackerSlot).UInt32;
                foreach (var part in ModParts)
                    if (part.Hash != NitrousPart) Context.Call(SET_VEHICLE_MOD_REMOVE, vehicle, part.Hash);
                Context.Call(SET_VEHICLE_MOD_REMOVE, vehicle, TrackerSlot);
                bool found = active is not (0 or uint.MaxValue);
                if (found) Context.Call(SET_VEHICLE_MOD_REMOVE, vehicle, active);
                Context.Call(SET_VEHICLE_HAS_BEEN_OWNED_BY_PLAYER, vehicle, true);
                Context.Call(SET_VEHICLE_IS_STOLEN, vehicle, false);
                Context.Call(SET_VEHICLE_IS_WANTED, vehicle, false);
                Context.Call(SET_VEHICLE_ALARM, vehicle, false);
                Context.Call(SET_VEHICLE_ALARM_TIME, vehicle, 0);
                _menu.Toast(found ? $"Removed tracker: {PartName(active, "Custom")} (0x{active:X8})"
                    : "No tracker installed in TRACKER slot");
            });
        Act(page, "Inspect Boost & Tracker Slots",
            "Reads current BOOST (0xCF237743) and TRACKER (0x8C570222) slot items on your vehicle.", vehicle =>
            {
                uint boost = Context.Call(GET_CURRENT_MOD_ITEM_IN_SLOT, vehicle, NitrousSlot).UInt32;
                uint tracker = Context.Call(GET_CURRENT_MOD_ITEM_IN_SLOT, vehicle, TrackerSlot).UInt32;
                string Name(uint hash) => PartName(hash, hash is 0 or uint.MaxValue ? "None" : "Other");
                _menu.Toast($"BOOST: {Name(boost)} (0x{boost:X8}) | TRACKER: {Name(tracker)} (0x{tracker:X8})");
            });
    }

    private static string PartName(uint hash, string fallback)
    {
        foreach (var part in ModParts)
            if (part.Hash == hash) return part.Name;
        return fallback;
    }
}
