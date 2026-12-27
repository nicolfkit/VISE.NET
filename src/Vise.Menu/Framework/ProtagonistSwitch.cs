using System.Numerics;
using Vise;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Framework;

// The Path A protagonist switch, shared by the Self and Model Changer pages.
internal sealed class ProtagonistSwitch(Menu menu)
{
    internal const uint Jason = 0x072B3FF4, Lucia = 0xD058819F;
    internal const ulong SwitchFlag = 0x0A9515A0;

    private enum Phase { Idle, PreSwapBring, PostSwapVerify }

    private Phase _phase;
    private int _wait, _ticks;
    private uint _targetHash;
    private NativeHandle _targetPed;
    private Vector3 _spot;
    private float _heading;
    private string _name = "";
    private bool _captured;

    // Where the player stood before the last switch.
    internal (Vector3 Position, float Heading)? PreSwap { get; private set; }
    private ViseContext Context => menu.Context;

    internal static string Name(uint hash) => hash == Jason ? "Jason" : hash == Lucia ? "Lucia" : "";
    internal uint Current() => Context.Call(GET_PLAYER_CHARACTER_HASH, 0).UInt32;
    internal void Cancel() => _phase = Phase.Idle;

    private float Distance(NativeHandle ped, Vector3 to) =>
        menu.Entities.Position(ped, out var at) ? Vector3.Distance(at, to) : 99999;

    private void Unlock(NativeHandle ped)
    {
        // Script threads can hold their own freeze and collision locks on the ped.
        int thread = Context.Call(GET_ID_OF_THIS_THREAD).Int32;
        menu.Calls.ClearPedLock(ped, PedLockKind.Freeze, false, 0, thread);
        menu.Calls.ClearPedLock(ped, PedLockKind.Collision, false, 0, thread);
        Context.Call(FREEZE_ENTITY_POSITION, ped, false);
        Context.Call(SET_ENTITY_COLLISION, ped, true, true, false);
    }

    private void Bring()
    {
        Unlock(_targetPed);
        Context.Call(CLEAR_PED_TASKS_IMMEDIATELY, _targetPed, false, false);
        Context.Call(SET_ENTITY_COORDS_NO_OFFSET, _targetPed, _spot + new Vector3(0, 0, .05f), false, false, false, 0f);
        Context.Call(SET_ENTITY_HEADING, _targetPed, _heading);
    }

    internal void Swap(uint target)
    {
        if (menu.Memory.ReadRva(SwitchFlag, out byte busy) && busy != 0 || Context.Call(GET_PLAYER_CHARACTER_SWAP_ACTIVE).Bool)
        {
            menu.Toast("Protagonist swap already in progress");
            return;
        }
        uint current = Current();
        uint partner = Context.Call(GET_PARTNER_PLAYER_CHARACTER_HASH).UInt32;
        if (target == 0)
            target = partner is Jason or Lucia ? partner : current == Jason ? Lucia : current == Lucia ? Jason : 0;
        if (target == 0)
        {
            menu.Toast("Protagonist identity unavailable right now");
            return;
        }
        string name = Name(target) is { Length: > 0 } n ? n : "Partner";
        if (current == target)
        {
            menu.Toast("Already playing as " + name);
            return;
        }
        NativeHandle ped = default;
        if (partner == target) ped = Context.Call(GET_PARTNER_PED).Handle;
        if (!ped.IsValid && Context.Call(IS_PERSISTENT_CHARACTER_ENTITY_READY, target).Bool)
        {
            var character = Context.Call(QUERY_PERSCHAR_INDEX_FROM_HASH, target).Handle;
            if (character.IsValid) ped = Context.Call(GET_PERSCHAR_PED_INDEX, character).Handle;
        }
        if (!menu.Exists(ped))
        {
            menu.Toast(name + " is not spawned nearby (Path A requires live ped)");
            return;
        }
        if (!Context.Call(IS_PROTAGONIST_PED_READY_FOR_SWITCH, ped).Bool)
        {
            menu.Toast(name + " is not ready for switch right now");
            return;
        }
        if (_phase == Phase.PreSwapBring && _targetHash == target) return;

        // Pull a far-away partner to this spot first, so that the switch does not stream another part of the map.
        var me = menu.Player();
        _captured = menu.Entities.Position(me, out _spot);
        _heading = _captured ? menu.Entities.Heading(me) : 0;
        _targetPed = ped;
        _targetHash = target;
        _name = name;
        if (_captured && Distance(ped, _spot) > 10)
        {
            Bring();
            _phase = Phase.PreSwapBring;
            _wait = 3;
            _ticks = 0;
        }
        else Execute(verify: false);
    }

    private void Execute(bool verify)
    {
        _phase = Phase.Idle;
        if (!Context.Call(CHANGE_PLAYER_TO_PED, 0, _targetPed, false, false, false).Bool)
        {
            menu.Toast($"Protagonist switch to {_name} declined by game");
            return;
        }
        if (verify && _captured)
        {
            _phase = Phase.PostSwapVerify;
            _wait = 4;
        }
        if (_captured) PreSwap = (_spot, _heading);
        menu.Toast("Switched protagonist to " + _name);
    }

    internal void Tick()
    {
        if (_phase == Phase.PreSwapBring)
        {
            if (!menu.Exists(_targetPed))
            {
                _phase = Phase.Idle;
                menu.Toast($"Protagonist switch aborted ({_name} unavailable)");
                return;
            }
            ++_ticks;
            if (Distance(_targetPed, _spot) > 10)
            {
                if (_ticks <= 12)
                {
                    if (_ticks % 2 == 0)
                    {
                        Bring();
                        _wait = 2;
                    }
                    return;
                }
                Context.Log("Pre-swap bring could not pull the target; using post-swap recovery.");
                Execute(verify: true);
                return;
            }
            if (_wait > 0) { --_wait; return; }
            if (!Context.Call(IS_PROTAGONIST_PED_READY_FOR_SWITCH, _targetPed).Bool && _ticks < 20) return;
            Execute(verify: true);
        }
        else if (_phase == Phase.PostSwapVerify)
        {
            var ped = menu.Player();
            if (!ped.IsValid) { _phase = Phase.Idle; return; }
            if (_wait > 0) { --_wait; return; }
            _phase = Phase.Idle;
            Unlock(ped);
            if (Distance(ped, _spot) > 15)
            {
                Context.Call(CLEAR_PED_TASKS_IMMEDIATELY, ped, false, false);
                menu.Waypoint.Start(_spot, _name + " (your location)", ground: false, heading: _heading);
            }
        }
    }
}
