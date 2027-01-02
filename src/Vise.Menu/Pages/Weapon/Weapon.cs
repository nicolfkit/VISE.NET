using System.Numerics;
using System.Runtime.CompilerServices;
using Vise;
using ViseMenu.Data;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Weapon;

// The World page's "Trigger Explosion Ahead" uses the tag chosen here.
internal static class ExplosionSelection
{
    private sealed class Box { internal int Id = 38; }
    private static readonly ConditionalWeakTable<Menu, Box> Boxes = [];

    internal static void Write(Menu menu, int id) => Boxes.GetOrCreateValue(menu).Id = Math.Clamp(id, 0, 67);

    internal static (int Id, string FriendlyName) Read(Menu menu)
    {
        int id = Boxes.GetOrCreateValue(menu).Id;
        foreach (var entry in Catalogs.VerifiedExplosionTags)
            if (entry.Id == id) return (id, $"{id}: {entry.FriendlyName}");
        return (id, $"{id}: Uncracked Tag");
    }
}

// Saved loadouts read and set these through this file.
internal static class AmmoToggles
{
    internal sealed class State(Menu menu)
    {
        internal bool Infinite { get => !menu.Restoring && menu.Settings.InfiniteAmmo; set => menu.Settings.InfiniteAmmo = value; }
        internal bool NoReload;
    }
    private static readonly ConditionalWeakTable<Menu, State> States = [];
    internal static State Of(Menu menu) => States.GetValue(menu, m => new State(m));
}

internal sealed partial class WeaponArea : IMenuArea
{
    private Menu _menu = null!;
    private ViseContext Context => _menu.Context;
    private AmmoToggles.State _ammo = null!;

    private bool _explosive, _fire, _oneHit, _teleportGun, _deleteGun, _launchGun, _explosionGun, _airstrikeGun;
    private float _damage = 1;
    private int _longarm = 2, _appliedLongarm = 2, _longarmInventory;
    private NativeHandle _infinitePed, _clipPed, _damagePed;
    private bool _appliedExplosive, _appliedFire;
    private double _cooldown;

    public void Register(Menu menu)
    {
        _menu = menu;
        _ammo = AmmoToggles.Of(menu);
        menu.OnHandoff(HandOver, Recover);
        var page = menu.Root(70, "weapon", "WEAPON MENU", "Weapon Menu",
            "Acquire/equip individual weapons, infinite ammo, fun guns.");
        RegisterAcquire();
        page.Section("WEAPONS & INVENTORY");
        WeaponRows(page);
        page.Action("Refill All Ammo", "Fills reserves and magazines without changing your equipped weapon.", RefillAll);

        page.Section("INVENTORY SLOTS");
        page.Slider("Longarm Carry Limit",
            "Raises protagonist longarm slot cap [2..50] via INVENTORY::_SET_LONGARM_CARRY_LIMIT (default 2, hard-clamped at 50).",
            () => _longarm, SetLongarm, 2, 50, 1);

        page.Section("COMBAT CHEATS & DAMAGE");
        void Toggle(string label, string help, Func<bool> get, Action<bool> set, string on = "ON") =>
            page.Toggle(label, help, get, v =>
            {
                set(v);
                _menu.Toast(label + (v ? " " + on : " OFF"));
            });
        Toggle("Infinite Ammo", "Keeps reserve ammo infinite across all weapons via WEAPON::_SET_PED_INFINITE_AMMO_ALL.",
            () => _ammo.Infinite, v => _ammo.Infinite = v);
        Toggle("No Reload / Infinite Clip",
            "Eliminates reloading via WEAPON::_SET_PED_INFINITE_AMMO_CLIP (clip + CombatAttribute 0x6B).",
            () => _ammo.NoReload, v => _ammo.NoReload = v);
        Toggle("Explosive Ammo", "Persistent explosive ammo cheat via PLAYER::_SET_EXPLOSIVE_AMMO_CHEAT (CPlayerInfo+0x10A bit 0).",
            () => _explosive, v => _explosive = v);
        Toggle("Fire Ammo", "Persistent fire ammo cheat via PLAYER::_SET_FORCE_PLAYER_CHEAT_FLAG (CPlayerInfo+0x10A bit 1).",
            () => _fire, v => _fire = v);
        Toggle("One-Hit Kill",
            "Scales outgoing damage 100x across damage types 0..18 via PED::_SET_DAMAGE_MODIFIER_FOR_DAMAGE_TYPE.",
            () => _oneHit, v => _oneHit = v, "ON (100x Outgoing)");
        page.Slider("Damage Multiplier",
            "Scales outgoing damage across damage types 0..18 via PED::_SET_DAMAGE_MODIFIER_FOR_DAMAGE_TYPE.",
            () => _damage, v =>
            {
                _damage = float.IsFinite(v) ? Math.Clamp(v, .5f, 25) : 1;
                _menu.Toast(FormattableString.Invariant($"Damage Multiplier: {_damage:0.0}x") +
                    (_oneHit ? " (One-Hit Kill ON)" : ""));
            }, .5f, 25, .5f, "0.0x");

        page.Section("FUN GUNS & SPECIAL AMMO");
        Toggle("Teleport Gun", "Teleports you to where your weapon shots land.", () => _teleportGun, v => _teleportGun = v);
        Toggle("Delete Gun", "Safely deletes any world entity you shoot (excludes player & current vehicle).",
            () => _deleteGun, v => _deleteGun = v);
        Toggle("Launch / Gravity Gun", "Launches any aimed vehicle, ped, or prop skyward when shot.",
            () => _launchGun, v => _launchGun = v);
        page.Submenu("Carry / Gravity Hold",
            "Telekinetically pick up, float, drop gently, or throw the nearest NPC or vehicle (15-80 m/s).", "world_carry");
        page.Submenu("Sandbox Toys",
            "Shockwave, Force Field, Gravity Inverter, Tornado, Black Hole, Super Punch, Ground Slam, Ejector Seat, Earthquake & more.",
            "world_sandbox");
        RegisterCannon(page);
        Toggle("Explosion Gun", "Detonates an explosion at your weapon impact point.",
            () => _explosionGun, v => _explosionGun = v);
        Toggle("Airstrike Gun", "Drops a 5-blast cluster around your weapon impact point.",
            () => _airstrikeGun, v => _airstrikeGun = v);
        page.Slider("Explosion Type", "Verified 1.0.2.1 eExplosionTag (0-67) for Explosion Gun, Airstrike Gun, and World blast.",
            () => ExplosionSelection.Read(_menu).Id, v =>
            {
                ExplosionSelection.Write(_menu, (int)v);
                _menu.Toast("Explosion: " + ExplosionSelection.Read(_menu).FriendlyName);
            }, 0, 67, 1);
        page.Status(() => "Explosion: " + ExplosionSelection.Read(_menu).FriendlyName);
        page.Action("Detonate Explosion Ahead",
            "Triggers the selected 1.0.2.1 eExplosionTag 12m ahead via 7-cell FIRE::ADD_EXPLOSION.", Detonate);
        page.Action("Refill Current Ammo", "Refills ammunition in your equipped weapon.", () =>
        {
            var ped = _menu.Player();
            if (ped.IsValid) Request(ped, CurrentWeapon(ped), report: true);
        });
        page.Action("Remove All Weapons", "Clears all carried weapon categories (Class 1, Shortarms, Longarms).", () =>
        {
            var ped = _menu.Player();
            if (!ped.IsValid || !ReleaseWeapons()) return;
            for (int category = 1; category <= 3; category++)
                Context.Call(REMOVE_ALL_PED_WEAPONS_OF_CATEGORY, ped, category);
            _menu.Toast("All weapons removed");
        });
    }

    private void Detonate()
    {
        var ped = _menu.Player();
        if (!ped.IsValid || !_menu.Entities.Position(ped, out var position)) return;
        var forward = Context.Call(GET_ENTITY_FORWARD_VECTOR, ped);
        if (!forward.Ok || !Entities.Finite(forward.Vector)) return;
        var point = new Vector3(position.X + forward.Vector.X * 12, position.Y + forward.Vector.Y * 12, position.Z + .5f);
        var tag = ExplosionSelection.Read(_menu);
        if (Context.Call(ADD_EXPLOSION, point, tag.Id, 1f, true, false, .4f).Ok)
            _menu.Toast("Detonated: " + tag.FriendlyName);
    }

    private void SetLongarm(float value)
    {
        _longarm = Math.Clamp((int)value, 2, 50);
        _longarmInventory = 0;
        var ped = _menu.Player();
        if (ped.IsValid && ApplyLongarm(ped)) _menu.Toast("Longarm Carry Limit: " + _longarm);
        else _menu.Toast("Longarm Carry Limit unavailable (no player inventory)");
    }

    private int Inventory(NativeHandle ped) => Context.Call(INVENTORY_GET_INVENTORY_ID_FROM_PED, ped).Int32;

    private bool ApplyLongarm(NativeHandle ped)
    {
        int inventory = Inventory(ped);
        if (inventory is -1 or 0) return false;
        if (inventory == _longarmInventory && _longarm == _appliedLongarm) return true;
        if (!Context.Call(SET_LONGARM_CARRY_LIMIT, inventory, (uint)_longarm).Ok) return false;
        (_longarmInventory, _appliedLongarm) = (inventory, _longarm);
        return true;
    }

    // Keeps one per-ped native applied, moving it on a ped swap and undoing it when switched off.
    private void Follow(ref NativeHandle applied, NativeHandle ped, bool on, Action<NativeHandle, bool> set)
    {
        if (applied.IsValid && (!on || applied != ped))
        {
            if (_menu.Exists(applied)) set(applied, false);
            applied = default;
        }
        if (on && ped.IsValid)
        {
            set(ped, true);
            applied = ped;
        }
    }

    private void SetInfinite(NativeHandle ped, bool on) => Context.Call(SET_PED_INFINITE_AMMO_ALL, ped, on);
    private void SetClip(NativeHandle ped, bool on) => Context.Call(SET_PED_INFINITE_AMMO_CLIP, ped, on);

    private void SetDamage(NativeHandle ped, bool on)
    {
        float multiplier = on ? _oneHit ? 100 : _damage : 1;
        for (int type = 0; type <= 18; type++)
            Context.Call(SET_DAMAGE_MODIFIER_FOR_DAMAGE_TYPE, ped, type, multiplier);
    }

    private NativeHandle _flagPed;
    private PlayerResetFlags _flags;

    private void PlayerCheat(ulong native, bool wanted, ref bool applied)
    {
        if (!wanted && !applied) return;
        if (Context.Call(native, Context.Call(PLAYER_ID).Int32, wanted).Ok) applied = wanted;
    }

    public void Tick(double seconds)
    {
        _cooldown = Math.Max(0, _cooldown - seconds);
        TickAcquire(seconds);
        TickAttachments(seconds);
        bool damage = _oneHit || Math.Abs(_damage - 1) > .001f;
        bool special = _teleportGun || _deleteGun || _launchGun || _explosionGun || _airstrikeGun;
        if (!_ammo.Infinite && !_ammo.NoReload && !_explosive && !_fire && !damage && !special && _refills.Count == 0 && !CannonBusy &&
            !_infinitePed.IsValid && !_clipPed.IsValid && !_damagePed.IsValid && !_appliedExplosive && !_appliedFire && _flags == 0 &&
            _longarm == 2 && _appliedLongarm == 2) return;
        var ped = _menu.Player();
        if (!ped.IsValid) return;
        TickRefills(ped);
        Follow(ref _infinitePed, ped, _ammo.Infinite, SetInfinite);
        Follow(ref _clipPed, ped, _ammo.NoReload, SetClip);
        Follow(ref _damagePed, ped, damage, SetDamage);
        PlayerCheat(SET_EXPLOSIVE_AMMO_CHEAT, _explosive, ref _appliedExplosive);
        PlayerCheat(SET_FORCE_PLAYER_CHEAT_FLAG, _fire, ref _appliedFire);
        var flags = (_explosive ? PlayerResetFlags.ExplosiveAmmo : 0) | (_fire ? PlayerResetFlags.FireAmmo : 0);
        // A flag that went off, or a ped that is no longer ours, is cleared once.
        var stale = _flagPed != ped ? _flags : _flags & ~flags;
        if (stale != 0 && _menu.Exists(_flagPed)) _menu.Calls.ClearResetFlags(_flagPed, stale);
        if (flags != 0) _menu.Calls.SetResetFlags(ped, flags);
        (_flagPed, _flags) = (ped, flags);
        if (CannonBusy) TickCannon(ped, seconds);
        if (_longarm != 2 || _appliedLongarm != 2) ApplyLongarm(ped);
        if (special) TickGuns(ped);
    }

    private bool Raycast(NativeHandle ignore, out Vector3 hit, out NativeHandle entity, out Vector3 forward)
    {
        hit = forward = default;
        entity = default;
        var camera = Context.Call(GET_GAMEPLAY_CAM_COORD);
        var rotation = Context.Call(GET_GAMEPLAY_CAM_ROT, 2);
        if (!camera.Ok || !rotation.Ok || !Entities.Finite(camera.Vector) || !Entities.Finite(rotation.Vector))
            return false;
        var (pitch, yaw) = (rotation.Vector.X, rotation.Vector.Z);
        forward = new(-MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Cos(yaw) * MathF.Cos(pitch), MathF.Sin(pitch));
        int probe = Context.Call(START_EXPENSIVE_SYNC_LOS_PROBE,
            camera.Vector + forward * 1.25f, camera.Vector + forward * 250, -1, ignore, 4).Int32;
        if (probe == 0) return false;
        var didHit = new NativeOut<int>();
        var point = new NativeOut<Vector4>();
        var normal = new NativeOut<Vector4>();
        var other = new NativeOut<NativeHandle>();
        if (Context.Call(GET_SHAPE_TEST_RESULT, probe, didHit, point, normal, other, false).Int32 != 2 || didHit.Value == 0)
            return false;
        hit = new(point.Value.X, point.Value.Y, point.Value.Z);
        entity = other.Value;
        return Entities.Finite(hit);
    }

    private void TickGuns(NativeHandle ped)
    {
        if (_cooldown > 0 || !Context.Call(IS_PED_SHOOTING, ped).Bool) return;
        var vehicle = _menu.Entities.Vehicle(ped);
        if (!Raycast(vehicle.IsValid ? vehicle : ped, out var impact, out var entity, out var forward)) return;
        _cooldown = .2;
        int tag = ExplosionSelection.Read(_menu).Id;
        bool target = entity != ped && entity != vehicle && _menu.Exists(entity);
        // Never the story protagonist Model Changer set aside: the save needs it back.
        if (_deleteGun && target && entity != Wardrobe.ModelMorph.Original(_menu))
        {
            Context.Call(SET_ENTITY_AS_MISSION_ENTITY, entity, true, true);
            if (Context.Call(DELETE_ENTITY_DEFERRED, entity).Ok) _menu.Toast("Delete Gun: removed entity");
            target = false;
        }
        if (_launchGun && target)
            Context.Call(SET_ENTITY_VELOCITY, entity,
                new Vector3(forward.X * 45, forward.Y * 45, Math.Max(28, forward.Z * 35 + 24)));
        if (_explosionGun) Context.Call(ADD_EXPLOSION, impact, tag, 1f, true, false, .35f);
        if (_airstrikeGun)
            foreach (var offset in (Vector3[])
                [new(0, 0, .2f), new(4.5f, 0, .5f), new(-4.5f, 0, .5f), new(0, 4.5f, .5f), new(0, -4.5f, .5f)])
                Context.Call(ADD_EXPLOSION, impact + offset, tag, 1.25f, true, false, .5f);
        if (_teleportGun) _menu.Entities.Teleport(_menu.Entities.MoveTarget(ped), impact + new Vector3(0, 0, 1));
    }

    private void HandOver(Dictionary<string, ulong[]> state)
    {
        Menu.Record(state, "weapon.infinite", _infinitePed);
        Menu.Record(state, "weapon.clip", _clipPed);
        Menu.Record(state, "weapon.damage", _damagePed);
        if (_appliedExplosive) state["weapon.explosive"] = [1];
        if (_appliedFire) state["weapon.fire"] = [1];
        if (_flags != 0) state["weapon.flags"] = [_flagPed.Low, _flagPed.High, (ulong)_flags];
        if (_appliedLongarm != 2) state["weapon.longarm"] = [(ulong)_appliedLongarm];
    }

    // The next tick switches off whatever is not wanted any more.
    private void Recover(IReadOnlyDictionary<string, ulong[]> state)
    {
        _infinitePed = Menu.Recorded(state, "weapon.infinite");
        _clipPed = Menu.Recorded(state, "weapon.clip");
        _damagePed = Menu.Recorded(state, "weapon.damage");
        _appliedExplosive = state.ContainsKey("weapon.explosive");
        _appliedFire = state.ContainsKey("weapon.fire");
        if (state.TryGetValue("weapon.flags", out var f))
            (_flagPed, _flags) = (new(f[0], f[1]), (PlayerResetFlags)f[2]);
        if (state.TryGetValue("weapon.longarm", out var limit)) _appliedLongarm = (int)limit[0];
    }

    public void Restore()
    {
        _refills.Clear();
        CancelAcquire();
        CancelAttachments();
        RestoreCannon();
        if (!Context.CanInvokeNatives) return;
        var ped = _menu.Player();
        Follow(ref _infinitePed, ped, false, SetInfinite);
        Follow(ref _clipPed, ped, false, SetClip);
        Follow(ref _damagePed, ped, false, SetDamage);
        PlayerCheat(SET_EXPLOSIVE_AMMO_CHEAT, false, ref _appliedExplosive);
        PlayerCheat(SET_FORCE_PLAYER_CHEAT_FLAG, false, ref _appliedFire);
        if (_flags != 0 && _menu.Exists(_flagPed)) _menu.Calls.ClearResetFlags(_flagPed, _flags);
        (_flagPed, _flags) = (default, 0);
        _longarm = 2;
        if (_appliedLongarm != 2 && ped.IsValid) ApplyLongarm(ped);
        _ammo.NoReload = false;
        _explosive = _fire = _oneHit = _teleportGun = _deleteGun = _launchGun = _explosionGun = _airstrikeGun = false;
        _damage = 1;
    }
}
