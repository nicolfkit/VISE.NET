// VISE 2b9fe256 scarlett_runtime.cpp, wardrobe_logic.hpp and wardrobe_random.hpp (letilav0, MIT).
using System.Globalization;
using Vise;
using ViseMenu.Data;
using ViseMenu.Framework;
using ViseMenu.Previews;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Wardrobe;

internal sealed partial class Wardrobe
{
    private const uint CharacterItem = 0x4F31C2D3, ContainerItem = 0x350BCC77, ContainerSlot = 0x3DABBFA7,
        BodyMale = 0x28B9713F, BodyFemale = 0xF31883A7;
    private const int RecordSize = 128;
    private static readonly string[] SlotNames = ["Hair", "Hat", "Glasses", "Top", "Jacket", "Legs", "Shoes"];
    private static readonly int[][] SlotCategories =
        [[31], [17], [20], [0, 1, 2, 3], [4], [10, 11, 12, 14], [15]];

    private sealed record Owned(uint Item, uint Slot, bool Worn, ulong GuidLow, ulong GuidHigh);
    private sealed record Closet(int Inventory, bool Male, List<Owned> Items)
    {
        internal Owned? Find(uint item) => Items.Find(i => i.Item == item);
    }

    private readonly record struct Record(ulong GuidLow, ulong GuidHigh, uint Item, ulong ParentLow, ulong ParentHigh,
        uint Slot, bool Worn, uint Children);

    private static readonly Lazy<Dictionary<uint, WardrobeCatalogItem>> ByItem = new(() =>
        Catalogs.WardrobeItems.GroupBy(i => i.ItemHash).ToDictionary(g => g.Key, g => g.First()));

    private Closet? _closet;
    private bool _allGenders;
    private int _randomSlot, _locks, _equipWait;
    private readonly uint[] _lastPick = new uint[7];
    private readonly Queue<uint> _toEquip = new();
    // Items dressed straight onto the ped, which the inventory does not mark as worn.
    private readonly HashSet<uint> _dressed = [];
    private uint _dressedCharacter;
    // Conflicting layers to remove once the new piece has streamed in.
    private (NativeHandle Ped, uint Item, uint[] Categories, int Wait)? _cleanup;

    private static int Category(uint item) => ByItem.Value.TryGetValue(item, out var entry) ? entry.CategoryIdx : -1;
    private static bool FullBody(int category) => category is 7 or 8 or 9 or 29;
    private static bool TopOrBottom(int category) => category is >= 0 and <= 6 or >= 10 and <= 14;

    private static bool Conflicts(int a, int b) => a >= 0 && b >= 0 &&
        (a == b || TopOrBottom(a) && FullBody(b) || FullBody(a) && (TopOrBottom(b) || FullBody(b)));

    private static unsafe ulong* Aligned(ulong* buffer) => (ulong*)(((nuint)buffer + 15) & ~(nuint)15);

    private static unsafe Record Parse(ulong* data)
    {
        byte* b = (byte*)data;
        return new(data[0], data[1], *(uint*)(b + 0x10), *(uint*)(b + 0x14) | (ulong)*(uint*)(b + 0x18) << 32,
            *(uint*)(b + 0x1C) | (ulong)*(uint*)(b + 0x20) << 32, *(uint*)(b + 0x24), b[0x28] != 0, *(uint*)(b + 0x38));
    }

    private unsafe bool Read(ulong native, int inventory, ulong low, ulong high, int child, out Record record)
    {
        ulong* memory = stackalloc ulong[RecordSize / 8 + 4];
        ulong* guidMemory = stackalloc ulong[6];
        new Span<byte>(memory, RecordSize + 32).Clear();
        ulong* data = Aligned(memory), guid = Aligned(guidMemory);
        guid[0] = low;
        guid[1] = high;
        guid[2] = guid[3] = 0;
        bool ok = native == INVENTORY_GET_ITEM_CHILD
            ? C.Call(native, inventory, (ulong)guid, child, (ulong)data).Bool
            : C.Call(native, inventory, (ulong)guid, (ulong)data, false).Bool;
        record = Parse(data);
        return ok;
    }

    private unsafe bool WardrobeRoot(int inventory, out ulong low, out ulong high)
    {
        ulong* memory = stackalloc ulong[12];
        ulong* zero = Aligned(memory);
        for (int i = 0; i < 8; i++) zero[i] = 0;
        ulong* root = zero + 4;
        bool ok = C.Call(INVENTORY_GUID_FROM_ITEM, inventory, (ulong)zero, ContainerItem, ContainerSlot, (ulong)root).Bool;
        (low, high) = (root[0], root[1]);
        return ok;
    }

    private unsafe void SetEquipped(int inventory, Owned item, bool on)
    {
        ulong* memory = stackalloc ulong[6];
        ulong* guid = Aligned(memory);
        (guid[0], guid[1], guid[2], guid[3]) = (item.GuidLow, item.GuidHigh, 0, 0);
        C.Call(INVENTORY_EQUIP_ITEM_WITH_GUID, inventory, (ulong)guid, on, 0u);
    }

    private Closet? Load(NativeHandle ped)
    {
        if (!_menu.Exists(ped)) return null;
        int inventory = C.Call(INVENTORY_GET_INVENTORY_ID_FROM_PED, ped).Int32;
        if (inventory is -1 or 0 || !WardrobeRoot(inventory, out ulong low, out ulong high)) return null;
        for (int up = 0; up < 8; up++)
        {
            if (!Read(INVENTORY_GET_INVENTORY_ITEM, inventory, low, high, 0, out var parent) ||
                (parent.ParentLow | parent.ParentHigh) == 0) break;
            (low, high) = (parent.ParentLow, parent.ParentHigh);
        }
        if (!Read(INVENTORY_GET_INVENTORY_ITEM, inventory, low, high, 0, out var root)) return null;
        bool wantMale = C.Call(GET_ENTITY_MODEL, ped).Low != 0xA6B910D64A400959 && CurrentCharacter() != Lucia;
        var found = new List<Closet>();
        for (int i = 0; i < Math.Min(root.Children, 64u); i++)
        {
            if (!Read(INVENTORY_GET_ITEM_CHILD, inventory, low, high, i, out var character) ||
                character.Item != CharacterItem) continue;
            for (int j = 0; j < Math.Min(character.Children, 256u); j++)
            {
                if (!Read(INVENTORY_GET_ITEM_CHILD, inventory, character.GuidLow, character.GuidHigh, j, out var container) ||
                    container.Item != ContainerItem) continue;
                var items = new List<Owned>();
                bool male = true;
                for (int n = 0; n < Math.Min(container.Children, 8192u); n++)
                {
                    if (!Read(INVENTORY_GET_ITEM_CHILD, inventory, container.GuidLow, container.GuidHigh, n, out var item))
                        continue;
                    if (item.Item == BodyMale) male = true;
                    else if (item.Item == BodyFemale) male = false;
                    items.Add(new(item.Item, item.Slot, item.Worn, item.GuidLow, item.GuidHigh));
                }
                found.Add(new(inventory, male, items));
            }
        }
        return found.Find(c => c.Male == wantMale) ?? found.FirstOrDefault();
    }

    private Closet? Reload()
    {
        var ped = _menu.Player();
        return _closet = ped.IsValid ? Load(ped) : null;
    }

    private void RefreshInventory()
    {
        var closet = Reload();
        _menu.Toast(closet == null ? "Story wardrobe inventory unavailable (switch back to Jason/Lucia)"
            : $"{(closet.Male ? "Jason" : "Lucia")} wardrobe loaded ({closet.Items.Count} owned items)");
    }

    private void ClearStoryOutfit(NativeHandle ped, uint character)
    {
        if (C.Call(PERSCHAR_GET_OUTFIT, character).UInt32 != 0) C.Call(PERSCHAR_SET_OUTFIT, character, 0u);
        if (C.Call(GET_EQUIPPED_OUTFIT_FOR_PED, ped).UInt32 != 0) C.Call(SET_PRESET_OUTFIT_FOR_PED, ped, 0u);
    }

    private void TrackCharacter()
    {
        uint character = CurrentCharacter();
        if (character == _dressedCharacter) return;
        _dressedCharacter = character;
        _dressed.Clear();
    }

    // Dresses the ped in place, as upstream does. Without game calls only owned items can be equipped.
    private void Dress(NativeHandle ped, uint item, string label, bool quiet)
    {
        TrackCharacter();
        var closet = Reload();
        if (closet?.Find(item) is { Worn: false } owned) SetEquipped(closet.Inventory, owned, true);
        if (_dressedCharacter is Jason or Lucia) ClearStoryOutfit(ped, _dressedCharacter);
        _cleanup = null;
        var result = _menu.Calls.DressItems(ped, [item]);
        if (result != TaskResult.Complete)
        {
            if (!quiet) _menu.Toast($"Failed to equip {label}" +
                (_menu.Calls.LastError is { Length: > 0 } error ? $" ({error})" : ""));
            return;
        }
        int category = Category(item);
        var others = new List<uint>();
        if (category >= 0)
        {
            MetaPed.Others(category, others);
            _dressed.RemoveWhere(other => Conflicts(category, Category(other)));
        }
        _dressed.Add(item);
        if (others.Count > 0) _cleanup = (ped, item, others.ToArray(), 10);
        Reload();
        if (!quiet) _menu.Toast("Equipped: " + label);
    }

    private void TickCleanup()
    {
        if (_cleanup is not { } cleanup) return;
        if (cleanup.Ped != _menu.Player()) _cleanup = null;
        else if (cleanup.Wait > 0) _cleanup = cleanup with { Wait = cleanup.Wait - 1 };
        else
        {
            _cleanup = null;
            _menu.Calls.RemoveCategories(cleanup.Ped, cleanup.Categories);
            _menu.Calls.DressItems(cleanup.Ped, [cleanup.Item]);
        }
    }

    private void ResetDefaultOutfit() => WithPlayer(ped =>
    {
        uint character = CurrentCharacter() == Lucia ? Lucia : Jason;
        _dressed.Clear();
        _cleanup = null;
        if (_menu.Calls.Available)
        {
            _menu.Toast(_menu.Calls.DressItems(ped, []) == TaskResult.Complete
                ? "Restored default protagonist outfit" : "Failed to restore default outfit");
            return;
        }
        var context = new NativeOut<uint>(0);
        var made = C.Call(_GET_DEFAULT_OUTFIT_COLLECTION_FOR_PERSCHAR, character, 0u, context);
        uint id = made.UInt32;
        if (!made.Ok || made.Count < 1 || id == uint.MaxValue || (id & 0xFFFF) == 0xFFFF)
        {
            _menu.Toast("Default protagonist outfit unavailable");
            return;
        }
        bool ok = C.Call(FORCE_APPLY_OUTFIT_AND_OV_FROM_COLL, id, 0UL, ped, 0UL, 0UL, 0u).Bool;
        C.Call(RELEASE_OUTFIT_COLLECTION, id);
        _menu.Toast(ok ? "Restored default protagonist outfit" : "Failed to restore default outfit");
    });

    private const ulong _GET_DEFAULT_OUTFIT_COLLECTION_FOR_PERSCHAR = 0x9FB536C1F4096ED3;

    private void Wear(uint item, string label, bool quiet = false) => WithPlayer(ped =>
    {
        if (item is BodyMale or BodyFemale)
        {
            if (!quiet) _menu.Toast("Base body item stays equipped");
            return;
        }
        if (_menu.Calls.Available)
        {
            Dress(ped, item, label, quiet);
            return;
        }
        var closet = Reload();
        if (closet?.Find(item) is not { } owned)
        {
            if (!quiet)
                _menu.Toast(closet == null ? "Story wardrobe unavailable (switch to Jason or Lucia)"
                    : $"Not owned: {label} (equipping unowned items needs game calls)");
            return;
        }
        int category = Category(item);
        foreach (var other in closet.Items)
            if (other.Worn && other.Item != item && other.Item is not (BodyMale or BodyFemale) &&
                (owned.Slot != 0 && other.Slot == owned.Slot || Conflicts(category, Category(other.Item))))
                SetEquipped(closet.Inventory, other, false);
        if (!owned.Worn) SetEquipped(closet.Inventory, owned, true);
        ClearStoryOutfit(ped, closet.Male ? Jason : Lucia);
        Reload();
        if (!quiet) _menu.Toast("Equipped: " + label);
    });

    private void TakeOff(uint item, string label) => WithPlayer(ped =>
    {
        if (item is BodyMale or BodyFemale)
        {
            _menu.Toast("Base body item stays equipped");
            return;
        }
        var closet = Reload();
        TrackCharacter();
        if (_menu.Calls.Available)
        {
            int category = Category(item);
            var categories = new List<uint>();
            if (category >= 0) MetaPed.Own(category, categories);
            if (category >= 31 && categories.Count == 0)
            {
                _menu.Toast("Select another style to replace: " + label);
                return;
            }
            if (closet?.Find(item) is { Worn: true } worn) SetEquipped(closet.Inventory, worn, false);
            _cleanup = null;
            _dressed.Remove(item);
            bool removed = categories.Count > 0 &&
                _menu.Calls.RemoveCategories(ped, categories.ToArray()) == TaskResult.Complete;
            if (removed && Outfits.BaseParts)
            {
                // Upstream wardrobe_category_places: which of the two base layers the item covered.
                int slot = Category(item);
                bool top = slot is >= 0 and <= 3 or >= 6 and <= 9 or 29, bottom = slot is >= 7 and <= 14 or 29;
                if (top || bottom) _menu.Calls.EnsureBaseParts(ped, top, bottom);
            }
            Reload();
            _menu.Toast((removed ? "Unequipped: " : "Could not unequip: ") + label);
            return;
        }
        if (closet?.Find(item) is not { Worn: true } owned)
        {
            _menu.Toast(closet == null ? "Story wardrobe unavailable (switch to Jason or Lucia)" : "Not worn: " + label);
            return;
        }
        SetEquipped(closet.Inventory, owned, false);
        ClearStoryOutfit(ped, closet.Male ? Jason : Lucia);
        Reload();
        _menu.Toast("Unequipped: " + label);
    });

    private bool Fits(byte gender) => _allGenders || gender == 0 || (gender == 1) == (_closet?.Male ?? CurrentCharacter() != Lucia);

    private static string Label(WardrobeCatalogItem item)
    {
        var strings = Catalogs.WardrobeStrings;
        string label = item.NameIdx < strings.Count && strings[item.NameIdx].Length > 0 ? strings[item.NameIdx]
            : (Catalogs.WardrobeCategories[item.CategoryIdx].Name == "Outfits & Uniforms" ? "Outfit " : "Item ") +
              $"0x{item.ItemHash:X8}";
        return item.VariantIdx != 0 && item.VariantIdx < strings.Count ? $"{label} ({strings[item.VariantIdx]})" : label;
    }

    private void ItemRow(Page page, WardrobeCatalogItem item)
    {
        string label = Label(item);
        var owned = _closet?.Find(item.ItemHash);
        page.Action(label, $"Enter: equip | Right: remove (0x{item.ItemHash:X8}).", () => Wear(item.ItemHash, label),
            badge: owned?.Worn == true || _dressed.Contains(item.ItemHash) ? "[WORN]" : owned == null ? "" : "[OWNED]",
            secondary: () => TakeOff(item.ItemHash, label));
        page.Show(Picture.Clothing(item.ItemHash));
    }

    private void NamedRows(Page page)
    {
        page.Section("NAMED WARDROBE");
        page.Submenu($"Clothing Categories ({Catalogs.WardrobeCategories.Count(c => c.Group == 0)})",
            "Browse named clothing by category.", "wardrobe_clothing");
        page.Submenu($"Hair & Body Categories ({Catalogs.WardrobeCategories.Count(c => c.Group != 0)})",
            "Browse hair, beards, makeup and body items.", "wardrobe_hair_body");
        page.Submenu("Search All Wardrobe Items", "Search every named wardrobe item.", "wardrobe_all");
        page.Toggle("Show All Genders", "Show items for both protagonists.", () => _allGenders, v => _allGenders = v);
        page.Action("Refresh Wardrobe Inventory", "Read the owned and worn items of the current protagonist.",
            RefreshInventory, badge: _closet == null ? "SYNC" : $"{_closet.Items.Count} owned");
    }

    private void Categories(Page page, bool clothing)
    {
        for (int i = 0; i < Catalogs.WardrobeCategories.Count; i++)
            if ((Catalogs.WardrobeCategories[i].Group == 0) == clothing)
                page.Submenu(Catalogs.WardrobeCategories[i].Name, "Browse this category.", $"wardrobe_cat_{i}");
    }

    private void CategoryPage(Page page, string suffix)
    {
        if (!int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out int index) ||
            index >= Catalogs.WardrobeCategories.Count)
        {
            page.Status(() => "Invalid wardrobe category (Press Back)");
            return;
        }
        Reload();
        foreach (var item in Catalogs.WardrobeItems)
            if (item.CategoryIdx == index && Fits(item.Gender))
                ItemRow(page, item);
    }

    private void AllItems(Page page, string _)
    {
        Reload();
        foreach (var item in Catalogs.WardrobeItems)
            if (Fits(item.Gender))
                ItemRow(page, item);
    }

    private void RandomRows(Page page)
    {
        page.Section("RANDOMIZE OUTFIT");
        page.Action("Randomize Outfit", "Equip one random item per unlocked slot.", () => Randomize(0x7F), badge: "ROLL");
        page.Choice("Randomize Slot", "Equip a random item in one slot.", SlotNames,
            () => _randomSlot, v => _randomSlot = v);
        page.Action("Randomize Selected Slot", "Equip a random item in the slot chosen above.",
            () => Randomize(1 << _randomSlot), badge: "ROLL");
        for (int i = 0; i < SlotNames.Length; i++)
        {
            int bit = 1 << i;
            page.Toggle($"Lock {SlotNames[i]}", "Keep this slot when randomizing.", () => (_locks & bit) != 0,
                on => _locks = on ? _locks | bit : _locks & ~bit);
        }
    }

    private void Randomize(int slots)
    {
        if ((slots & ~_locks) == 0)
        {
            _menu.Toast("Random outfit: slot(s) locked");
            return;
        }
        var closet = Reload();
        bool dress = _menu.Calls.Available;
        if (closet == null && !dress)
        {
            _menu.Toast("Story wardrobe inventory unavailable (switch back to Jason/Lucia)");
            return;
        }
        TrackCharacter();
        _toEquip.Clear();
        // Game calls can dress any item; without them only owned ones.
        var pool = dress ? Catalogs.WardrobeItems.Where(i => closet?.Find(i.ItemHash)?.Worn != true && !_dressed.Contains(i.ItemHash))
                .Select(i => i.ItemHash).Distinct().ToArray()
            : closet!.Items.Where(i => !i.Worn).Select(i => i.Item).ToArray();
        var picked = new List<int>();
        for (int slot = 0; slot < SlotNames.Length; slot++)
        {
            if ((slots & ~_locks & 1 << slot) == 0) continue;
            var candidates = pool.Where(i => i != _lastPick[slot] &&
                ByItem.Value.TryGetValue(i, out var entry) && SlotCategories[slot].Contains(entry.CategoryIdx) &&
                Fits(entry.Gender) && !picked.Any(c => Conflicts(c, entry.CategoryIdx))).ToArray();
            if (candidates.Length == 0) continue;
            uint item = candidates[System.Random.Shared.Next(candidates.Length)];
            _lastPick[slot] = item;
            picked.Add(Category(item));
            _toEquip.Enqueue(item);
        }
        _equipWait = 0;
        _menu.Toast(_toEquip.Count == 0 ? "Random outfit: no other items for this slot"
            : $"Random outfit: equipping {_toEquip.Count} item(s)...");
    }

    private void TickRandom()
    {
        if (_toEquip.Count == 0 || _cleanup != null) return;
        if (_equipWait > 0)
        {
            --_equipWait;
            return;
        }
        Wear(_toEquip.Dequeue(), "", quiet: true);
        _equipWait = 2;
    }

    private static readonly WardrobeTagEntry AllClothes = new(ViseContext.Joaat("all_clothes"), "all_clothes",
        "All Clothes", "");

    private void StripPage(Page page, string _)
    {
        page.Action("Remove All Clothes",
            "Removes all worn clothing slots in one step while keeping or adding the modeled base anatomy parts.",
            () => Strip(AllClothes), badge: "ALL");
        page.Toggle("Default to Modeled Base Parts",
            "Keeps existing anatomy parts and gives stripped top and bottom slots the modeled base parts, not blank geometry.",
            () => Outfits.BaseParts, v =>
            {
                Outfits.BaseParts = v;
                _menu.Toast("Strip clothes: Default to modeled base parts " + (v ? "ON" : "OFF"));
            });
        foreach (var tag in Catalogs.WardrobeStripTags)
            page.Action("Remove " + tag.DisplayName, $"{tag.Description} [0x{tag.TagHash:X8}]",
                () => Strip(tag), badge: tag.TagName);
    }

    private static bool Matches(string tag, int category) => tag switch
    {
        "all_clothes" => category is >= 0 and <= 30,
        "outfits" => FullBody(category),
        "hats" => category is 17 or 18,
        "eyewear" => category == 20,
        "masks" => category == 19,
        "shirts_full" => category is >= 0 and <= 3 or 6,
        "coats" => category is 4 or 5,
        "pants" => category is >= 10 and <= 14,
        "boots" => category is 15 or 16,
        "accessories" => category is 21 or >= 26 and <= 28,
        "jewelry" => category is >= 22 and <= 25,
        _ => false,
    };

    private void Strip(WardrobeTagEntry tag) => WithPlayer(ped =>
    {
        string name = tag.TagName;
        var outfits = Outfits;
        if (outfits.Busy)
        {
            _menu.Toast("Another outfit request is still pending");
            return;
        }
        TrackCharacter();
        _cleanup = null;
        _dressed.RemoveWhere(item => Matches(name, Category(item)));
        bool hats = name is "hats" or "all_clothes", eyewear = name is "eyewear" or "all_clothes";
        bool knocked = hats || eyewear;
        if (knocked) C.Call(KNOCK_OFF_PED_PROP, ped, 0UL, hats, eyewear, hats);
        var closet = Reload();
        if (closet == null && !_menu.Calls.Available)
        {
            _menu.Toast(knocked ? $"Removed {tag.DisplayName} props" : "Story wardrobe unavailable (switch to Jason or Lucia)");
            return;
        }
        bool fullBody = name is "outfits" or "shirts_full" or "pants" or "all_clothes";
        var worn = closet?.Items.Where(i => i.Worn && i.Item is not (BodyMale or BodyFemale) &&
            (Matches(name, Category(i.Item)) || fullBody && FullBody(Category(i.Item)))).ToList() ?? [];
        if (closet != null)
        {
            foreach (var item in worn) SetEquipped(closet.Inventory, item, false);
            if (worn.Count > 0 || fullBody) ClearStoryOutfit(ped, closet.Male ? Jason : Lucia);
            Reload();
        }
        int count = worn.Count;
        if (_menu.Calls.Available)
        {
            outfits.Strip(ped, tag.TagHash, outfits.BaseParts,
                applied => { if (!applied) _menu.Toast("Outfit request not applied: " + tag.DisplayName); },
                out _, out var strip);
            knocked |= strip.KnockedProps;
            count += (int)strip.Removed;
            if (count == 0 && !knocked && strip.BasePartsApplied > 0)
            {
                _menu.Toast("Applied modeled base parts for " + tag.DisplayName);
                return;
            }
        }
        _menu.Toast(count > 0 || knocked ? $"Removed {tag.DisplayName} ({count} item(s))"
            : $"Nothing to remove for {tag.DisplayName}");
    });
}
