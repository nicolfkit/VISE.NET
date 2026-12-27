// VISE 2b9fe256 trainer.cpp protagonist recovery (letilav0, MIT).
using Vise;
using ViseMenu.Data;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Wardrobe;

internal sealed partial class Wardrobe
{
    private const uint Jason = ProtagonistSwitch.Jason, Lucia = ProtagonistSwitch.Lucia;

    private void RecoveryRows(Page page)
    {
        if (_menu.Calls.Available)
            page.Toggle("Save Protection",
                "Pauses model changes during a detected story save and warns about saving while disguised. Restore before saving.",
                () => Morph.Protect, on => Morph.Protect = on);
        page.Action("Restore Original Protagonist",
            "Return to the Jason or Lucia ped preserved by Model Changer before saving.",
            () => Morph.RestoreCommand(), badge: "RESTORE");
        page.Action("Restore Character (Failsafe)",
            "Restores the protagonist and resets visibility, props, physics, tasks, camera and control.",
            Failsafe, badge: "FAILSAFE");
    }

    private void SwapRows(Page page)
    {
        page.Action("Restore Jason", "1-click safe recovery back to Jason protagonist ped.",
            () => RestoreAs(Jason), badge: "JASON");
        page.Action("Restore Lucia", "1-click safe recovery back to Lucia protagonist ped.",
            () => RestoreAs(Lucia), badge: "LUCIA");
    }

    private uint CurrentCharacter() => C.Call(GET_PLAYER_CHARACTER_HASH, 0).UInt32;

    private void RestoreAs(uint target)
    {
        if (Morph.Restore(true) && CurrentCharacter() == target)
        {
            _menu.Toast("Restored " + ProtagonistSwitch.Name(target));
            return;
        }
        _menu.Protagonist.Swap(target);
    }

    private void Failsafe() => WithPlayer(_ =>
    {
        bool restored = Morph.Restore(true);
        var ped = _menu.Player();
        if (!ped.IsValid) return;
        Morph.Unpark(ped);
        C.Call(RESET_ALL_PED_PROPS_VISIBILITY, ped);
        C.Call(CLEAR_PED_BLOOD_DAMAGE, ped);
        C.Call(CLEAR_PED_WETNESS, ped);
        C.Call(CLEAR_PED_TASKS_IMMEDIATELY, ped, false, false);
        C.Call(RENDER_SCRIPT_CAMS, false, false, 0, true, false, 0);
        C.Call(CLEAR_FOCUS);
        C.Call(SET_PLAYER_CONTROL, 0, true, 0);
        _menu.Toast(restored ? "Character Failsafe: restored protagonist, visibility, physics & control"
            : "Character Failsafe: restored visibility, physics, props & control");
    });
}
