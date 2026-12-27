using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using Vise.Interop;

namespace Vise.Manager;

internal sealed unsafe class Mod(string path, ConfigFile config, Action<string> warn, string dataDirectory, IModInput input)
{
    internal string Folder { get; } = Path.GetFileNameWithoutExtension(path);
    internal string Name => _info?.Name ?? Folder;
    internal string Details => _info == null ? Folder : $"v{_info.Version}    /    {_info.Author}";
    internal string? Error { get; private set; }
    internal string Status => Error != null ? "Failed" : _instance == null ? "Disabled" : "Loaded";
    internal List<Setting> Settings { get; } = [];
    internal int Revision { get; private set; }
    private ViseModInfoAttribute? _info;
    private ViseMod? _instance;
    private ModLoadContext? _loader;
    private ViseContext? _context;
    private bool _savePending;
    private long _quietAfter;
    private long _saveBy;

    // Display metadata for a disabled mod without loading or running any of its code.
    internal void ReadInfo()
    {
        _info = null;
        try
        {
            using var image = new PEReader(File.OpenRead(path));
            var metadata = image.GetMetadataReader();
            foreach (var handle in metadata.CustomAttributes)
            {
                var attribute = metadata.GetCustomAttribute(handle);
                if (attribute.Parent.Kind != HandleKind.TypeDefinition || attribute.Constructor.Kind != HandleKind.MemberReference)
                    continue;
                var type = metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
                if (type.Kind != HandleKind.TypeReference)
                    continue;
                var reference = metadata.GetTypeReference((TypeReferenceHandle)type);
                if (!metadata.StringComparer.Equals(reference.Namespace, "Vise") ||
                    !metadata.StringComparer.Equals(reference.Name, nameof(ViseModInfoAttribute)))
                    continue;

                var data = metadata.GetBlobReader(attribute.Value);
                if (data.ReadUInt16() == 1)
                    _info = new(data.ReadSerializedString() ?? Folder, data.ReadSerializedString() ?? "",
                        data.ReadSerializedString() ?? "");
                return;
            }
        }
        catch (Exception ex) { warn($"{Folder}: cannot read disabled mod metadata. {ex.Message}"); }
    }

    internal void Load(HostApiV1* host)
    {
        Error = null;
        Revision++;
        _info = null;
        try
        {
            _loader = new(path);
            _instance = _loader.CreateMod();
            _info = _instance.GetType().GetCustomAttribute<ViseModInfoAttribute>();
            _context = new(host, Name, dataDirectory, input);
            _context.Load(_instance, Configure);
        }
        catch (Exception ex)
        {
            ViseContext.Report(host, $"Failed to load {path}", ex);
            try { Error = ex.GetBaseException().Message; }
            catch { Error = "Load failed. See vise.log."; }
            Release(host, onTick: false);
        }
    }

    private void Configure()
    {
        try
        {
            var target = _instance!.Settings;
            if (target != null)
            {
                foreach (var property in target.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
                    if (property.GetCustomAttribute<SettingAttribute>() is { } info)
                        Settings.Add(new(target, property, info, warn));
                AddActions(target);
            }
            if (!ReferenceEquals(target, _instance))
                AddActions(_instance);

            var ordered = Settings.OrderBy(s => s.Info.Category, StringComparer.Ordinal).ThenBy(s => s.Info.Order).ToArray();
            Settings.Clear();
            Settings.AddRange(ordered);
            config.Read(Settings.Where(s => s.Editable).ToDictionary(s => s.Name,
                s => new Action<JsonElement>(value => s.Read(value, warn))));
        }
        catch (Exception ex) { warn($"{Folder}: cannot apply settings. {ex.Message}"); }
    }

    private void AddActions(object target)
    {
        foreach (var method in target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public))
            if (method.GetCustomAttribute<SettingActionAttribute>() is { } info &&
                method.ReturnType == typeof(void) && !method.ContainsGenericParameters && method.GetParameters().Length == 0)
                Settings.Add(new(target, method, info));
    }

    internal void Unload(HostApiV1* host, bool onTick = true)
    {
        Error = null;
        Release(host, onTick);
    }

    private void Release(HostApiV1* host, bool onTick)
    {
        if (_savePending)
            SaveSettings();
        _quietAfter = 0;
        try { _context?.Close(_instance, onTick); }
        catch (Exception ex) { ViseContext.Report(host, "Mod cleanup failed", ex); }
        _context = null;
        _instance = null;
        Settings.Clear();
        try { _loader?.Unload(); }
        catch (Exception ex) { ViseContext.Report(host, "Assembly unload failed", ex); }
        _loader = null;
    }

    internal void Detach() => _context?.Detach();
    internal ViseContext? Context => _context;
    internal void Press(KeyBind key, bool repeat)
    {
        _context?.RunCallback(() => _instance!.OnKeyPressed(key, repeat));
        if (!repeat)
            _context?.Press(key);
    }

    internal void Tick(HostApiV1* host, double dt)
    {
        if (_instance == null)
            return;
        _context!.Tick(_instance, dt);
        if (Settings.Count > 0)
            _context.RunCallback(CheckChanges);
        if (_context.Disabled)
        {
            Error = "Disabled after three callback failures. See vise.log.";
            Release(host, onTick: true);
        }
    }

    internal void Edit(Action edit)
    {
        _context?.RunCallback(() =>
        {
            edit();
            CheckChanges();
        });
    }

    private void Notify(string name) => _context!.RunCallback(() => _instance!.OnSettingsChanged(name));

    // Also catch changes made by a button or the mod itself.
    private void CheckChanges()
    {
        bool changed = false;
        foreach (var setting in Settings)
        {
            if (!setting.Refresh(warn))
                continue;
            changed = true;
            Notify(setting.Name);
        }

        if (!changed && !_savePending)
            return;

        // Save isolated edits immediately. Coalesce bursts until quiet, with
        // periodic checkpoints for values that change continuously.
        long now = Environment.TickCount64;
        _savePending = true;
        if (now >= _quietAfter || now >= _saveBy)
        {
            SaveSettings();
            _saveBy = now + 2000;
        }
        if (changed)
            _quietAfter = now + 250;
    }

    private void SaveSettings()
    {
        _savePending = false;
        config.Write(json =>
        {
            foreach (var setting in Settings)
                if (setting.Editable)
                    setting.Write(json);
        });
    }
}
