using System.Numerics;
using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Shell;

internal sealed partial class ShellArea
{
    private sealed class Window
    {
        private readonly double[] _samples = new double[64];
        private int _count, _index;
        private double _sum;
        internal double Last, Peak;
        internal double Mean => _count == 0 ? 0 : _sum / _count;
        internal void Add(double value)
        {
            _sum += value - _samples[_index];
            _samples[_index] = Last = value;
            _index = (_index + 1) % _samples.Length;
            _count = Math.Min(_count + 1, _samples.Length);
            Peak = Math.Max(value, Peak);
        }

        public override string ToString() => $"{Last:F2}/{Mean:F2}/{Peak:F2} ms";
    }

    private readonly Window _interval = new(), _shell = new(), _dispatch = new(), _sampling = new();
    private long _ticks;
    private double Rate => _interval.Mean > 0 ? 1 / _interval.Mean : 0;
    private double _nextSlow, _nextRoad;
    private NativeHandle _player, _car;
    private Vector3 _position;
    private float _heading, _speed, _rpm, _engine, _fuel;
    private uint _protagonist, _radio, _street;
    private ulong _model;
    private int _wanted, _hour, _minute;
    private string _cash = "-", _road = "-";
    private bool HasOverlay => _telemetry || _speedometer != 0 || _perf;
    private string Hero => _protagonist switch { 0x072B3FF4 => "Jason", 0xD058819F => "Lucia", _ => $"0x{_protagonist:X8}" };
    private string Coords => $"{_position.X:F1}, {_position.Y:F1}, {_position.Z:F1}";
    private string Speed => $"{_speed:F0} KM/H  {_speed * .621371f:F0} MPH";
    private string LuauCount => $"{_activeScripts}/{_limit}";

    private void SampleTelemetry(double dt)
    {
        bool diagnostics = _menu.Open && _menu.CurrentPage == "misc_diagnostics";
        if (!diagnostics && !_telemetry && _speedometer == 0)
        {
            _nextSlow = _nextRoad = 0;
            return;
        }
        var player = _menu.Player();
        if (!player.IsValid || !_menu.GameplayReady() || !_menu.Entities.Position(player, out _position))
        {
            _player = _car = default;
            return;
        }
        var vehicle = _menu.Entities.Vehicle(player);
        bool changed = _player != player || _car != vehicle;
        _player = player;
        _car = vehicle;
        _heading = _menu.Entities.Heading(vehicle.IsValid ? vehicle : player);
        if (_car.IsValid)
        {
            _speed = NonNegative(Context.Call(GET_ENTITY_SPEED, vehicle).Float * 3.6f);
            _rpm = NonNegative(Context.Call(GET_VEHICLE_ENVEFF_SCALE, vehicle).Float);
        }
        if (changed || (_nextSlow -= dt) <= 0)
        {
            _nextSlow = .25;
            _hour = Context.Call(GET_CLOCK_HOURS).Int32;
            _minute = Context.Call(GET_CLOCK_MINUTES).Int32;
            _wanted = Math.Clamp(Context.Call(GET_PLAYER_WANTED_LEVEL, player).Int32, 0, 6);
            _protagonist = Context.Call(GET_PLAYER_CHARACTER_HASH, 0).UInt32;
            _radio = Context.Call(GET_PLAYER_RADIO_STATION_HASH).UInt32;
            if (vehicle.IsValid)
            {
                _model = Context.Call(GET_ENTITY_MODEL, vehicle).Low;
                _engine = Math.Clamp(NonNegative(Context.Call(GET_VEHICLE_ENGINE_HEALTH, vehicle).Float), 0, 1);
                var cap = new NativeOut<float>();
                var level = new NativeOut<float>();
                _fuel = Context.Call(GET_VEHICLE_PETROL_CAPACITY_AND_LEVEL, vehicle, cap, level).Ok &&
                    float.IsFinite(cap.Value) && cap.Value > .001f && float.IsFinite(level.Value)
                    ? Math.Clamp(level.Value / cap.Value, 0, 1) : -1;
            }
        }
        if (!diagnostics) { _nextRoad = 0; return; }
        if (changed || (_nextRoad -= dt) <= 0)
        {
            _nextRoad = .25;
            _cash = $"{Cash(0x96F2DE61)} / {Cash(0x545AA73A)} / {Cash(0xA1768710)}";
            var street = new NativeOut<uint>();
            Context.Call(PATH_GET_STREET_NAME_AT_COORD, _position, street, new NativeOut<uint>());
            _street = street.Value;
            _road = Context.Call(PATH_IS_POINT_ON_ROAD, _position).Bool ? "On road" : "Off road";
            var node = Context.Call(PATH_GET_NTH_CLOSEST_NODE_ID_HDG, _position, 1, new NativeOut<float>(), new NativeOut<int>(), 1);
            if (node.Count > 0 && node.Int32 != -1 && Context.Call(PATH_IS_VEHICLE_NODE_ID_VALID, node.Int32).Bool)
            {
                var limit = Context.Call(PATH_GET_ROAD_NODE_SPEED_LIMIT, node.Int32, true);
                if (limit.Count > 0 && limit.Float is > 0 and < 500) _road += $" / {limit.Float:F0} MPH";
            }
        }

        static float NonNegative(float v) => float.IsFinite(v) ? Math.Max(0, v) : 0;
        string Cash(uint path)
        {
            var value = Context.Call(VISE_ADD_CASH, path, 0UL);
            return value.Ok && value.Count > 0 && (long)value.Low >= 0 ? $"${value.Low:N0}" : "N/A";
        }
    }

    private void RegisterDiagnostics()
    {
        var settings = Add("settings_diagnostics", "DIAGNOSTICS");
        settings.Submenu("Plugin Performance", "Rolling tick and shell timings.", "settings_perf");
        settings.Submenu("Live Diagnostics", "Inspect live telemetry and save your position.", "misc_diagnostics");
        if (_padSupported) settings.Status(() => "Active Controller: " + _controller);
        var page = Add("misc_diagnostics", "LIVE DIAGNOSTICS");
        page.Section("PLAYER & REGION");
        Player("Protagonist", () => Hero);
        Player("Player XYZ", () => Coords);
        Player("Heading", () => $"{Degrees(_heading):F1} deg ({_heading:F2} rad)");
        Player("Leonida Region", () => Region(_position.X, _position.Y));
        Player("Street Hash", () => $"0x{_street:X8}");
        Player("Road / Speed Limit", () => _road);
        page.Section("CURRENT VEHICLE");
        Vehicle("Vehicle Model Hash", () => $"0x{_model:X16}");
        Vehicle("Vehicle Speed", () => Speed);
        Vehicle("Engine RPM", () => $"{_rpm:F0}");
        Vehicle("Engine Health", () => $"{_engine:P0}");
        Vehicle("Fuel Level", () => _fuel < 0 ? "N/A" : $"{_fuel:P0}");
        page.Section("WORLD & RUNTIME");
        Player("Wanted Level", () => $"{_wanted}/6");
        Player("Cash (Wallet / Bank / Stash)", () => _cash);
        Player("Active Radio Station", () => $"0x{_radio:X8}");
        page.Status(() => "Active Luau Scripts: " + LuauCount);
        if (_padSupported) page.Status(() => "Active Controller: " + _controller);
        page.Status(() => $"VISE Menu Build: {typeof(ShellArea).Assembly.GetName().Version} / {GameMemory.SupportedBuild}");
        page.Section("QUICK ACTIONS");
        page.Action("Log Full Telemetry Snapshot", "Write current readings to vise.log.", () =>
        {
            SampleTelemetry(1);
            Context.Log(string.Join(" | ", page.Rows.Where(r => r.Kind == RowKind.Status).Select(r => r.Value!())));
            _menu.Toast("Telemetry logged");
        }, badge: "LOG");
        page.Action("Save Current Spot to Bookmarks", "Bookmark this location and heading.", () => SaveSpot(false), badge: "SAVE");

        void Player(string name, Func<string> value) =>
            page.Status(() => name + ": " + (_player.IsValid ? value() : "N/A"));
        void Vehicle(string name, Func<string> value) =>
            page.Status(() => name + ": " + (_car.IsValid ? value() : "On foot"));

        var perf = Add("settings_perf", "PLUGIN PERFORMANCE");
        perf.Section("RUNTIME SUMMARY");
        perf.Status(() => $"Script Tick Rate: {Rate:F1} Hz");
        perf.Status(() => $"Frame Budget (16.67ms): shell {_shell.Mean / 16.67:P1}");
        perf.Status(() => $"Total Script Ticks: {_ticks}");
        perf.Section("PER-SUBSYSTEM TIMING");
        perf.Status(() => "Shell (Last/Avg/Max): " + _shell);
        perf.Status(() => "Input, bridge & blips: " + _dispatch);
        perf.Status(() => "Telemetry: " + _sampling);
        perf.Section("LUAU & EXTENSIONS BRIDGE");
        perf.Status(() => "Active Luau Scripts: " + LuauCount);
        perf.Status(() => $"Extension Bridge Registry: {_extensions.Count} menus, {_extensions.Sum(m => m.Items.Count)} items");
        perf.Section("HUD & ACTIONS");
        perf.Toggle("Compact Perf HUD (FPS + Tick ms)", "Script tick rate and shell timing.", () => _perf,
            v => { _perf = v; SaveOptions(); });
        perf.Action("Reset Peak Stats", "Clear recorded timing peaks.", () =>
        {
            _shell.Peak = _dispatch.Peak = _sampling.Peak = 0;
            _menu.Toast("Peak stats reset");
        });
    }

    private void DrawOverlays(HudFrame frame)
    {
        if (_telemetry && _player.IsValid)
            Bar(40, $"{Hero}   {Coords}   {_hour:00}:{_minute:00}   Wanted {_wanted}/6   {Rate:F0} Hz");
        if (_perf) Bar(91, $"Script {Rate:F1} Hz    Shell {_shell.Mean:F2} ms    Peak {_shell.Peak:F2} ms");
        if (_speedometer != 0 && _car.IsValid)
            Bar(909, (_speedometer == 1 ? $"{_speed:F0} KM/H" : $"{_speed * .621371f:F0} MPH") + $"    {_rpm:F0} RPM");
        void Bar(float y, string value)
        {
            frame.Rect(1260, y, 615, 44, Palette.For(_menu.Settings).Footer, 5);
            frame.Rect(1260, y, 4, 44, Palette.For(_menu.Settings).Accent);
            frame.Text(1275, y + 11, value, 18, new(250, 251, 255), TextWeight.Semibold, maxWidth: 585);
        }
    }
}
