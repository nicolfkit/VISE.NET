using System.Numerics;
using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.World;

internal sealed partial class WorldArea : IMenuArea
{
    private Menu _menu = null!;
    private ViseContext Context => _menu.Context;

    private float _timeScale = 1, _clockSpeed = 1;
    private bool _blackout, _hideRadar, _revealMap, _frozen, _pauseZone;
    private int? _originalMsPerMinute;
    private double _timeScaleTimer;
    // Only state this session actually changed is put back on unload.
    private bool _touchedTimeScale;

    private static float Clamp(float value, float min, float max, float fallback) =>
        float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    public void Register(Menu menu)
    {
        _menu = menu;
        var page = menu.Root(100, "world", "WORLD & TIME", "World & Time",
            "Loaded weather presets, water, visual FX, traffic, clock.");
        page.Submenu("Free-Cam / Photo Mode",
            "Smooth WASD + mouse/stick flight, speed presets, roll tilt, 20-120 deg FOV, Hide HUD, Pause Clock & Camera Warp.",
            "camera_freecam");
        page.Submenu("Mission Replay / Stage Launcher",
            "Verified 1.0.2.1 story mission catalog, Stage 1/0 picker, active-mission save guard, thread controls & trigger warps.",
            "world_missions");
        page.Submenu("Zones & Pathfind", "Live Leonida area/street hash, road warps, minimap zone & density.", "world_zones");
        page.Submenu("Weather", "Apply live loaded weather types via SET_CURR_WEATHER_STATE.", "world_weather");
        page.Submenu("Time", "Jump to time presets, step hours, pause, or scale clock speed.", "world_time");
        page.Submenu("Ocean & Water", "Beaufort waves (-1..12), Flood Leonida (-10..+100m), wave calm.", "world_water");
        page.Submenu("Audio & Radio", "Skip radio forward (+5 min), turn vehicle radio off, inspect hash.", "world_audio");
        page.Submenu("Visual FX / PostFX", "Verified 1.0.2.1 AnimPostFX stacks, vision modes, and timecycles.", "world_fx");
        page.Submenu("Traffic & Population", "Ghost Town 0x, Rush Hour 3x cap bypass, ped crowds, Clear Area.", "world_pop");
        page.Submenu("World Chaos",
            "Rage drivers, armed pedestrians, traffic pace, gang ambush, long-arm bypass, wanted floor, and dispatch.",
            "world_chaos");
        page.Submenu("Object Spawner", "Place props and manage saved layouts.", "obj_spawner");
        page.Submenu("Carry / Telekinesis Throw",
            "Pick up nearest NPC or vehicle, float smoothly in front of camera, drop gently, or throw forward.",
            "world_carry");
        page.Submenu("Sandbox Toys",
            "Shockwave, Force Field, Gravity Inverter, Tornado, Black Hole, Super Punch, Ground Slam, Ejector Seat, Earthquake & more.",
            "world_sandbox");

        page.Section("ATMOSPHERE PRESETS");
        foreach (var preset in Atmospheres)
            page.Action(preset.Name, preset.Description, () => ApplyAtmosphere(preset), badge: preset.Badge);
        page.Action("Reset to Live Weather & Clock",
            "Restores dynamic live weather, resumes the clock, clears wetness/wind overrides, and sets ocean waves to Auto.",
            ResetAtmosphere);

        page.Section("WORLD CONTROLS");
        page.Slider("Time Scale / Slow-Mo", "Adjusts simulation speed from 0.05x to 1.00x (guards against 0.0 lock).",
            () => _timeScale, SetTimeScale, .05f, 1, .05f, "0.00x");
        SlowMotion(page);
        Blackout(page);
        page.Toggle("Hide Radar / Minimap",
            "Toggles minimap visibility via MAP::_SET_SHOW_MINIMAP_OVERRIDE (restored on unload).",
            () => _hideRadar, v =>
            {
                if (Context.Call(SET_SHOW_MINIMAP_OVERRIDE, !v).Ok) _hideRadar = v;
            });
        page.Toggle("Reveal Full Map (Hide Fog of War)",
            "Reveals the entire pause map and minimap by hiding fog of war via MAP::SET_MINIMAP_HIDE_FOW (restored on unload).",
            () => _revealMap, v =>
            {
                if (!Context.Call(SET_MINIMAP_HIDE_FOW, v).Ok) return;
                _revealMap = v;
                _menu.Toast(v ? "Full map revealed (Fog of War hidden)" : "Map Fog of War restored");
            });
        page.Toggle("Show Bookmark Blips on Minimap",
            "Displays minimap blips for all saved bookmarks & locations. Removed when off or unloaded.",
            () => _menu.BookmarkBlips, v => _menu.BookmarkBlips = v);
        foreach (float radius in (float[])[50, 150])
            page.Action($"Clear Area ({radius:0}m)",
                "Clears non-protected peds, vehicles, fires, and decals around your position (spares player, current vehicle, and story missions).",
                () => ClearArea(ClearMode.Everything, radius));
        page.Action("Gravity Well / Black Hole Pulse", "Creates a gravity well 12m ahead of your character.", GravityWell);
        page.Action("Trigger Explosion Ahead",
            "Triggers the active verified 1.0.2.1 eExplosionTag 12m ahead via 7-cell FIRE::ADD_EXPLOSION.", Explosion);

        RegisterZones(menu.Add("world_zones", "ZONES & PATHFIND"));
        menu.Dynamic("world_weather", "WEATHER", (p, _) => BuildWeather(p));
        RegisterTime(menu.Add("world_time", "TIME OF DAY"));
        RegisterWater(menu.Add("world_water", "OCEAN & WATER"));
        RegisterAudio(menu.Add("world_audio", "AUDIO & RADIO"));
        RegisterFx(menu.Add("world_fx", "VISUAL FX / POSTFX"));
        RegisterPopulation(menu.Add("world_pop", "TRAFFIC & POPULATION"));
        RegisterChaos(menu.Add("world_chaos", "WORLD CHAOS"));
    }

    private NativeHandle ReadyPlayer()
    {
        var ped = _menu.Player();
        if (!ped.IsValid) _menu.Toast("Local player not ready");
        return ped;
    }

    private void SetTimeScale(float value)
    {
        _timeScale = Clamp(value, .05f, 1, 1);
        if (Context.Call(SET_TIME_SCALE, _timeScale).Ok) _touchedTimeScale = true;
    }

    private void SlowMotion(Page page)
    {
        float[] scales = [1, .5f, .25f, .1f];
        page.Choice("Slow-Motion Preset",
            "Quick-select simulation time scale: 1.0x (Normal), 0.5x (Half), 0.25x (Bullet-Time), or 0.1x (Ultra Slow). Restored to 1.0x on unload.",
            ["1.0x", "0.5x", "0.25x", "0.1x"],
            () => Array.IndexOf(scales, scales.MinBy(s => Math.Abs(s - _timeScale))),
            i =>
            {
                SetTimeScale(scales[i]);
                _menu.Toast(FormattableString.Invariant($"Time Scale: {_timeScale:0.00}x"));
            });
    }

    private void Blackout(Page page) =>
        page.Toggle("Blackout / Disable Far Lights", "Disables distant artificial world lights.", () => _blackout, v =>
        {
            if (Context.Call(DISABLE_FAR_ARTIFICIAL_LIGHTS, v).Ok) _blackout = v;
        });

    private bool Ahead(float height, out NativeHandle ped, out Vector3 point)
    {
        point = default;
        ped = ReadyPlayer();
        if (!ped.IsValid || !_menu.Entities.Position(ped, out var position)) return false;
        var forward = Context.Call(GET_ENTITY_FORWARD_VECTOR, ped);
        if (!forward.Ok || !Entities.Finite(forward.Vector)) return false;
        point = new(position.X + forward.Vector.X * 12, position.Y + forward.Vector.Y * 12, position.Z + height);
        return true;
    }

    private void GravityWell()
    {
        if (!Ahead(1.5f, out var ped, out var point)) return;
        if (Context.Call(CREATE_GRAVITY_WELL, 0, ped, point.X, point.Y, point.Z, 30f, 65f, 5f, true).Ok)
            _menu.Toast("Gravity well triggered!");
    }

    private void Explosion()
    {
        if (!Ahead(.5f, out _, out var point)) return;
        // The tag is chosen on the Weapon Menu and shared through this file.
        var tag = Weapon.ExplosionSelection.Read(_menu);
        if (Context.Call(ADD_EXPLOSION, point, tag.Id, 1f, true, false, .4f).Ok)
            _menu.Toast("Explosion: " + tag.FriendlyName);
    }

    public void Tick(double seconds)
    {
        if (_timeScale < .99f && (_timeScaleTimer += seconds) >= .5)
        {
            _timeScaleTimer = 0;
            Context.Call(SET_TIME_SCALE, _timeScale);
        }
        TickZones(seconds);
        TickPopulation(seconds);
        TickChaos(seconds);
    }

    public void Restore()
    {
        if (!Context.CanInvokeNatives) return;
        RestoreChaos();
        RestorePopulation();
        RestoreFx();
        RestoreWater();
        RestoreAtmosphere();
        if (_touchedTimeScale) Context.Call(SET_TIME_SCALE, 1f);
        if (_originalMsPerMinute is int ms) Context.Call(SET_MS_PER_GAME_MINUTE, ms);
        if (_blackout) Context.Call(DISABLE_FAR_ARTIFICIAL_LIGHTS, false);
        if (_hideRadar) Context.Call(SET_SHOW_MINIMAP_OVERRIDE, true);
        if (_revealMap) Context.Call(SET_MINIMAP_HIDE_FOW, false);
        if (_pauseZone) Context.Call(MAP_SET_PAUSEMAP_ZONE_OVERRIDE, false);
        _touchedTimeScale = _blackout = _hideRadar = _revealMap = _pauseZone = false;
        _originalMsPerMinute = null;
        _timeScale = _clockSpeed = 1;
    }
}
