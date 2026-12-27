using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.World;

// Weather, clock and atmosphere presets.
internal sealed partial class WorldArea
{
    private const ulong WeatherCountRva = 0x0AB45E80, WeatherTableRva = 0x0AB45EB8,
        WeatherFrozenRva = 0x0AB461D0, ClockPausedRva = 0x092E0031;

    private sealed record Atmosphere(string Name, string Description, string Badge, int Hour, int Minute,
        string Weather, string Fallback, int Beaufort);

    private static readonly Atmosphere[] Atmospheres =
    [
        new("Vice Sunset", "18:30 golden dusk + Clear sky + calm ocean waves (Beaufort 1).", "18:30 | Clear",
            18, 30, "clear", "sunny", 1),
        new("Neon Midnight Storm", "01:00 midnight + Thunder storm + rough ocean swells (Beaufort 7).", "01:00 | Thunder",
            1, 0, "thunder", "rain", 7),
        new("Golden Sunrise", "06:30 sunrise + Sunny sky + light breeze waves (Beaufort 2).", "06:30 | Sunny",
            6, 30, "sunny", "clear", 2),
        new("Tropical Hurricane", "15:00 tropical storm + Hurricane/Rain + violent Beaufort 11 ocean waves.",
            "15:00 | Beaufort 11", 15, 0, "hurricane", "rain", 11)
    ];

    private static readonly string[] WeatherNames =
    [
        "Sun", "Sunny", "Clear", "Extra Sunny", "Clouds", "Cloudy", "Overcast", "Rain", "Drizzle", "Hail",
        "Thunder", "Thunderstorm", "Wind", "Fog", "Foggy", "Misty", "Hurricane", "Smog", "Snow"
    ];

    private uint[] _weathers = [];
    private (uint Previous, uint Next, float Blend, bool Frozen)? _originalWeather;
    private float _wetness, _wind;
    private bool _touchedSurface;

    private static uint Hash(string name) => (uint)Vise.ViseContext.Joaat(name);

    private static string WeatherLabel(uint hash)
    {
        foreach (string name in WeatherNames)
            if (Hash(name.Replace(" ", "")) == hash) return name;
        return $"Weather 0x{hash:X8}";
    }

    private void LoadWeathers()
    {
        var found = new List<uint>();
        var memory = _menu.Memory;
        if (memory.ReadRva(WeatherCountRva, out uint count) && count is > 0 and <= 512 &&
            memory.ReadRva(WeatherTableRva, out ulong table) && table != 0)
            for (uint i = 0; i < count && memory.Read(table + i * 0x38UL, out uint hash); i++)
                if (hash != 0 && !found.Contains(hash)) found.Add(hash);
        _weathers = [.. found];
    }

    private void CaptureWeather()
    {
        if (_originalWeather != null) return;
        var previous = new Vise.NativeOut<uint>();
        var next = new Vise.NativeOut<uint>();
        var blend = new Vise.NativeOut<float>();
        if (!Context.Call(GET_CURR_WEATHER_STATE, previous, next, blend).Ok) return;
        bool frozen = _menu.Memory.ReadRva(WeatherFrozenRva, out byte flag)
            ? flag != 0 : Context.Call(GET_WEATHER_TYPE_FROZEN).Bool;
        _originalWeather = (previous.Value, next.Value, blend.Value, frozen);
    }

    private bool SetWeather(uint hash)
    {
        CaptureWeather();
        // Never change weather we could not put back.
        return _originalWeather != null && Context.Call(SET_CURR_WEATHER_STATE, hash, hash, 0f, true).Ok;
    }

    private void RestoreWeather()
    {
        if (_originalWeather is not { } original) return;
        Context.Call(SET_CURR_WEATHER_STATE, original.Previous, original.Next, original.Blend, original.Frozen);
        _originalWeather = null;
    }

    private bool PauseClock(bool paused)
    {
        bool ok = Context.Call(PAUSE_CLOCK, paused).Ok;
        // The native is a no-op without a script handler; upstream then writes the flag directly.
        if (_menu.Memory.Resolve(ClockPausedRva, 1, out ulong address))
            ok |= _menu.Memory.Write(address, (byte)(paused ? 1 : 0));
        if (ok) _frozen = paused;
        return ok;
    }

    private void SetClock(int hour, int minute) => Context.Call(SET_CLOCK_TIME, hour, minute, 0, true);

    private void ApplyAtmosphere(Atmosphere preset)
    {
        if (_weathers.Length == 0) LoadWeathers();
        uint weather = Hash(preset.Weather), fallback = Hash(preset.Fallback);
        if (_weathers.Length > 0 && !_weathers.Contains(weather) && _weathers.Contains(fallback)) weather = fallback;
        SetClock(preset.Hour, preset.Minute);
        SetWeather(weather);
        SetBeaufort(preset.Beaufort);
        _menu.Toast("Atmosphere: " + preset.Name);
    }

    private void ClearSurfaceOverrides()
    {
        _wetness = _wind = 0;
        Context.Call(CLEAR_WETNESS_OVERRIDE);
        Context.Call(SET_WIND_SPEED, -1f);
        _touchedSurface = false;
    }

    private void ResetAtmosphere()
    {
        RestoreWeather();
        ClearSurfaceOverrides();
        PauseClock(false);
        SetBeaufort(-1);
        _menu.Toast("Atmosphere reset to live weather & clock");
    }

    private void RestoreAtmosphere()
    {
        RestoreWeather();
        if (_touchedSurface) ClearSurfaceOverrides();
        if (_frozen) PauseClock(false);
    }

    private void BuildWeather(Page page)
    {
        if (_weathers.Length == 0) LoadWeathers();
        void Apply(uint hash, string label)
        {
            if (SetWeather(hash)) _menu.Toast("Weather: " + label);
            else _menu.Toast("Could not capture the current weather");
        }
        if (_weathers.Length > 0)
        {
            page.Section($"LOADED WEATHER TYPES ({_weathers.Length})");
            foreach (uint hash in _weathers)
            {
                string label = WeatherLabel(hash);
                page.Action(label, "Applies loaded 1.0.2.1 weather via 4-arg SET_CURR_WEATHER_STATE.",
                    () => Apply(hash, label), badge: $"0x{hash:X8}");
            }
        }
        else
        {
            page.Section("STANDARD WEATHER PRESETS");
            foreach (string name in (string[])["sunny", "clear", "clouds", "overcast", "rain", "thunder", "fog", "hurricane"])
            {
                uint hash = Hash(name);
                string label = WeatherLabel(hash);
                page.Action(label, "Applies weather preset via 4-arg SET_CURR_WEATHER_STATE.", () => Apply(hash, label));
            }
        }
        page.Section("WEATHER CONTROLS");
        page.Action("Restore Original Weather", "Restores the weather state, wetness, and wind speed overrides.", () =>
        {
            RestoreWeather();
            ClearSurfaceOverrides();
            _menu.Toast("Weather restored");
        });
        page.Action("Refresh Loaded Weather List", "Re-reads the live 1.0.2.1 weather hash table.", () =>
        {
            LoadWeathers();
            _menu.Toast($"Loaded {_weathers.Length} weather types");
        });
        page.Action("Force Lightning Flash", "Triggers an immediate lightning flash in the sky.", () =>
        {
            if (Context.Call(FORCE_LIGHTNING_FLASH).Ok) _menu.Toast("Lightning flash!");
        });
        page.Slider("Surface Wetness Override",
            "Overrides world surface wetness (0.0 dry to 1.0 soaked; binary-verified 0xA0A82DD5D52BBF6E).",
            () => _wetness, v =>
            {
                _wetness = Clamp(v, 0, 1, 0);
                _touchedSurface |= Context.Call(SET_WETNESS_OVERRIDE, _wetness).Ok;
            }, 0, 1, .1f, "0.0");
        page.Action("Clear Surface Wetness Override",
            "Restores dynamic weather-driven surface wetness (binary-verified 0xA117AF47CF2C2E11).", () =>
            {
                _wetness = 0;
                if (Context.Call(CLEAR_WETNESS_OVERRIDE).Ok) _menu.Toast("Surface wetness override cleared");
            });
        page.Slider("Wind Speed", "Sets minimum global wind speed floor (0.0 to 50.0).", () => _wind, v =>
        {
            _wind = Clamp(v, 0, 50, 0);
            _touchedSurface |= Context.Call(SET_WIND_SPEED, _wind).Ok;
        }, 0, 50, 5);
    }

    private void RegisterTime(Page page)
    {
        foreach (var (label, hour, minute) in ((string, int, int)[])
        [
            ("Morning (08:00)", 8, 0), ("Noon (12:00)", 12, 0), ("Afternoon (16:00)", 16, 0),
            ("Sunset (19:30)", 19, 30), ("Night (23:00)", 23, 0), ("Midnight (00:00)", 0, 0)
        ])
            page.Action(label, "Sets the in-game clock to this time via 4-arg CLOCK::SET_CLOCK_TIME.", () =>
            {
                SetClock(hour, minute);
                _menu.Toast("Time: " + label);
            });
        page.Section("CLOCK CONTROLS");
        void Step(int delta)
        {
            var hours = Context.Call(GET_CLOCK_HOURS);
            if (!hours.Ok) return;
            int hour = (hours.Int32 % 24 + delta + 24) % 24;
            int minute = Math.Clamp(Context.Call(GET_CLOCK_MINUTES).Int32, 0, 59);
            SetClock(hour, minute);
            _menu.Toast($"Time: {hour:00}:{minute:00}");
        }
        page.Action("+1 Hour", "Advances the in-game clock by one hour.", () => Step(1));
        page.Action("-1 Hour", "Rewinds the in-game clock by one hour.", () => Step(-1));
        page.Toggle("Freeze Time", "Pauses progression of the in-game clock via PAUSE_CLOCK(bool).", () => _frozen,
            v => _menu.Toast(PauseClock(v) ? v ? "Clock paused" : "Clock resumed" : "Clock pause failed"));
        SlowMotion(page);
        page.Slider("Clock Speed", "Scales how fast in-game minutes pass (0.2x to 10.0x).", () => _clockSpeed, v =>
        {
            _clockSpeed = Clamp(v, .2f, 10, 1);
            if (_originalMsPerMinute == null)
            {
                int current = Context.Call(GET_MS_PER_GAME_MINUTE).Int32;
                if (current is >= 1 and <= 600000) _originalMsPerMinute = current;
            }
            if (_originalMsPerMinute is int original)
                Context.Call(SET_MS_PER_GAME_MINUTE,
                    (int)Math.Clamp(Math.Round(original / (double)_clockSpeed), 1, 600000));
        }, .2f, 10, .2f, "0.0x");
    }
}
