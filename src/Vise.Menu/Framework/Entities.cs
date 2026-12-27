using System.Numerics;
using Vise;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Framework;

internal sealed class Entities(Menu menu)
{
    internal static bool Finite(Vector3 point) =>
        float.IsFinite(point.X) && float.IsFinite(point.Y) && float.IsFinite(point.Z);

    // All-ones GUID lanes occur on entities still being built or recycled. Even EXISTS can fault.
    internal static bool Settled(NativeHandle entity) => entity.IsValid &&
        (uint)entity.Low != uint.MaxValue && (uint)(entity.Low >> 32) != uint.MaxValue &&
        (uint)entity.High != uint.MaxValue && (uint)(entity.High >> 32) != uint.MaxValue;

    // On 1.0.2.1 a handle deleted at once still resolves to the freed entity, and any native on it
    // (DOES_ENTITY_EXIST included) reads freed memory. Menu.Exists answers for these without the game.
    private const int MaxGone = 4096;
    private readonly HashSet<NativeHandle> _gone = [];
    private readonly Queue<NativeHandle> _goneOrder = new();

    internal bool Gone(NativeHandle entity) => _gone.Contains(entity);

    // `native` is DELETE_PED, DELETE_VEHICLE or DELETE_OBJECT. They zero the handle they were given once the entity is gone.
    internal bool DeleteNow(NativeHandle entity, ulong native)
    {
        if (!menu.Exists(entity)) return true;
        menu.Context.Call(SET_ENTITY_AS_MISSION_ENTITY, entity, true, true);
        var given = new NativeOut<NativeHandle>(entity);
        if (!menu.Context.Call(native, given).Ok) return false;
        if (given.Value.IsValid)
        {
            given = new NativeOut<NativeHandle>(entity);
            if (!menu.Context.Call(DELETE_ENTITY, given).Ok || given.Value.IsValid) return false;
        }
        if (_gone.Add(entity)) _goneOrder.Enqueue(entity);
        if (_goneOrder.Count > MaxGone) _gone.Remove(_goneOrder.Dequeue());
        return true;
    }

    internal NativeHandle Vehicle(NativeHandle ped)
    {
        if (!menu.Exists(ped)) return default;
        var vehicle = menu.Context.Call(GET_VEHICLE_PED_IS_USING, ped, false).Handle;
        return menu.Exists(vehicle) ? vehicle : default;
    }

    internal NativeHandle MoveTarget(NativeHandle ped) => Vehicle(ped) is { IsValid: true } vehicle ? vehicle : ped;

    internal bool Position(NativeHandle entity, out Vector3 position)
    {
        position = default;
        if (!menu.Exists(entity)) return false;
        var result = menu.Context.Call(GET_ENTITY_COORDS, entity, true);
        if (!result.Ok || result.Count < 2 || !Finite(result.Vector)) return false;
        position = result.Vector;
        return true;
    }

    internal float Heading(NativeHandle entity)
    {
        var heading = menu.Context.Call(GET_ENTITY_HEADING, entity).Float;
        return float.IsFinite(heading) ? heading : 0;
    }

    internal bool Teleport(NativeHandle entity, Vector3 position, float? heading = null)
    {
        if (!Finite(position) || !menu.Exists(entity)) return false;
        float angle = heading ?? Heading(entity);
        if (!float.IsFinite(angle)) return false;
        menu.Context.Call(REQUEST_COLLISION_AT_COORD, position);
        if (!menu.Context.Call(SET_ENTITY_COORDS_HEADING_NO_OFF,
            entity, position, angle, false, false, 0f).Ok) return false;
        menu.Context.Call(SET_ENTITY_VELOCITY, entity, Vector3.Zero);
        return true;
    }
}

internal sealed class Blips(Menu menu)
{
    private const uint DebugPink = 0x9A7FB0BF;
    private readonly HashSet<int> _owned = [];

    internal int Add(Vector3 position, uint style = DebugPink) => Entities.Finite(position)
        ? Track(menu.Context.Call(BLIP_ADD_FOR_COORDS, style, position).Int32) : 0;

    internal int Add(NativeHandle entity, uint style = DebugPink) => menu.Exists(entity)
        ? Track(menu.Context.Call(BLIP_ADD_FOR_ENTITY, style, entity, 0, 0, Vector3.Zero, false).Int32) : 0;

    private int Track(int id)
    {
        if (id != 0) _owned.Add(id);
        return id;
    }

    internal bool Exists(int id) => _owned.Contains(id) && menu.Context.Call(DOES_BLIP_EXIST, id).Bool;

    internal bool Move(int id, Vector3 point) => Entities.Finite(point) && Exists(id) &&
        menu.Context.Call(SET_BLIP_COORDS, id, point).Bool;

    internal bool Style(int id, uint sprite, uint color, float scale = 1)
    {
        if (!float.IsFinite(scale) || !Exists(id)) return false;
        return menu.Context.Call(SET_BLIP_SPRITE, id, sprite, false).Ok &&
            menu.Context.Call(BLIP_OVERRIDE_COLOUR, id, true, color).Bool &&
            menu.Context.Call(SET_BLIP_SCALE, id, Math.Clamp(scale, .1f, 10f)).Bool;
    }

    internal void Remove(int id)
    {
        if (Exists(id) && !menu.Context.Call(REMOVE_BLIP, new NativeOut<int>(id)).Ok) return;
        _owned.Remove(id);
    }

    internal void Restore()
    {
        foreach (int id in _owned.ToArray()) Remove(id);
    }
}
