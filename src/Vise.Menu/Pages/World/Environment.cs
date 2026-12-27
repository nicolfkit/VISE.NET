using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.World;

// Ocean, visual effects and radio.
internal sealed partial class WorldArea
{
    private int _beaufort = -1, _station;
    private float _waterHeight, _waveScale = 1, _timecycle = 1;
    private bool _touchedWater, _night, _thermal, _touchedTimecycle;
    private readonly HashSet<uint> _postFx = [];
    private uint _radioHash;

    private static readonly string[] BeaufortLabels =
    [
        "Auto", "0 Glassy Calm", "1 Light Air", "2 Light Breeze", "3 Gentle", "4 Moderate", "5 Fresh",
        "6 Strong", "7 Near Gale", "8 Gale", "9 Strong Gale", "10 Storm", "11 Violent", "12 Hurricane"
    ];

    private void SetBeaufort(int value)
    {
        _beaufort = Math.Clamp(value, -1, 12);
        if (Context.Call(OVERRIDE_OCEAN_BEAUFORT_SCALE, _beaufort, _beaufort >= 0).Ok) _touchedWater = true;
    }

    private void SetWaterHeight(float value)
    {
        _waterHeight = Clamp(value, -10, 100, 0);
        if (Context.Call(SET_GLOBAL_WATER_HEIGHT_OFFSET, _waterHeight).Ok) _touchedWater = true;
    }

    private void RegisterWater(Page page)
    {
        page.Choice("Ocean Wave Intensity (Beaufort)",
            "Ocean wave spectrum (-1 Auto, 0 Glassy Calm .. 12 Hurricane) via WATER::_OVERRIDE_OCEAN_BEAUFORT_SCALE.",
            BeaufortLabels, () => _beaufort + 1, i => SetBeaufort(i - 1));
        page.Section("OCEAN PRESETS");
        foreach (var (label, help, value, toast) in ((string, string, int, string)[])
        [
            ("Glassy Calm Ocean (0)", "Flat mirror water.", 0, "Ocean: Glassy Calm"),
            ("Rough Seas (6)", "Strong breeze swells.", 6, "Ocean: Rough Seas"),
            ("Hurricane Waves (12)", "Maximum storm waves.", 12, "Ocean: Hurricane Waves"),
            ("Auto Ocean Waves (-1)", "Restores dynamic weather waves.", -1, "Ocean: Auto waves")
        ])
            page.Action(label, help, () =>
            {
                SetBeaufort(value);
                _menu.Toast(toast);
            });
        page.Section("FLOOD LEONIDA & WAVE SCALER");
        page.Slider("Global Water Height Offset (Flood)",
            "Flood Leonida! Global water elevation delta (-10.0m to +100.0m) via WATER::_SET_GLOBAL_WATER_HEIGHT_OFFSET.",
            () => _waterHeight, SetWaterHeight, -10, 100, 1, "0.0 m");
        page.Action("Reset Water Level (0m)", "Quickly resets global water height offset back to 0.0m.", () =>
        {
            SetWaterHeight(0);
            _menu.Toast("Water level reset (0.0m)");
        });
        page.Slider("Calmed Wave Height Scaler",
            "Calmed-zone wave height multiplier (0.1x to 5.0x, strictly > 0.0) via WATER::SET_CALMED_WAVE_HEIGHT_SCALER.",
            () => _waveScale, v =>
            {
                _waveScale = Clamp(v, .1f, 5, 1);
                if (Context.Call(SET_CALMED_WAVE_HEIGHT_SCALER, _waveScale).Ok) _touchedWater = true;
            }, .1f, 5, .1f, "0.00x");
        page.Action("Reset All Water Overrides",
            "Restores Beaufort Auto (-1), 0.0m height offset, 1.0x calmed wave scaler.", () =>
            {
                ResetWater();
                _menu.Toast("All water overrides reset");
            });
    }

    private void ResetWater()
    {
        _beaufort = -1;
        _waterHeight = 0;
        _waveScale = 1;
        Context.Call(OVERRIDE_OCEAN_BEAUFORT_SCALE, -1, false);
        Context.Call(SET_GLOBAL_WATER_HEIGHT_OFFSET, 0f);
        Context.Call(SET_CALMED_WAVE_HEIGHT_SCALER, 1f);
        Context.Call(CLEAR_WATER_EFFECT_AREAS);
        Context.Call(RESET_WATER_GRID_CENTRE);
        _touchedWater = false;
    }

    private void RestoreWater()
    {
        if (_touchedWater) ResetWater();
    }

    private void SetNight(bool value)
    {
        if (Context.Call(SET_NIGHTVISION, value).Ok) _night = value;
    }

    private void SetThermal(bool value)
    {
        if (Context.Call(SET_THERMAL_VISION_ACTIVE, value).Ok) _thermal = value;
    }

    private void RegisterFx(Page page)
    {
        page.Section("VISION MODES");
        page.Toggle("Night Vision", "Toggles night vision post-processing via GRAPHICS::SET_NIGHTVISION.", () => _night, v =>
        {
            SetNight(v);
            _menu.Toast(v ? "Night Vision ON" : "Night Vision OFF");
        });
        page.Toggle("Thermal Vision", "Toggles thermal vision via GRAPHICS::_SET_THERMAL_VISION_ACTIVE.", () => _thermal, v =>
        {
            SetThermal(v);
            _menu.Toast(v ? "Thermal Vision ON" : "Thermal Vision OFF");
        });
        Blackout(page);
        page.Section("ANIMPOSTFX STACKS (1.0.2.1)");
        foreach (var (hash, name, help) in ((uint, string, string)[])
        [
            (0xBA6F5E18, "NightVision", "Binary-verified 1.0.2.1 NightVision AnimPostFX stack (0xBA6F5E18)."),
            (0x26B87DAC, "ThermalVision", "Binary-verified 1.0.2.1 ThermalVision AnimPostFX stack (0x26B87DAC)."),
            (0x15B714F1, "CamPushInNeutral", "Binary-verified 1.0.2.1 camera push-in AnimPostFX stack (0x15B714F1)."),
            (0x4C70DCAA, "PlayerImpactFall", "Binary-verified 1.0.2.1 fall impact AnimPostFX stack (0x4C70DCAA)."),
            (0xB2895E1B, "SwitchHUDIn", "Binary-verified 1.0.2.1 character-switch HUD AnimPostFX stack (0xB2895E1B).")
        ])
            page.Toggle(name, help, () => _postFx.Contains(hash), v =>
            {
                if (!Context.Call(v ? PLAY_ANIMPOSTFX_STACKHASH : STOP_ANIMPOSTFX_STACKHASH, hash).Ok) return;
                if (v) _postFx.Add(hash);
                else _postFx.Remove(hash);
                _menu.Toast((v ? "PostFX ON: " : "PostFX OFF: ") + name);
            });
        page.Action("Stop All PostFX", "Stops all active script-layer AnimPostFX stacks via GRAPHICS::ANIMPOSTFX_STOP_ALL.", () =>
        {
            SetNight(false);
            SetThermal(false);
            if (!Context.Call(ANIMPOSTFX_STOP_ALL).Ok) return;
            _postFx.Clear();
            _menu.Toast("Stopped all AnimPostFX");
        });
        page.Section("TIMECYCLE MODIFIER");
        page.Slider("Timecycle Strength", "Adjusts active timecycle modifier blend weight (0.0 to 2.0).", () => _timecycle, v =>
        {
            _timecycle = Clamp(v, 0, 2, 1);
            _touchedTimecycle |= Context.Call(SET_TIMECYCLE_MODIFIER_STRENGTH, _timecycle).Ok;
        }, 0, 2, .1f, "0.0");
        page.Action("Clear Timecycle Modifier",
            "Clears the active timecycle modifier via GRAPHICS::CLEAR_TIMECYCLE_MODIFIER.", () =>
            {
                if (Context.Call(CLEAR_TIMECYCLE_MODIFIER).Ok) _menu.Toast("Timecycle modifier cleared");
            });
        page.Section("TIMECYCLE PRESETS");
        foreach (var (name, display) in ((string, string)[])
        [
            ("uw_tc_mod", "Underwater Tint"), ("underwater", "Deep Underwater"), ("PhotoMode", "Photo Mode"),
            ("Binoculars", "Binoculars"), ("drunk", "Drunk Haze"), ("player_healthlow", "Low Health"),
            ("damage", "Damage Flash")
        ])
            page.Action(display, $"Applies timecycle '{name}'.", () =>
            {
                if (!Context.Call(SET_TIMECYCLE_MODIFIER_BY_HASH, Hash(name)).Ok) return;
                Context.Call(SET_TIMECYCLE_MODIFIER_STRENGTH, 1f);
                _touchedTimecycle = true;
                _menu.Toast("Timecycle: " + display);
            }, badge: name);
        page.Action("Reset All Visual FX", "Clears vision modes, AnimPostFX, and timecycle modifier.", () =>
        {
            ResetFx();
            _menu.Toast("All visual FX reset");
        });
    }

    private void ResetFx()
    {
        SetNight(false);
        SetThermal(false);
        Context.Call(ANIMPOSTFX_SUSPEND_UPDATES, false);
        Context.Call(ANIMPOSTFX_STOP_ALL);
        Context.Call(CLEAR_TIMECYCLE_MODIFIER);
        Context.Call(SET_TIMECYCLE_MODIFIER_STRENGTH, 1f);
        _postFx.Clear();
        _timecycle = 1;
        _touchedTimecycle = false;
    }

    private void RestoreFx()
    {
        if (_night || _thermal || _touchedTimecycle || _postFx.Count > 0) ResetFx();
    }

    private static string Station(uint hash) => hash is 0 or 0x077E9145 ? "OFF" : $"0x{hash:X8}";

    private void RegisterAudio(Page page)
    {
        page.Section("RADIO STATUS (1.0.2.1)");
        page.Action("Current Radio Station Hash",
            "Queries AUDIO::_GET_PLAYER_RADIO_STATION_HASH (0x0329D4DB2FC4C2D5) and unlocked station count.", () =>
            {
                var station = Context.Call(GET_PLAYER_RADIO_STATION_HASH);
                if (!station.Ok)
                {
                    _menu.Toast("Natives unavailable");
                    return;
                }
                _radioHash = station.UInt32;
                int unlocked = Math.Max(0, Context.Call(GET_NUM_UNLOCKED_RADIO_STATIONS).Int32);
                _menu.Toast($"Radio Station: {Station(_radioHash)} | Unlocked: {unlocked}");
            });
        page.Status(() => "Station: " + Station(_radioHash));
        page.Section("RADIO CONTROLS");
        page.Action("Skip Radio Forward (+5 min)",
            "Advances active radio playback by 300.0s via AUDIO::SKIP_RADIO_FORWARD (0x71D163DA92244226).", () =>
            {
                if (Context.Call(SKIP_RADIO_FORWARD).Ok) _menu.Toast("Skipped radio forward (+5 min)");
            }, badge: "+300s");
        void Tune(Func<uint> station, string message)
        {
            var vehicle = _menu.Entities.Vehicle(_menu.Player());
            if (!vehicle.IsValid)
            {
                _menu.Toast("Not in a vehicle");
                return;
            }
            uint hash = station();
            if (hash == 0 || !Context.Call(CHANGE_ENTITY_RADIO_STATION, vehicle, hash, true, false).Ok) return;
            _radioHash = hash;
            _menu.Toast(message.Length > 0 ? message : "Tuned vehicle radio: " + Station(hash));
        }
        page.Action("Turn Vehicle Radio Off",
            "Tunes current vehicle to OFF (0x077E9145) via AUDIO::_CHANGE_ENTITY_RADIO_STATION.",
            () => Tune(() => 0x077E9145, "Vehicle radio turned OFF (0x077E9145)"), badge: "0x077E9145");
        page.Action("Next Unlocked Vehicle Station",
            "Cycles unlocked runtime stations via GET_RADIO_STATION_NAME + _CHANGE_ENTITY_RADIO_STATION.",
            () => Tune(() =>
            {
                int count = Context.Call(GET_NUM_UNLOCKED_RADIO_STATIONS).Int32;
                if (count <= 0)
                {
                    _menu.Toast("No unlocked radio stations reported");
                    return 0;
                }
                int index = _station % count;
                _station = (index + 1) % count;
                uint hash = Context.Call(GET_RADIO_STATION_NAME, index).UInt32;
                if (hash == 0) _menu.Toast("Station index returned empty hash");
                return hash;
            }, ""));
    }
}
