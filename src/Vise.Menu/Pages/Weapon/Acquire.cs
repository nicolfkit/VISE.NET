using System.Runtime.CompilerServices;
using Vise;
using ViseMenu.Data;
using ViseMenu.Framework;
using ViseMenu.Previews;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Weapon;

internal readonly record struct LoadoutWeapon(uint Key, string Name, uint Ammo, Attachment[]? Attachments = null);
internal sealed record Kit(string Name, string Help, LoadoutWeapon[] Weapons);

// Acquiring weapons one at a time through the inventory task, plus the catalogs, kits and loadouts.
internal sealed partial class WeaponArea
{
    private const uint CoilShocker = 4119978453;
    private static readonly ConditionalWeakTable<Menu, WeaponArea> Areas = [];

    // Null when the game calls are unavailable.
    internal static WeaponArea? Acquirer(Menu menu) =>
        menu.Calls.Available && Areas.TryGetValue(menu, out var area) ? area : null;

    private static readonly Kit[] Kits =
    [
        new("Vice Starter Kit", "Balanced street loadout: Klose K17, Vom Feuer VF5 SMG, Girardi AZ1200 shotgun, and Combat Knife.",
            [new(0x5875B5DC, "Klose K17", 120), new(0x9B877501, "Vom Feuer VF5", 250),
                new(0x2E40179C, "Girardi AZ1200", 80), new(0x4969611C, "Combat Knife", 1)]),
        new("Tactical Assault Kit", "Precision combat kit: Duke 556, Hillinger M306 TMR, Klose K17 MCD, and Frag Grenades.",
            [new(0x298D4E30, "Duke 556", 240), new(0xCF339C0D, "Hillinger M306 TMR", 180),
                new(0x58A6DAA2, "Klose K17 MCD", 150), new(0xC24E18BF, "Frag Grenade", 10)]),
        new("Heavy Chaos Kit", "Maximum firepower: AdB M350 Combat MG, Hauners H-AT RPG, Deever Tech GLR40, and Sticky Bombs.",
            [new(0xD1882243, "AdB M350 Combat MG", 300), new(0x1FEF3CBD, "Hauners H-AT RPG", 20),
                new(0x7115D13A, "Deever Tech GLR40", 20), new(0x25EAE03C, "Sticky Bomb", 10)]),
        new("Stealth Kit", "Covert recon kit: Schlamm DRX pistol, AdB PD-90 SMG, Fairview FF-SR sniper, and Flash Grenades.",
            [new(0x9FCAD864, "Schlamm DRX", 120), new(0x78F78BAD, "AdB PD-90", 250),
                new(0x2F824957, "Fairview FF-SR", 60), new(0x82ACE2D4, "Flash Grenade", 10)])
    ];

    private static readonly Kit[] LoadoutPresets =
    [
        new("Street Starter", "Everyday Leonida loadout: Klose K17, Vom Feuer VF5, Girardi AZ1200, Combat Knife, and Molotovs.",
            [new(0x5875B5DC, "Klose K17", 120), new(0x9B877501, "Vom Feuer VF5", 250),
                new(0x2E40179C, "Girardi AZ1200", 80), new(0x4969611C, "Combat Knife", 1),
                new(0x517AB3F0, "Molotov", 10)]),
        new("Tactical SWAT", "Breach & clear loadout: Duke 556, Goodwin Comshot 12, Klose K17 MCD, Baton, and Flash Grenades.",
            [new(0x298D4E30, "Duke 556", 240), new(0x8A47693C, "Goodwin Comshot 12", 80),
                new(0x58A6DAA2, "Klose K17 MCD", 150), new(0x304358ED, "Baton", 1), new(0x82ACE2D4, "Flash Grenade", 10)]),
        new("Heavy Firepower", "All-out firepower: AdB M350 Combat MG, Hauners H-AT RPG, Wortham WCR1, Sledgehammer, and Sticky Bombs.",
            [new(0xD1882243, "AdB M350 Combat MG", 300), new(0x1FEF3CBD, "Hauners H-AT RPG", 20),
                new(0x40C2BFB8, "Wortham WCR1", 90), new(0x027DF103, "Sledgehammer", 1), new(0x25EAE03C, "Sticky Bomb", 10)]),
        new("Stealth Ops", "Silent recon loadout: Fairview FF-SR, AdB PD-90, Schlamm DRX, Hunting Knife, and Flash Grenades.",
            [new(0x2F824957, "Fairview FF-SR", 60), new(0x78F78BAD, "AdB PD-90", 250),
                new(0x9FCAD864, "Schlamm DRX", 120), new(0x6B992EEE, "Hunting Knife", 1),
                new(0x82ACE2D4, "Flash Grenade", 10)])
    ];

    private readonly Queue<LoadoutWeapon> _wanted = new();
    private LoadoutWeapon? _acquiring;
    private NativeHandle _acquirePed;
    private ulong _giveTicket;
    private double _acquireElapsed;
    private bool _submitted;
    private string _kitName = "";
    private int _kitSize, _kitDone;
    private bool _clearSlots = true;
    private LoadoutWeapon[] _saved = [];
    private uint _savedActive;

    private void RegisterAcquire()
    {
        Areas.AddOrUpdate(_menu, this);
        if (!_menu.Calls.Available) return;
        _menu.Dynamic("weap_customize", "CUSTOMIZE WEAPON", (page, _) => BuildCustomizer(page));
        _menu.Dynamic("weap_give", "ACQUIRE / EQUIP", (page, _) => BuildGive(page));
        _menu.Dynamic("weap_loadouts", "WEAPON LOADOUT PRESETS", (page, _) => BuildLoadouts(page));
        _menu.Dynamic("weap_cat_variants", "UNIQUE VARIANTS", (page, _) => BuildVariants(page));
        _menu.Dynamic("weap_cat_unused", "HIDDEN & UNUSED", (page, _) => BuildUnused(page));
        foreach (var category in Catalogs.WeaponCategories)
            _menu.Dynamic(category.Id, category.Subtitle, (page, _) => BuildWeapons(page, category.Id));
    }

    private void WeaponRows(Page page)
    {
        if (!_menu.Calls.Available) return;
        page.Submenu("Acquire / Equip Weapon", "Pick one weapon from the catalog.", "weap_give");
        CustomizerRow(page);
        page.Submenu("Weapon Loadout Presets",
            _saved.Length > 0 ? $"4 presets and your saved loadout ({_saved.Length} weapons)." : "4 presets and a saved loadout.",
            "weap_loadouts");
        page.Section("WEAPON KITS");
        foreach (var kit in Kits)
            page.Action(kit.Name, kit.Help, () => Acquire(kit.Name, kit.Weapons), badge: "4 Weapons");
    }

    private bool Acquiring => _acquiring != null || _wanted.Count > 0;

    // Before the carried weapons change: drops the queued weapons and attachments. False when the game
    // still holds a give request, which could deliver afterwards.
    internal bool ReleaseWeapons()
    {
        if (_giveTicket != 0 && _menu.Calls.Poll(_giveTicket, out _) == TaskResult.Pending)
        {
            _menu.Toast("Weapon request already pending");
            return false;
        }
        CancelAcquire();
        _jobs.Clear();
        _removals.Clear();
        return true;
    }

    // One weapon when name is empty, else a named set that reports once at the end.
    internal bool Acquire(string name, params LoadoutWeapon[] weapons)
    {
        if (Acquiring)
        {
            _menu.Toast("Weapon request already pending");
            return false;
        }
        var ped = _menu.Player();
        if (!ped.IsValid || weapons.Length == 0)
        {
            _menu.Toast("Player or natives unavailable");
            return false;
        }
        // A set replaces what is being restored. A single weapon without parts drops its own.
        if (name.Length > 0) _jobs.Clear();
        else if (weapons[0].Attachments is not { Length: > 0 }) _jobs.RemoveAll(j => j.Weapon == weapons[0].Key);
        foreach (var job in _jobs) job.Reselect = false;
        (_acquirePed, _kitName, _kitSize, _kitDone) = (ped, name, weapons.Length, 0);
        foreach (var weapon in weapons) _wanted.Enqueue(weapon);
        NextWeapon();
        return true;
    }

    private void Say(string message)
    {
        if (_kitName.Length == 0) _menu.Toast(message);
    }

    private void Equip(NativeHandle ped, uint key)
    {
        Context.Call(SET_CURRENT_PED_WEAPON, ped, key, true, 0, false, false, 4);
        Request(ped, key);
    }

    internal void Reattach(NativeHandle ped, LoadoutWeapon weapon)
    {
        if (weapon.Attachments is { Length: > 0 } parts) Restore(ped, weapon.Key, weapon.Name, parts, true);
    }

    private void Finished(bool ok)
    {
        _acquiring = null;
        if (ok) _kitDone++;
        if (_wanted.Count > 0)
        {
            NextWeapon();
            return;
        }
        if (_kitName.Length > 0)
            _menu.Toast(_kitDone == _kitSize ? $"Loadout ready: {_kitName} ({_kitSize} weapons)"
                : "Loadout processed: " + _kitName);
        _menu.Refresh();
    }

    private void NextWeapon()
    {
        var weapon = _wanted.Dequeue();
        if (!Context.Call(IS_WEAPON_VALID, weapon.Key).Bool)
        {
            Say("Weapon not loaded in build: " + weapon.Name);
            Finished(false);
            return;
        }
        if (Owns(_acquirePed, weapon.Key))
        {
            Equip(_acquirePed, weapon.Key);
            Reattach(_acquirePed, weapon);
            Say((weapon.Key == CoilShocker ? "Equip requested for " : "Equipped ") + weapon.Name);
            Finished(true);
            return;
        }
        (_acquiring, _acquireElapsed, _submitted, _giveTicket) = (weapon, 0, false, 0);
        Say($"Acquiring {weapon.Name}...");
        Give(weapon);
    }

    private void Give(LoadoutWeapon weapon)
    {
        var result = _menu.Calls.GiveItem(_acquirePed, weapon.Key, 1, GiveFit.SwapRemove, out _giveTicket);
        if (result == TaskResult.Retry && _acquireElapsed < 4) return;
        if (result == TaskResult.Pending && _giveTicket != 0) return;
        // Without the give task, ask the inventory directly.
        _giveTicket = 0;
        result = _menu.Calls.AcquireWeapon(_acquirePed, weapon.Key, weapon.Ammo);
        if (result == TaskResult.Complete) _submitted = true;
        else
        {
            Say(result == TaskResult.Unavailable ? "Weapon inventory bridge unavailable"
                : $"Inventory rejected {weapon.Name} (slots full?)");
            Finished(false);
        }
    }

    private void TickAcquire(double seconds)
    {
        if (_acquiring is not { } weapon) return;
        var ped = _menu.Player();
        if (ped != _acquirePed)
        {
            CancelAcquire();
            return;
        }
        _acquireElapsed += seconds;
        if (!_submitted && _giveTicket == 0)
        {
            Give(weapon);
            return;
        }
        if (_giveTicket != 0)
        {
            var status = _menu.Calls.Poll(_giveTicket, out _);
            if (status == TaskResult.Pending)
            {
                if (_acquireElapsed < 10) return;
                _menu.Calls.Retire(_giveTicket);
                status = TaskResult.Failed;
            }
            _giveTicket = 0;
            if (status != TaskResult.Complete)
            {
                Say("Inventory rejected " + weapon.Name);
                Finished(false);
                return;
            }
            (_submitted, _acquireElapsed) = (true, 0);
        }
        if (Owns(ped, weapon.Key))
        {
            Equip(ped, weapon.Key);
            Reattach(ped, weapon);
            Say(weapon.Key == CoilShocker ? "Acquired Coil Shocker. Equip requested." : "Acquired & equipped " + weapon.Name);
            Finished(true);
        }
        else if (_acquireElapsed >= 4)
        {
            Say($"Inventory did not confirm {weapon.Name} (slot full?)");
            Finished(false);
        }
    }

    private void CancelAcquire()
    {
        if (_giveTicket != 0) _menu.Calls.Retire(_giveTicket);
        _giveTicket = 0;
        _acquiring = null;
        _wanted.Clear();
    }

    private void BuildGive(Page page)
    {
        page.Section($"ACQUIRE / EQUIP ({Catalogs.WeaponCatalog.Count})");
        page.Section("SELECT ONE WEAPON AT A TIME");
        foreach (var category in Catalogs.WeaponCategories)
            page.Submenu($"{category.Label} ({Catalogs.WeaponCatalog.Count(w => w.Category == category.Id)})",
                "Acquire or equip from this class.", category.Id);
        page.Section("CATALOG ONLY");
        page.Submenu($"Unique Variants ({Catalogs.ExtraVariants.Count})",
            "Browse the game's variant names with base icons. Preview only.", "weap_cat_variants");
        page.Submenu($"Hidden & Unused ({Catalogs.ExtraUnused.Count})",
            "Catalog names only. These entries have no matching picture.", "weap_cat_unused");
    }

    private void BuildWeapons(Page page, string category)
    {
        page.Action("Filter Catalog", "Search names in this list.", _menu.Search);
        foreach (var weapon in Catalogs.WeaponCatalog)
        {
            if (weapon.Category != category) continue;
            page.Action(weapon.Display, weapon.Key == CoilShocker
                    ? "Requests the Coil Shocker (taser). The game may reject giving or equipping it for this character."
                    : $"Acquires (or equips if owned) '{weapon.Display}' through the inventory.",
                () => Acquire("", new LoadoutWeapon(weapon.Key, weapon.Display, weapon.DefaultAmmo)),
                badge: $"0x{weapon.Key:X8}");
            page.Show(Picture.InventoryIcon(weapon.Key));
        }
    }

    private void BuildVariants(Page page)
    {
        page.Action("Filter Catalog", "Search names in this list.", _menu.Search);
        foreach (var variant in Catalogs.ExtraVariants)
        {
            page.Action(variant.Name, "Preview only. The game provides an icon for the base item.", () => { });
            page.Show(Picture.InventoryIcon(variant.Base) with { Badge = "BASE ICON" });
        }
    }

    private void BuildUnused(Page page)
    {
        page.Action("Filter Catalog", "Search names in this list.", _menu.Search);
        foreach (string name in Catalogs.ExtraUnused)
            page.Action(name, "Catalog only. Unavailable in this menu.", () => { });
    }

    private void ClearSlots()
    {
        var ped = _menu.Player();
        if (!_clearSlots || !ped.IsValid) return;
        for (int category = 1; category <= 3; category++)
            Context.Call(REMOVE_ALL_PED_WEAPONS_OF_CATEGORY, ped, category);
    }

    private void SaveLoadout()
    {
        var ped = _menu.Player();
        if (!ped.IsValid) return;
        uint active = CurrentWeapon(ped);
        var found = Catalogs.WeaponCatalog.Where(w => Context.Call(IS_PED_CARRYING_WEAPON, ped, w.Key).Bool).ToList();
        if (found.Count == 0)
            found = Catalogs.WeaponCatalog.Where(w => Context.Call(HAS_PED_GOT_WEAPON, ped, w.Key, 0, false).Bool).ToList();
        // The held weapon always makes the cut.
        var saved = found.OrderByDescending(w => w.Key == active).Take(6)
            .Select(w => new LoadoutWeapon(w.Key, w.Display, w.DefaultAmmo, CaptureParts(ped, w.Key))).ToArray();
        if (saved.Length == 0)
        {
            _menu.Toast("No carried verified weapons found to save");
            return;
        }
        (_saved, _savedActive) = (saved, active);
        _menu.Toast($"Saved weapon loadout ({saved.Length} weapons)");
    }

    private void BuildLoadouts(Page page)
    {
        page.Section("1-CLICK WEAPON LOADOUTS");
        foreach (var preset in LoadoutPresets)
            page.Action(preset.Name, preset.Help, () =>
            {
                if (Acquiring) _menu.Toast("Weapon request already pending");
                else if (ReleaseWeapons())
                {
                    ClearSlots();
                    Acquire(preset.Name, preset.Weapons);
                }
            }, badge: $"{preset.Weapons.Length} Weapons");
        page.Section("CUSTOM WEAPON LOADOUT");
        page.Action("Save Current Loadout", "Remembers up to 6 carried weapons until the menu unloads.", SaveLoadout);
        page.Action("Apply Saved Loadout", "Acquires the saved weapons, the held one last.", () =>
        {
            if (_saved.Length == 0) _menu.Toast("No saved weapon loadout yet");
            else if (Acquiring) _menu.Toast("Weapon request already pending");
            else if (ReleaseWeapons())
            {
                ClearSlots();
                Acquire("Saved Loadout", _saved.OrderBy(w => w.Key == _savedActive).ToArray());
            }
        });
        page.Action("Clear Saved Loadout", "Forgets the saved weapons.", () =>
        {
            (_saved, _savedActive) = ([], 0);
            _menu.Toast("Saved weapon loadout cleared");
        });
        page.Section("OPTIONS");
        page.Toggle("Clear Existing Slots Before Loadout", "Removes carried weapons before applying a loadout.",
            () => _clearSlots, v => _clearSlots = v);
    }
}
