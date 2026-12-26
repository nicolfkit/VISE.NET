using Vise.Interop;

namespace Vise.Manager;

// Port of disableGameControlsWhileOpen in VISE's vise-console (2b9fe256).
// Copyright (c) 2026 letilav0, MIT. See LICENSE.
internal static unsafe class GameControls
{
    private const ulong DisableControlAction = 0xF863094301664992;
    private static readonly uint[] Controls = Array.ConvertAll(new[]
    {
        "INPUT_MOVE_LR", "INPUT_MOVE_UD", "INPUT_MOVE_UP_ONLY", "INPUT_MOVE_DOWN_ONLY",
        "INPUT_MOVE_LEFT_ONLY", "INPUT_MOVE_RIGHT_ONLY", "INPUT_SPRINT", "INPUT_JUMP",
        "INPUT_DUCK", "INPUT_ENTER", "INPUT_VEH_EXIT", "INPUT_VEH_ACCELERATE",
        "INPUT_VEH_BRAKE", "INPUT_VEH_MOVE_LR", "INPUT_VEH_MOVE_UD", "INPUT_VEH_HANDBRAKE",
        "INPUT_VEH_HORN", "INPUT_VEH_ATTACK", "INPUT_VEH_AIM", "INPUT_ATTACK", "INPUT_AIM",
        "INPUT_RELOAD", "INPUT_COVER", "INPUT_MELEE_ATTACK_LIGHT", "INPUT_MELEE_ATTACK_HEAVY",
        "INPUT_PHONE", "INPUT_CELLPHONE_CANCEL", "INPUT_OPEN_WHEEL_MENU", "INPUT_CHARACTER_WHEEL",
        "INPUT_SELECT_WEAPON", "INPUT_NEXT_CAMERA", "INPUT_LOOK_BEHIND", "INPUT_CONTEXT",
        "INPUT_CONTEXT_Y", "INPUT_HUD_SPECIAL", "INPUT_SPECIAL_ABILITY",
        "INPUT_FRONTEND_PAUSE", "INPUT_FRONTEND_PAUSE_ALTERNATE", "INPUT_FRONTEND_UP",
        "INPUT_FRONTEND_DOWN", "INPUT_FRONTEND_LEFT", "INPUT_FRONTEND_RIGHT",
        "INPUT_FRONTEND_ACCEPT", "INPUT_FRONTEND_CANCEL", "INPUT_FRONTEND_X", "INPUT_FRONTEND_Y",
        "INPUT_GAME_MENU_UP", "INPUT_GAME_MENU_DOWN", "INPUT_GAME_MENU_LEFT", "INPUT_GAME_MENU_RIGHT",
        "INPUT_GAME_MENU_ACCEPT", "INPUT_GAME_MENU_CANCEL", "INPUT_GAME_MENU_OPTION",
        "INPUT_GAME_MENU_TAB_LEFT", "INPUT_GAME_MENU_TAB_RIGHT",
    }, Hash);

    private static uint Hash(string name)
    {
        unchecked
        {
            uint h = 0;
            foreach (char ch in name)
            {
                h += (uint)(ch is >= 'A' and <= 'Z' ? ch + 32 : ch);
                h += h << 10;
                h ^= h >> 6;
            }
            h += h << 3;
            h ^= h >> 11;
            h += h << 15;
            return h;
        }
    }

    // Only the script tick can invoke natives. Disabling a control lasts one frame.
    internal static void Disable(HostApiV1* host)
    {
        if (host->InvokeNative == null || !ViseContext.QueryCapability(host, "natives"u8))
            return;

        ReadOnlySpan<uint> groups = [0, 2];
        foreach (uint group in groups)
        foreach (uint control in Controls)
        {
            NativeCtxV1 call = new() { Size = (uint)sizeof(NativeCtxV1), ArgCount = 3 };
            call.Args[0] = group;
            call.Args[1] = control;
            call.Args[2] = 1;
            host->InvokeNative(host->Ctx, DisableControlAction, &call);
        }
    }
}
