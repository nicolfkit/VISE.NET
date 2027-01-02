using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.World;

// Random Ped Weapons and Arm All Nearby Peds. Peds are given a weapon through the game's give-item task.
internal sealed partial class WorldArea
{
    [Flags]
    private enum Arm { Combat = 1, Granted = 2, Armed = 4 }

    private sealed class ArmedPed
    {
        internal Arm Flags;
        internal uint Pending;
        internal int TicksLeft;
        internal bool AmmoRequested, ClipRequested;
    }

    private const int MaxArmed = 32, MaxArmedPerSweep = 6, MaxGives = 4;
    private static readonly (uint Key, int Ammo)[] ChaosArsenal =
    [
        (0x63701876, 120), (0x29EB8AE0, 120), (0xB46F4EFE, 150), (0x362C337E, 120), (0x5875B5DC, 120),
        (0x9FCAD864, 120), (0xA0F6D6A7, 120), (0x7F0243FE, 120), (0x78F78BAD, 250), (0x5EA6E528, 250),
        (0x3B209582, 250), (0x42A2194A, 250), (0x9B877501, 250), (0x73C0E6BD, 80), (0xF238661C, 80),
        (0x2E40179C, 80), (0xE33BF980, 80), (0xD20C3144, 240), (0x298D4E30, 240), (0xA13BCF8E, 240),
        (0x4969611C, 1), (0xED6E6008, 1), (0x29E48687, 1), (0x3DEF9F33, 1)
    ];

    private bool _randomWeapons, _armNearby;
    private readonly Dictionary<NativeHandle, ArmedPed> _armedPeds = [];
    private readonly List<ulong> _gives = [];
    private double _armTimer = 1;

    private void ArmToggle(Page page, string label, string help, Func<bool> get, Action<bool> set)
    {
        if (!_menu.Calls.Available) return;
        page.Toggle(label, help, get, v =>
        {
            set(v);
            if (v) _armTimer = 1;
            _menu.Toast(label + (v ? " ON" : " OFF"));
        });
    }

    private bool ArmingActive => _randomWeapons || _armNearby || _armedPeds.Count > 0 || _gives.Count > 0;

    private void TickArming(NativeHandle ped, double seconds)
    {
        for (int i = _gives.Count - 1; i >= 0; i--)
            if (_menu.Calls.Poll(_gives[i], out _) != TaskResult.Pending) _gives.RemoveAt(i);
        if (!_randomWeapons && _armedPeds.Values.Any(a => (a.Flags & (Arm.Combat | Arm.Granted)) != 0)) Disarm(false);
        if (!_armNearby && _armedPeds.Values.Any(a => a.Flags.HasFlag(Arm.Armed))) Disarm(true);
        DrainAmmo();
        if (!_randomWeapons && !_armNearby) return;
        if (!Sweep(ref _armTimer, seconds)) return;
        foreach (var gone in _armedPeds.Keys.Where(p => !_menu.Exists(p)).ToArray()) _armedPeds.Remove(gone);
        if (_randomWeapons) SweepArming(ped, false);
        if (_armNearby) SweepArming(ped, true);
    }

    private bool Owns(NativeHandle ped, uint key) => Context.Call(HAS_PED_GOT_WEAPON, ped, key, 0, false).Bool ||
        Context.Call(IS_PED_CARRYING_WEAPON, ped, key).Bool;

    // armOnly arms unarmed humans. Otherwise peds are also made to fight.
    private void SweepArming(NativeHandle ped, bool armOnly)
    {
        if (!_menu.Entities.Position(ped, out var position)) return;
        int applied = 0;
        foreach (var entry in _menu.Nearby.Peds(ped, position, 300, 24))
        {
            var other = entry.Handle;
            if (applied >= MaxArmedPerSweep) break;
            if (other == ped || !_menu.Exists(other) || (armOnly && !Context.Call(IsPedHuman, other).Bool) ||
                !Ambient(other) || Context.Call(IS_PED_IN_ANY_VEHICLE, other, false, false, false).Bool) continue;
            _armedPeds.TryGetValue(other, out var state);
            if (state != null && (state.Flags & (Arm.Granted | Arm.Armed)) != 0) continue;
            if (Context.Call(GetBestPedWeapon, other, false, false).UInt32 is not (0 or Unarmed)) continue;
            var (key, _) = ChaosArsenal[(int)(other.Low % (ulong)ChaosArsenal.Length)];
            if (!Context.Call(IS_WEAPON_VALID, key).Bool) continue;
            if (state == null)
            {
                if (_armedPeds.Count >= MaxArmed) continue;
                state = new();
            }
            bool armed = Owns(other, key);
            bool granted = false;
            if (!armed && _gives.Count < MaxGives &&
                _menu.Calls.GiveItem(other, key, 1, GiveFit.Keep, out ulong ticket) == TaskResult.Pending && ticket != 0)
            {
                _gives.Add(ticket);
                armed = granted = true;
            }
            if (armOnly && !armed) continue;
            _armedPeds[other] = state;
            state.Flags |= armOnly ? Arm.Armed : Arm.Combat | (granted ? Arm.Granted : 0);
            if (armed)
            {
                WeaponFlags(other);
                Context.Call(TaskCombatPed, other, ped, 0, 0, 12000, 0);
                Context.Call(SET_PED_KEEP_TASK, other, true);
                (state.Pending, state.TicksLeft) = (key, 90);
                (state.AmmoRequested, state.ClipRequested) = (false, false);
            }
            if (!armOnly)
            {
                Context.Call(SET_PED_COMBAT_ABILITY, other, 2);
                Context.Call(SET_PED_COMBAT_ATTRIBUTES, other, 7, true);
            }
            applied++;
        }
    }

    private void WeaponFlags(NativeHandle ped)
    {
        Context.Call(SET_PED_INFINITE_AMMO_ALL, ped, true);
        Context.Call(SET_PED_INFINITE_AMMO_CLIP, ped, true);
        Context.Call(SET_ALLOW_ANY_WEAPON_DROP, ped, false);
        Context.Call(SET_PED_DROPS_WEAPONS_WHEN_DEAD, ped, 1, true);
    }

    // A given weapon arrives some ticks later. Draw it and load it then.
    private void DrainAmmo()
    {
        foreach (var (ped, state) in _armedPeds)
        {
            if (state.Pending == 0) continue;
            if (!_menu.Exists(ped) || Context.Call(IS_ENTITY_DEAD, ped).Bool)
            {
                state.Pending = 0;
                continue;
            }
            if (Owns(ped, state.Pending))
            {
                WeaponFlags(ped);
                if (TopUp(ped, state)) state.Pending = 0;
            }
            if (state.Pending != 0 && --state.TicksLeft <= 0) state.Pending = 0;
        }
    }

    private bool TopUp(NativeHandle ped, ArmedPed state)
    {
        uint key = state.Pending;
        var current = new NativeOut<uint>();
        bool Holding() => Context.Call(GET_CURRENT_PED_WEAPON, ped, current, 0, false).Bool && current.Value == key;
        if (!Holding()) Context.Call(SET_CURRENT_PED_WEAPON, ped, key, true, 0, false, false, 4);
        bool holding = Holding();
        var guid = new NativeOut<NativeHandle>();
        bool found = holding && Context.Call(GET_CURRENT_PED_WEAPON_GUID, ped, guid).Bool && guid.Value.IsValid;
        uint type = Context.Call(GET_PED_AMMO_TYPE_FROM_WEAPON, ped, key).UInt32;
        if (type == 0) type = Context.Call(GET_DEFAULT_AMMO_TYPE_FOR_WEAPON, key).UInt32;
        if (type == 0) return true; // Melee.
        var limit = new NativeOut<int>();
        if (!Context.Call(GET_MAX_AMMO_BY_TYPE, ped, limit, type).Bool || limit.Value <= 0)
            if (!Context.Call(GET_MAX_AMMO, ped, limit, key).Bool || limit.Value <= 0)
                limit = new(ChaosArsenal.FirstOrDefault(w => w.Key == key).Ammo is > 0 and var ammo ? ammo : 120);
        if (!state.AmmoRequested)
        {
            Context.Call(SET_PED_AMMO_BY_TYPE, ped, type, limit.Value, 0xE5191663u);
            state.AmmoRequested = true;
        }
        int reserve = Context.Call(GET_PED_AMMO_BY_TYPE, ped, type).Int32;
        if (reserve <= 0) return false;
        int clip = Math.Min(Context.Call(GET_MAX_AMMO_IN_CLIP, ped, key).Int32, reserve);
        if (found && clip > 0 && !state.ClipRequested)
            state.ClipRequested = Context.Call(SET_AMMO_IN_CLIP, ped, new NativeOut<NativeHandle>(guid.Value), clip).Bool;
        if (state.ClipRequested) return true;
        return holding && Context.Call(REFILL_CURRENT_WEAPON_AMMO, ped).Bool;
    }

    // Undoes one of the two features. A ped the other one still covers keeps its weapon.
    private void Disarm(bool armOnly)
    {
        Arm mask = armOnly ? Arm.Armed : Arm.Combat | Arm.Granted;
        foreach (var (ped, state) in _armedPeds.ToArray())
        {
            if ((state.Flags & mask) == 0) continue;
            bool kept = (state.Flags & ~mask) != 0;
            if (_menu.Exists(ped))
            {
                if (!kept)
                {
                    Context.Call(SET_PED_INFINITE_AMMO_ALL, ped, false);
                    Context.Call(SET_PED_INFINITE_AMMO_CLIP, ped, false);
                    Context.Call(SET_ALLOW_ANY_WEAPON_DROP, ped, true);
                    Context.Call(SET_PED_DROPS_WEAPONS_WHEN_DEAD, ped, 1, false);
                    if (armOnly || state.Flags.HasFlag(Arm.Granted))
                        Context.Call(REMOVE_PED_ALL_WEAPONS, ped, true, true);
                }
                if ((state.Flags & mask).HasFlag(Arm.Combat))
                {
                    Context.Call(SET_PED_COMBAT_ABILITY, ped, 0);
                    Context.Call(SET_PED_COMBAT_ATTRIBUTES, ped, 7, false);
                }
            }
            state.Flags &= ~mask;
            if (state.Flags == 0) _armedPeds.Remove(ped);
        }
    }

    private void RestoreArming()
    {
        Disarm(false);
        Disarm(true);
        foreach (ulong ticket in _gives) _menu.Calls.Retire(ticket);
        _gives.Clear();
        _armedPeds.Clear();
        _randomWeapons = _armNearby = false;
    }
}
