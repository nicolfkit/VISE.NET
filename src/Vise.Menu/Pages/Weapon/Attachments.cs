using System.Runtime.InteropServices;
using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Weapon;

// Customize Current Weapon, and putting attachments back on weapons a loadout gives again. Port of
// upstream's WeaponAttachmentRestorer.
internal sealed partial class WeaponArea
{
    // The game's transaction pool is small.
    private const int TransactionsPerTick = 4, JobTicks = 90;

    private sealed class Part(Attachment spec)
    {
        internal readonly Attachment Spec = spec;
        internal bool Submitted, Done;
    }

    private sealed class Job(NativeHandle ped, uint weapon, string name)
    {
        internal readonly NativeHandle Ped = ped;
        internal readonly uint Weapon = weapon;
        internal readonly string Name = name;
        internal readonly List<Part> Parts = [];
        internal bool Reselect;
        internal int Ticks = JobTicks;
    }

    // A removed item whose add may still arrive.
    private sealed class Removal(NativeHandle ped, uint weapon, uint item)
    {
        internal readonly NativeHandle Ped = ped;
        internal readonly uint Weapon = weapon, Item = item;
        internal int Ticks = JobTicks;
    }

    private readonly List<Job> _jobs = [];
    private readonly List<Removal> _removals = [];
    private WeaponCustomizer? _customizer;
    private double _rescan = -1;

    private int InventoryId(NativeHandle ped) => Context.Call(INVENTORY_GET_INVENTORY_ID_FROM_PED, ped).Int32;

    private Attachment[] CaptureParts(NativeHandle ped, uint weapon) =>
        _menu.Calls.CaptureAttachments(ped, weapon, CurrentWeapon(ped) == weapon) is { } found
            ? AttachmentLogic.Sanitize(weapon, found) : [];

    private void Restore(NativeHandle ped, uint weapon, string name, IReadOnlyList<Attachment> parts, bool reselect)
    {
        var wanted = AttachmentLogic.Sanitize(weapon, parts);
        if (wanted.Length == 0) return;
        _removals.RemoveAll(r => r.Weapon == weapon && wanted.Any(a => a.Item == r.Item));
        var job = _jobs.Find(j => j.Ped == ped && j.Weapon == weapon);
        if (job == null) _jobs.Add(job = new(ped, weapon, name));
        foreach (var a in wanted)
        {
            job.Parts.RemoveAll(p => p.Spec.Item == a.Item ||
                AttachmentLogic.SpecificSlot(a.Slot) && p.Spec.Slot == a.Slot);
            job.Parts.Add(new(a));
        }
        job.Reselect |= reselect;
        job.Ticks = JobTicks;
    }

    // Queues one attachment to come off, also if a pending add delivers it later. The transaction
    // counts against the tick's budget like any other.
    private bool Remove(NativeHandle ped, uint weapon, NativeHandle guid, uint item)
    {
        bool pending = false;
        foreach (var job in _jobs.Where(j => j.Ped == ped && j.Weapon == weapon))
            foreach (var part in job.Parts.Where(p => p.Spec.Item == item && !p.Done).ToArray())
            {
                pending |= part.Submitted;
                job.Parts.Remove(part);
            }
        int inventory = InventoryId(ped);
        bool owned = guid != default && _menu.Calls.FindChild(inventory, guid, item) != null;
        bool unmounted = _menu.Calls.WeaponComponents(ped, inventory, guid, CurrentWeapon(ped) == weapon, false, [item]);
        _removals.RemoveAll(r => r.Ped == ped && r.Weapon == weapon && r.Item == item);
        _removals.Add(new(ped, weapon, item));
        return owned || unmounted || pending;
    }

    private void TickAttachments(double seconds)
    {
        if (_rescan > 0 && (_rescan -= seconds) <= 0) Scan();
        if (_jobs.Count == 0 && _removals.Count == 0) return;
        int budget = TransactionsPerTick;
        TickRemovals(ref budget);
        for (int j = 0; j < _jobs.Count; j++)
        {
            var job = _jobs[j];
            // A job never moves to another character.
            if (!_menu.Exists(job.Ped))
            {
                _jobs.RemoveAt(j--);
                continue;
            }
            int inventory = InventoryId(job.Ped);
            bool current = CurrentWeapon(job.Ped) == job.Weapon;
            bool expired = --job.Ticks <= 0;
            var guid = inventory is 0 or -1 ? null : _menu.Calls.WeaponGuid(job.Ped, inventory, job.Weapon, current);
            if (guid is { } weapon)
                foreach (var part in job.Parts.Where(p => !p.Done))
                {
                    var child = _menu.Calls.FindChild(inventory, weapon, part.Spec.Item);
                    if (child is { Worn: true })
                    {
                        part.Done = true;
                        continue;
                    }
                    if (budget == 0) break;
                    if (child is { } owned)
                    {
                        budget--;
                        part.Done = _menu.Calls.EquipItem(inventory, owned.Guid, true);
                    }
                    else if (!part.Submitted)
                    {
                        budget--;
                        part.Submitted = _menu.Calls.AddAttachment(job.Ped,
                            _menu.Calls.AttachParent(inventory, weapon, part.Spec.Item), part.Spec.Item, part.Spec.Slot);
                    }
                }
            bool done = job.Parts.TrueForAll(p => p.Done);
            if (!done && !expired) continue;
            _jobs.RemoveAt(j--);
            Mount(job, inventory, guid ?? default, done);
            if (_menu.Open && _menu.CurrentPage == "weap_customize") _rescan = .35;
        }
    }

    // Brings the weapon object in line with the inventory.
    private void Mount(Job job, int inventory, NativeHandle guid, bool done)
    {
        var items = job.Parts.Select(p => p.Spec.Item).ToArray();
        if (items.Length == 0) return;
        if (guid != default && (job.Reselect || CurrentWeapon(job.Ped) == job.Weapon)) Select(job.Ped, guid);
        bool mounted = _menu.Calls.WeaponComponents(job.Ped, inventory, guid, CurrentWeapon(job.Ped) == job.Weapon,
            true, items);
        if (!done && !mounted) _menu.Toast("Could not restore attachments: " + job.Name);
        else Request(job.Ped, job.Weapon);
    }

    private unsafe void Select(NativeHandle ped, NativeHandle guid)
    {
        byte* storage = stackalloc byte[32 + 15];
        var aligned = (NativeHandle*)(((nuint)storage + 15) & ~(nuint)15);
        aligned[0] = guid;
        aligned[1] = default;
        Context.Call(SET_CURRENT_PED_WEAPON_BY_GUID, ped, (ulong)aligned, true, 0, false, false, 4);
    }

    private void TickRemovals(ref int budget)
    {
        for (int i = 0; i < _removals.Count; i++)
        {
            var removal = _removals[i];
            if (--removal.Ticks <= 0 || !_menu.Exists(removal.Ped))
            {
                _removals.RemoveAt(i--);
                continue;
            }
            int inventory = InventoryId(removal.Ped);
            bool current = CurrentWeapon(removal.Ped) == removal.Weapon;
            if (inventory is 0 or -1 ||
                _menu.Calls.WeaponGuid(removal.Ped, inventory, removal.Weapon, current) is not { } weapon ||
                _menu.Calls.FindChild(inventory, weapon, removal.Item) is not { } child) continue;
            if (child.Worn)
            {
                if (budget == 0) continue;
                budget--;
                if (!_menu.Calls.EquipItem(inventory, child.Guid, false)) continue;
            }
            _menu.Calls.WeaponComponents(removal.Ped, inventory, weapon, current, false, [removal.Item]);
            _removals.RemoveAt(i--);
        }
    }

    private void CancelAttachments()
    {
        _jobs.Clear();
        _removals.Clear();
        _customizer = null;
        _rescan = -1;
    }

    private void Scan()
    {
        _rescan = -1;
        var ped = _menu.Player();
        _customizer = ped.IsValid ? _menu.Calls.Customizer(ped) : null;
        if (_menu.Open && _menu.CurrentPage == "weap_customize") _menu.Refresh();
    }

    private void CustomizerRow(Page page)
    {
        page.Submenu("Customize Current Weapon", "Add or remove the attachments of the weapon in your hands.",
            "weap_customize");
    }

    private void BuildCustomizer(Page page)
    {
        var ped = _menu.Player();
        uint held = ped.IsValid ? CurrentWeapon(ped) : 0;
        if (_customizer?.Key != held) _customizer = ped.IsValid ? _menu.Calls.Customizer(ped) : null;
        if (_customizer is not { } snapshot || snapshot.Key is 0 or 0x5595784F or 0xA2719263)
        {
            page.Section("NO FIREARM");
            page.Action("Rescan Weapon", "Equip a firearm, then scan compatible mods.", Scan);
            page.Submenu("Acquire / Equip Weapon", "Equip a firearm first, then return to customize.", "weap_give");
            return;
        }
        string name = AttachmentLogic.Label(snapshot.Name, 18) is { Length: > 0 } label ? label : "Weapon";
        int active = snapshot.Mods.Count(m => m.Active);
        page.Action("Filter Mods", "Search mods by name or category.", _menu.Search);
        page.Section("ACTIONS");
        page.Action("Strip All", $"Remove all active mods from {name}.", () => StripWeapon(snapshot.Key),
            badge: active > 0 ? active + " ON" : "Stock");
        page.Action("Refresh List", $"Re-scan mods on {name}.", () =>
        {
            Scan();
            _menu.Toast("Refreshed weapon mods");
        });
        if (snapshot.Mods.Length == 0)
        {
            page.Section("MODS");
            page.Action("No Mods Available", "This weapon has no customizable mod slots.", () => { });
            return;
        }
        var groups = snapshot.Mods.GroupBy(m => (m.Category, Title: AttachmentLogic.CategoryName(m)))
            .OrderBy(g => AttachmentLogic.Rank(g.Key.Category, g.Key.Title, g.First().Slot));
        foreach (var group in groups)
        {
            page.Section($"{group.Key.Title} ({group.Count()})");
            foreach (var mod in group)
            {
                string title = AttachmentLogic.ModName(mod);
                page.Toggle(title, $"Toggle {title} on {name}. Replaces conflicting slot parts.",
                    () => Shown(mod.Item), on => ToggleMod(snapshot.Key, mod.Item, mod.Slot, title, on));
            }
        }
    }

    private bool Shown(uint item) => _customizer?.Mods.FirstOrDefault(m => m.Item == item)?.Active == true;

    // Reads the weapon again before changing it, so nothing goes to another gun.
    private (NativeHandle Ped, WeaponCustomizer Weapon)? Fresh(uint expected)
    {
        var ped = _menu.Player();
        var snapshot = ped.IsValid ? _menu.Calls.Customizer(ped) : null;
        _customizer = snapshot;
        if (snapshot == null) _menu.Toast("Hold a firearm to customize attachments");
        else if (snapshot.Key != expected) _menu.Toast("Weapon changed, list refreshed");
        else return (ped, snapshot);
        return null;
    }

    private void Mark(Func<WeaponMod, WeaponMod> change)
    {
        if (_customizer is { } c) _customizer = c with { Mods = c.Mods.Select(change).ToArray() };
    }

    private void ToggleMod(uint weapon, uint item, uint slot, string title, bool on)
    {
        if (Fresh(weapon) is not var (ped, snapshot)) return;
        if (on)
        {
            foreach (var other in AttachmentLogic.Conflicts(snapshot.Mods, item, slot).ToArray())
                Remove(ped, weapon, snapshot.Guid, other.Item);
            Restore(ped, weapon, snapshot.Name, [new(item, slot)], false);
            _menu.Calls.WeaponComponents(ped, InventoryId(ped), snapshot.Guid, true, true, [item]);
            // Shown as on while the add runs. The list is read again when the job ends.
            Mark(m => m.Item == item ? m with { Worn = true, Mounted = true }
                : AttachmentLogic.SpecificSlot(slot) && m.Slot == slot ? m with { Worn = false, Mounted = false } : m);
            _menu.Toast("Equipped: " + title);
        }
        else if (Remove(ped, weapon, snapshot.Guid, item))
        {
            Mark(m => m.Item == item ? m with { Worn = false, Mounted = false } : m);
            _menu.Toast("Removed: " + title);
            _rescan = .35;
        }
        else _menu.Toast("Could not remove: " + title);
    }

    private void StripWeapon(uint weapon)
    {
        if (Fresh(weapon) is not var (ped, snapshot)) return;
        _jobs.RemoveAll(j => j.Ped == ped && j.Weapon == weapon);
        var active = snapshot.Mods.Where(m => m.Active).ToArray();
        int removed = active.Count(m => Remove(ped, weapon, snapshot.Guid, m.Item));
        Mark(m => m with { Worn = false, Mounted = false });
        _menu.Toast(active.Length == 0 ? "Weapon is already stock"
            : removed == active.Length ? "Removed all attachments" : $"Removed {removed} of {active.Length} attachments");
        _rescan = .35;
        _menu.Refresh();
    }
}
