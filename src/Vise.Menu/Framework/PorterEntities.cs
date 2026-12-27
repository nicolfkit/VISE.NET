using System.Numerics;
using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Framework;

// Entity helpers shared by the spawner pages.
internal sealed partial class Menu
{
    internal bool Delete(NativeHandle entity)
    {
        if (!Exists(entity)) return true;
        ulong delete = Context.Call(IS_ENTITY_A_PED, entity).Bool ? DELETE_PED
            : Context.Call(IS_ENTITY_A_VEHICLE, entity).Bool ? DELETE_VEHICLE : DELETE_OBJECT;
        if (Entities.DeleteNow(entity, delete)) return true;
        // Refused, so the handle is still live.
        Context.Call(DELETE_ENTITY_DEFERRED, entity);
        return false;
    }

    // The point `distance` metres ahead of the player, with the player's heading.
    internal bool Ahead(float distance, out Vector3 point, out float heading)
    {
        var player = Player();
        heading = 0;
        if (!Entities.Position(player, out point)) return false;
        heading = Entities.Heading(player);
        if (!float.IsFinite(heading)) heading = 0;
        point += new Vector3(-MathF.Sin(heading) * distance, MathF.Cos(heading) * distance, 0);
        return Entities.Finite(point);
    }
}
