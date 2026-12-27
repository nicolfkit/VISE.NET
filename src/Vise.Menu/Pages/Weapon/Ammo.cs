using Vise;
using ViseMenu.Data;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Weapon;

// Port of the AmmoRefills state machine: top up reserve, then the magazine, over up to 30 ticks.
internal sealed partial class WeaponArea
{
    private sealed class Refill(uint key)
    {
        internal readonly uint Key = key;
        internal readonly NativeOut<NativeHandle> Guid = new();
        internal NativeHandle Item;
        internal uint Type;
        internal int Capacity, TicksLeft = 30;
        internal bool Report, ClipRequested;
    }

    private readonly List<Refill> _refills = [];
    private NativeHandle _refillPed;
    private bool _reportAll;
    private int _confirmed;

    private uint CurrentWeapon(NativeHandle ped)
    {
        var key = new NativeOut<uint>();
        return Context.Call(GET_CURRENT_PED_WEAPON, ped, key, 0, false).Bool ? key.Value : 0;
    }

    private void Request(NativeHandle ped, uint key, bool report = false)
    {
        if (ped != _refillPed)
        {
            _refills.Clear();
            (_refillPed, _reportAll, _confirmed) = (ped, false, 0);
        }
        var job = _refills.Find(r => r.Key == key);
        if (job == null) _refills.Add(job = new(key));
        job.Report |= report;
    }

    private bool Owns(NativeHandle ped, uint key) => Context.Call(HAS_PED_GOT_WEAPON, ped, key, 0, false).Bool ||
        Context.Call(IS_PED_CARRYING_WEAPON, ped, key).Bool;

    private void RefillAll()
    {
        var ped = _menu.Player();
        if (!ped.IsValid)
        {
            _menu.Toast("Player or natives unavailable");
            return;
        }
        uint current = CurrentWeapon(ped);
        Request(ped, current);
        (_reportAll, _confirmed) = (true, 0);
        foreach (var entry in Catalogs.WeaponCatalog)
            if (entry.DefaultAmmo > 1 && entry.Key != current && Owns(ped, entry.Key))
                Request(ped, entry.Key);
    }

    private bool Fill(Refill job, uint current, int inventory)
    {
        var ped = _refillPed;
        if (!job.Item.IsValid && current == job.Key && Context.Call(GET_CURRENT_PED_WEAPON_GUID, ped, job.Guid).Bool)
            job.Item = job.Guid.Value;
        if (!job.Item.IsValid && inventory != -1 &&
            Context.Call(INVENTORY_GUID_FROM_ITEM, inventory, 0UL, job.Key, 0xA1212100u, job.Guid).Bool)
            job.Item = job.Guid.Value;
        NativeOut<NativeHandle> Item() => new(job.Item);
        if (job.Capacity == 0)
        {
            if (job.Item.IsValid) job.Type = Context.Call(GET_CURRENT_AMMO_TYPE_FROM_GUID, ped, Item()).UInt32;
            if (job.Type == 0) job.Type = Context.Call(GET_PED_AMMO_TYPE_FROM_WEAPON, ped, job.Key).UInt32;
            if (job.Type == 0) job.Type = Context.Call(GET_DEFAULT_AMMO_TYPE_FOR_WEAPON, job.Key).UInt32;
            if (job.Type == 0)
            {
                job.TicksLeft = 1; // Melee and other weapons without ammo.
                return false;
            }
            var limit = new NativeOut<int>();
            if (!Context.Call(GET_MAX_AMMO_BY_TYPE, ped, limit, job.Type).Bool || limit.Value <= 0)
                if (!Context.Call(GET_MAX_AMMO, ped, limit, job.Key).Bool || limit.Value <= 0) return false;
            bool requested = _refills.Exists(r => r.Type == job.Type && r.Capacity > 0);
            job.Capacity = limit.Value;
            if (!requested && Context.Call(GET_PED_AMMO_BY_TYPE, ped, job.Type).Int32 < limit.Value)
                Context.Call(SET_PED_AMMO_BY_TYPE, ped, job.Type, limit.Value, 0xE5191663u);
        }
        if (Context.Call(GET_PED_AMMO_BY_TYPE, ped, job.Type).Int32 < job.Capacity) return false;
        int clip = job.Item.IsValid && inventory != -1
            ? Context.Call(GET_MAX_AMMO_IN_CLIP_BY_GUID, inventory, Item()).Int32 : 0;
        if (clip <= 0) clip = Context.Call(GET_MAX_AMMO_IN_CLIP, ped, job.Key).Int32;
        if (clip <= 0 || !job.Item.IsValid) return false;
        clip = Math.Min(clip, job.Capacity);
        var loaded = new NativeOut<int>();
        bool Full() => Context.Call(GET_AMMO_IN_CLIP_BY_INVENTORY_UID, ped, loaded, Item()).Bool && loaded.Value >= clip;
        if (Full()) return true;
        if (job.ClipRequested) return false;
        job.ClipRequested = Context.Call(SET_AMMO_IN_CLIP, ped, Item(), clip).Bool;
        return job.ClipRequested && Full();
    }

    private void TickRefills(NativeHandle ped)
    {
        if (_refills.Count == 0) return;
        uint current = CurrentWeapon(ped);
        int inventory = Inventory(ped);
        foreach (var job in _refills)
        {
            bool active = _refillPed == ped && job.Key != 0;
            bool filled = active && Fill(job, current, inventory);
            if (active && !filled && --job.TicksLeft > 0) continue;
            job.TicksLeft = 0;
            if (job.Report) _menu.Toast(filled ? "Current weapon ammo refilled" : "Weapon refill not confirmed");
            if (filled && _reportAll) _confirmed++;
        }
        _refills.RemoveAll(r => r.TicksLeft == 0);
        if (_refills.Count > 0 || !_reportAll) return;
        _menu.Toast(_confirmed > 0 ? $"Refilled ammo for {_confirmed} weapon{(_confirmed == 1 ? "" : "s")}"
            : "No weapon refill confirmed");
        (_reportAll, _confirmed) = (false, 0);
    }
}
