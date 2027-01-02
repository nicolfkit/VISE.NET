using Vise;
using ViseMenu.Framework;

namespace ViseMenu;

[ViseModInfo("VISE Menu", "0.2.0", "letilav0 / VISE.NET contributors")]
public sealed class MenuMod : ViseMod
{
    private Preferences? _preferences;
    public override Preferences Settings => _preferences ??= new Preferences(KeroseneInstalled());
    private Menu? _menu;
    private InputLockIni? _inputIni;
    private bool _openRequested;
    private string Marker => Path.Combine(Context.ConfigDirectory, "config.applying");
    private bool _guard;
    private double _elapsed;

    // Choose defaults before the manager applies any explicit hotkey override.
    private bool KeroseneInstalled()
    {
        var sibling = Path.GetFullPath(Path.Combine(Context.ConfigDirectory, "..", "..", "..", "plugins", "Kerosene.asi"));
        try { return File.Exists(sibling) && new FileInfo(sibling).LinkTarget == null; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public override void OnLoad()
    {
        if (!Context.HasCapability("natives") || Context.GetTargetImage()?.Build != GameMemory.SupportedBuild)
        {
            Context.Log("VISE Menu needs natives and target build 1.0.2.1. Gameplay features remain inactive.", LogLevel.Warn);
            return;
        }
        bool interrupted = GuardSavedToggles();
        ReadInputOverride();
        _vehicleSaved = Settings.VehicleGodMode || Settings.Seatbelt;
        _menu = new(Context, Settings);
        _menu.Starts.Suppressed = interrupted;
        _menu.Starts.Arm = Arm;
        _menu.RegisterAreas();
        Menu.AdoptCoreLanguage(Settings, Path.GetFullPath(Path.Combine(Context.ConfigDirectory, "..", "ViseMenu.json")),
            _menu.Translator);
        if (_menu.Starts.AppliesAnything) Guard();
        if (Context.HasCapability("events"))
        {
            Context.Subscribe("vise.menu.open", (_, _) => _openRequested = true);
            Context.Subscribe("vise.language", (_, payload) => _menu?.UseCoreLanguage(payload));
            Context.Subscribe("vise.luau.package_skipped", (_, payload) => _menu?.PackageSkipped(payload));
        }
    }

    // The runner's vise.ini sits beside the game or in the folder holding plugins/ and dotnet/.
    private void ReadInputOverride()
    {
        string runner = Path.GetFullPath(Path.Combine(Context.ConfigDirectory, "..", "..", ".."));
        var game = Path.GetDirectoryName(Environment.ProcessPath);
        _inputIni = InputLockIni.Find(game == null ? [Path.Combine(runner, "vise.ini")]
            : [Path.Combine(game, "vise.ini"), Path.Combine(runner, "vise.ini")]);
        if (_inputIni != null)
            Settings.LockGameInput = _inputIni.Value;
    }

    private void SaveInputOverride()
    {
        if (_inputIni != null && _inputIni.Value != Settings.LockGameInput && !_inputIni.Write(Settings.LockGameInput))
            Context.Log("Could not update lock_game_input in vise.ini", LogLevel.Warn);
    }

    // True when the previous start did not finish applying saved toggles.
    private bool GuardSavedToggles()
    {
        if (!Settings.PersistToggles)
            Settings.ClearSavedToggles();
        bool interrupted = false;
        try
        {
            if (File.Exists(Marker))
            {
                interrupted = true;
                Settings.ClearSavedToggles();
                File.Delete(Marker);
                Context.Log("Previous settings application was interrupted. Saved gameplay toggles disabled.", LogLevel.Warn);
            }
            if (Settings.AnySavedToggle)
                Guard();
        }
        catch (Exception ex)
        {
            Settings.ClearSavedToggles();
            Context.Log($"Cannot guard saved toggles. Starting with them off. {ex.Message}", LogLevel.Warn);
            return true;
        }
        return interrupted;
    }

    private void Guard()
    {
        if (_guard)
            return;
        try
        {
            Directory.CreateDirectory(Context.ConfigDirectory);
            File.WriteAllText(Marker, "Applying saved gameplay toggles");
            _guard = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (_menu != null) _menu.Starts.Suppressed = true;
            Settings.ClearSavedToggles();
            Context.Log($"Cannot guard saved toggles. Starting with them off. {ex.Message}", LogLevel.Warn);
        }
    }

    // The marker covers 60 seconds after each application, however late it comes.
    private bool Arm()
    {
        _elapsed = 0;
        Guard();
        return _guard;
    }

    private bool _savedApplied, _vehicleSaved, _vehicleApplied;

    private void ClearGuard()
    {
        if (!_guard)
            return;
        _guard = false;
        try { File.Delete(Marker); }
        catch (Exception ex) { Context.Log($"Could not clear config.applying. {ex.Message}", LogLevel.Warn); }
    }

    public override void OnKeyPressed(KeyBind key, bool repeat) => _menu?.Key(key, repeat);

    public override void OnTick(double dtSeconds)
    {
        if (_menu == null)
            return;
        if (_openRequested)
        {
            _openRequested = false;
            _menu.Show();
        }
        double dt = double.IsFinite(dtSeconds) ? Math.Max(0, dtSeconds) : 0;
        // The saved toggles in the settings take effect when there first is a player.
        if (!_savedApplied && Settings.AnySavedToggle && _menu.Player().IsValid)
        {
            _savedApplied = true;
            Arm();
        }
        // Vehicle toggles take effect later still: when the player first is in a vehicle.
        if (!_vehicleApplied && (_vehicleSaved || _menu.Starts.SwitchedOnVehicle) &&
            _menu.Player() is { IsValid: true } player && _menu.Entities.Vehicle(player).IsValid)
        {
            _vehicleApplied = true;
            Arm();
        }
        _menu.Tick(dt);
        SaveInputOverride();
        _elapsed += dt;
        if (_elapsed >= 60)
            ClearGuard();
    }

    public override void OnUnload()
    {
        _menu?.Restore();
        SaveInputOverride();
        ClearGuard();
    }
}
