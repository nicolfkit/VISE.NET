using System.Numerics;
using System.Runtime.CompilerServices;
using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Self;

// State shared by noclip (Self) and freecam/first person (Camera), which exclude each other.
internal sealed class Motion
{
    private static readonly ConditionalWeakTable<Menu, Motion> Table = [];
    internal static Motion Of(Menu menu) => Table.GetValue(menu, _ => new Motion());

    internal bool Noclip, Freecam, FirstPerson;
    internal Action StopNoclip = () => { }, StopFreecam = () => { }, StopFirstPerson = () => { };
}

internal static class Batch3
{
    internal const int ArmourZones = 6;

    private static readonly uint[] FlightControls = new[]
    {
        "INPUT_MOVE_LR", "INPUT_MOVE_UD", "INPUT_MOVE_UP_ONLY", "INPUT_MOVE_DOWN_ONLY", "INPUT_MOVE_LEFT_ONLY",
        "INPUT_MOVE_RIGHT_ONLY", "INPUT_SPRINT", "INPUT_JUMP", "INPUT_DUCK", "INPUT_ENTER", "INPUT_VEH_EXIT",
        "INPUT_ATTACK", "INPUT_AIM", "INPUT_RELOAD", "INPUT_MELEE_ATTACK_LIGHT", "INPUT_MELEE_ATTACK_HEAVY",
        "INPUT_COVER", "INPUT_CONTEXT", "INPUT_VEH_ACCELERATE", "INPUT_VEH_BRAKE", "INPUT_VEH_MOVE_LR",
        "INPUT_VEH_MOVE_UD", "INPUT_VEH_HANDBRAKE", "INPUT_VEH_HORN", "INPUT_VEH_ATTACK", "INPUT_VEH_AIM"
    }.Select(ViseContext.Joaat).ToArray();

    internal static void DisableFlightControls(ViseContext context)
    {
        foreach (uint control in FlightControls)
            context.Call(DISABLE_CONTROL_ACTION, 0, control, true);
    }

    internal static void WithPlayer(this Menu menu, Action<NativeHandle> action)
    {
        var ped = menu.Player();
        if (ped.IsValid) action(ped);
        else menu.Toast("Local player not ready");
    }

    // The search box or a text row has the keyboard.
    internal static bool Typing(this Menu menu) => menu.Open && menu.SelectedRow == null;

    internal static float Finite(float value, float fallback = 0) => float.IsFinite(value) ? value : fallback;

    internal static Vector3 Coords(this ViseContext context, NativeHandle entity) =>
        context.Call(GET_ENTITY_COORDS, entity, true).Vector;

    internal static float RefillArmour(ViseContext context, NativeHandle ped)
    {
        bool any = false;
        for (int zone = 0; zone < ArmourZones; ++zone)
        {
            float max = context.Call(GET_PED_MAX_ARMOUR_BODY_PART, ped, zone).Float;
            if (!float.IsFinite(max) || max <= 0) continue;
            context.Call(FORCE_SET_PED_ARMOUR_ON_BODY_PART, ped, max, zone, false);
            any = true;
        }
        if (!any)
            for (int zone = 0; zone < ArmourZones; ++zone)
                context.Call(FORCE_SET_PED_ARMOUR_ON_BODY_PART, ped, 100f, zone, false);
        return MathF.Max(0, Finite(context.Call(GET_PED_TOTAL_ARMOUR, ped).Float));
    }

    internal static int HealFull(ViseContext context, NativeHandle ped)
    {
        int max = Math.Max(200, context.Call(GET_PED_MAX_HEALTH, ped).Int32);
        context.Call(SET_ENTITY_HEALTH, ped, max, default(NativeHandle), false, false);
        return max;
    }

    // Rows whose right-hand text changes while the page is open.
    internal static void Live(this Page page, string label, string help, Func<string> badge, Action run,
        bool confirm = false) =>
        page.Rows.Add(new(label, help, RowKind.Action, badge, _ => run(), Confirm: confirm));

    internal static void Link(this Page page, string label, string help, string target, Func<string> badge) =>
        page.Rows.Add(new(label, help, RowKind.Submenu, badge, Target: target));
}
