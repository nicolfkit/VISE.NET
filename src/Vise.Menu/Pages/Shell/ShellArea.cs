using System.Diagnostics;
using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Shell;

internal sealed partial class ShellArea : IMenuArea
{
    private Menu _menu = null!;
    private ViseContext Context => _menu.Context;
    private double _elapsed;
    private bool _hiddenHud, _hiddenMap, _reveal;

    public void Register(Menu menu)
    {
        _menu = menu;
        LoadOptions();
        RegisterTeleport();
        RegisterScripts();
        RegisterExtensions();
        var misc = Root(130, "misc", "MISC & RADIO", "Misc & Radio", "Radio, HUD and minimap controls.");
        misc.Submenu("Live Diagnostics", "View live player and vehicle telemetry.", "misc_diagnostics");
        misc.Action("Next Radio Track", "Skip to the next track on the current station.",
            () => Report(Context.Call(SKIP_RADIO_FORWARD).Ok, "Skipped radio track"));
        misc.Toggle("Hide HUD", "Toggle the game's HUD.", () => _hiddenHud,
            v => Visibility(SET_HUD_ENABLED, ref _hiddenHud, v, true));
        misc.Toggle("Hide Minimap", "Override minimap visibility.", () => _hiddenMap,
            v => Visibility(SET_SHOW_MINIMAP_OVERRIDE, ref _hiddenMap, v, true));
        misc.Toggle("Reveal Full Map (Hide Fog of War)", "Reveal the pause map and minimap until disabled.",
            () => _reveal, v => Visibility(SET_MINIMAP_HIDE_FOW, ref _reveal, v, false));
        misc.Action("Clear Timecycle Modifier", "Remove active post-processing modifiers.",
            () => Report(Context.Call(CLEAR_TIMECYCLE_MODIFIER).Ok, "Timecycle modifier cleared"));
        misc.Toggle("Pause Game", "Pauses or resumes the game world simulation.", () => _paused, PauseGame);
        RegisterSettings();
        RegisterDiagnostics();
        RegisterBindings();
        menu.OnDraw(DrawOverlays);
    }

    private Page Root(int order, string id, string title, string name, string help) =>
        _menu.Root(order, id, title, name, help);

    private Page Add(string id, string title) => _menu.Add(id, title);

    private void Dynamic(string id, string title, Action<Page> build) => _menu.Dynamic(id, title, (p, _) => build(p));

    private void Report(bool ok, string message) => _menu.Toast(ok ? message : "Operation unavailable");

    private void Visibility(ulong hash, ref bool flag, bool enabled, bool invert)
    {
        if (Context.Call(hash, enabled != invert).Ok) flag = enabled;
        else _menu.Toast("Display setting unavailable");
    }

    public void Tick(double seconds)
    {
        long start = Stopwatch.GetTimestamp();
        _elapsed += seconds;
        PollInput(seconds);
        TickBridge();
        PollWaypoint();
        TickPause();
        SyncPins(seconds);
        long afterInput = Stopwatch.GetTimestamp();
        SampleTelemetry(seconds);
        long afterTelemetry = Stopwatch.GetTimestamp();
        _dispatch.Add(Stopwatch.GetElapsedTime(start, afterInput).TotalMilliseconds);
        _sampling.Add(Stopwatch.GetElapsedTime(afterInput, afterTelemetry).TotalMilliseconds);
        _shell.Add(Stopwatch.GetElapsedTime(start, afterTelemetry).TotalMilliseconds);
        _interval.Add(seconds);
        _ticks++;
        if (!_menu.Open && HasOverlay)
        {
            var frame = new HudFrame();
            DrawOverlays(frame);
            Context.SubmitHud(frame);
        }
    }

    public void Restore()
    {
        StopInput();
        if (_paused) RequestPause(false);
        if (!Context.CanInvokeNatives) return;
        if (_hiddenHud) Context.Call(SET_HUD_ENABLED, true);
        if (_hiddenMap) Context.Call(SET_SHOW_MINIMAP_OVERRIDE, true);
        if (_reveal) Context.Call(SET_MINIMAP_HIDE_FOW, false);
        _menu.BookmarkBlips = false;
        _pinTimer = 0;
        SyncPins(0);
    }
}
