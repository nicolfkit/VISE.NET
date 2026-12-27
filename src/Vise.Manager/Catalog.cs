using Vise.Interop;

namespace Vise.Manager;

internal sealed unsafe class Catalog
{
    private HostApiV1* _host;
    private readonly IModInput _input;
    private readonly string _root;
    private readonly string _config;
    private FileSystemWatcher? _watcher;
    private readonly object _changes = new();
    private readonly HashSet<string> _dirty = new(StringComparer.OrdinalIgnoreCase);
    private long _deadline;
    private bool _rescanAll;
    private bool _apiChanged;

    internal List<Mod> Mods { get; } = [];
    internal Preferences Preferences { get; }
    internal void Warn(string message) => ViseContext.WriteLog(_host, LogLevel.Warn, $"[Vise.Manager] {message}");

    internal Catalog(HostApiV1* host, string modsDir, IModInput input)
    {
        _host = host;
        _input = input;
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(modsDir));
        _config = Path.GetFullPath(Path.Combine(_root, "..", "config"));
        Preferences = new(new(Path.Combine(_config, "manager.json"), Warn, ConfigKind.Preferences));
    }

    internal void Start()
    {
        Preferences.Load();
        Watch();
        Scan();
    }

    internal void Scan(bool reloadAll = false, HashSet<string>? changes = null)
    {
        string[] folders;
        try
        {
            folders = Directory.Exists(_root) ? Directory.GetDirectories(_root) : [];
        }
        catch (Exception ex)
        {
            Warn($"Cannot scan mods: {ex.Message}");
            return;
        }

        var discovered = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (string dir in folders)
        {
            string name = Path.GetFileName(dir);
            string path = Path.Combine(dir, name + ".dll");
            if (File.Exists(path))
                discovered.Add(name, path);
        }

        // A rename must retire the old instance before the new one registers callbacks.
        var old = Mods.ToDictionary(mod => mod.Folder, StringComparer.Ordinal);
        foreach (var mod in Mods)
            if (!discovered.ContainsKey(mod.Folder))
                mod.Unload(_host);

        Mods.Clear();
        foreach (var (name, path) in discovered)
        {
            if (!old.TryGetValue(name, out var mod))
            {
                var kind = name.Equals("manager", StringComparison.OrdinalIgnoreCase) ? ConfigKind.NestedMod : ConfigKind.Mod;
                string file = kind == ConfigKind.NestedMod ? "manager.json" : name + ".json";
                mod = new(path, new ConfigFile(Path.Combine(_config, file), Warn, kind), Warn,
                    Path.Combine(_config, name), _input);
                Load(mod);
            }
            else if (reloadAll || changes?.Contains(name) == true)
                Reload(mod);
            Mods.Add(mod);
        }
    }

    internal void Reload(Mod mod)
    {
        mod.Unload(_host);
        Load(mod);
    }

    private void Load(Mod mod)
    {
        if (Preferences.Disabled.Contains(mod.Folder))
            mod.ReadInfo();
        else
            mod.Load(_host);
    }

    internal void Toggle(Mod mod)
    {
        if (!Preferences.Disabled.Remove(mod.Folder))
            Preferences.Disabled.Add(mod.Folder);
        Preferences.Save();
        Reload(mod);
    }

    internal void Watch()
    {
        _watcher?.Dispose();
        _watcher = null;
        lock (_changes)
        {
            _dirty.Clear();
            _deadline = 0;
            _apiChanged = _rescanAll = false;
        }
        if (!Preferences.AutoReload)
            return;

        try
        {
            Directory.CreateDirectory(_root);
            _watcher = new(_root) { IncludeSubdirectories = true };
            _watcher.Changed += Changed;
            _watcher.Created += Changed;
            _watcher.Deleted += Changed;
            _watcher.Renamed += (_, e) => { Flag(e.OldName); Flag(e.Name); };
            _watcher.Error += (_, _) => Flag(null);
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) { Warn($"Cannot watch mods: {ex.Message}"); }
    }

    private void Changed(object sender, FileSystemEventArgs e)
    {
        // Windows also reports a LastWrite change for the containing mod folder.
        // Only creation, deletion and renaming matter for top-level directories.
        if (e.ChangeType == WatcherChangeTypes.Changed && e.Name is { } name &&
            !name.Contains(Path.DirectorySeparatorChar) && !name.Equals("Vise.dll", StringComparison.OrdinalIgnoreCase))
            return;
        Flag(e.Name);
    }

    // Watcher callbacks only record dirty folders. Reconcile on a later tick.
    private void Flag(string? relative)
    {
        lock (_changes)
        {
            if (relative == null)
                _rescanAll = true;
            else if (Path.GetFileName(relative).Equals("Vise.dll", StringComparison.OrdinalIgnoreCase))
                _apiChanged = true;
            else
            {
                // A mod writing a log beside its DLL must not trigger a reload loop.
                int separator = relative.IndexOf(Path.DirectorySeparatorChar);
                if (separator >= 0 && !relative.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
                    !relative.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase))
                    return;
                _dirty.Add(separator < 0 ? relative : relative[..separator]);
            }
            _deadline = Environment.TickCount64 + 250;
        }
    }

    internal void Poll()
    {
        if (_watcher == null)
            return;
        HashSet<string> changes;
        bool all, apiChanged;
        lock (_changes)
        {
            if (_deadline == 0 || Environment.TickCount64 < _deadline)
                return;
            changes = new(_dirty, _dirty.Comparer);
            all = _rescanAll;
            apiChanged = _apiChanged;
            _apiChanged = _rescanAll = false;
            _dirty.Clear();
            _deadline = 0;
        }
        if (apiChanged)
            Warn("A changed Vise.dll requires restarting the game.");
        Scan(all, changes);
    }

    internal void Stop(bool quarantined)
    {
        if (quarantined)
        {
            _host = null;
            foreach (var mod in Mods)
                mod.Detach();
        }
        _watcher?.Dispose();
        for (int i = Mods.Count - 1; i >= 0; --i)
            Mods[i].Unload(_host, onTick: false);
        Mods.Clear();
    }
}
