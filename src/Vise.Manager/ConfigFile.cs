using System.Text.Json;

namespace Vise.Manager;

// A mod named "manager" shares the preferences path. Keep its values under ModSettings.
internal enum ConfigKind { Mod, Preferences, NestedMod }

// Keep collectible types out of serializer caches. Only host primitives cross this boundary.
internal sealed class ConfigFile(string path, Action<string> warn, ConfigKind kind = ConfigKind.Mod)
{
    // A repeated property means two values, of which only one could be kept.
    private static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false };
    // The settings read here. Any other one in the file is written back as it is.
    private readonly HashSet<string> _known = new(StringComparer.Ordinal);

    // The file holds something that could not be used, and the next write would replace it.
    private bool _damaged;

    internal void Read(Dictionary<string, Action<JsonElement>> readers)
    {
        if (readers.Count == 0)
            return;
        _known.UnionWith(readers.Keys);

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path), Strict);
            var root = kind == ConfigKind.NestedMod
                ? document.RootElement.GetProperty("ModSettings") : document.RootElement;
            foreach (var property in root.EnumerateObject())
                if (!readers.ContainsKey(property.Name) && !(kind == ConfigKind.Preferences && property.NameEquals("ModSettings")))
                    warn($"{path}: ignoring unknown setting '{property.Name}'.");

            foreach (var (name, read) in readers)
            {
                if (!root.TryGetProperty(name, out var value))
                {
                    warn($"{path}: missing '{name}', using default.");
                    continue;
                }

                try { read(value); }
                catch (Exception ex)
                {
                    _damaged = true;
                    warn($"{path}: invalid '{name}', using default. {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            _damaged = ex is not (FileNotFoundException or DirectoryNotFoundException);
            warn($"{path}: using defaults. {ex.Message}");
        }
    }

    internal void Write(Action<Utf8JsonWriter> write)
    {
        string temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var stream = File.Create(temp))
            using (var json = new Utf8JsonWriter(stream, new() { Indented = true }))
            {
                json.WriteStartObject();
                if (kind != ConfigKind.Mod)
                    PreserveOtherSection(json);
                if (kind == ConfigKind.NestedMod)
                    json.WriteStartObject("ModSettings");
                write(json);
                PreserveUnknown(json);
                if (kind == ConfigKind.NestedMod)
                    json.WriteEndObject();
                json.WriteEndObject();
            }
            KeepDamaged();
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            warn($"{path}: saving failed. {ex.Message}");
            try { File.Delete(temp); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    // Copies a damaged file aside first. A failed copy stops the write, so nothing is lost.
    private void KeepDamaged()
    {
        if (!File.Exists(path)) return;
        bool damaged = _damaged;
        try
        {
            using var current = JsonDocument.Parse(File.ReadAllBytes(path), Strict);
            damaged |= current.RootElement.ValueKind != JsonValueKind.Object;
        }
        // Edited by hand since it was read.
        catch (JsonException) { damaged = true; }
        if (!damaged) return;
        string copy = path + ".damaged";
        for (int n = 2; File.Exists(copy); n++) copy = $"{path}.damaged{n}";
        File.Copy(path, copy);
        _damaged = false;
        warn($"{path}: the previous file was kept as {Path.GetFileName(copy)}.");
    }

    // Settings of a newer version of the mod, or added by hand.
    private void PreserveUnknown(Utf8JsonWriter json)
    {
        if (!File.Exists(path))
            return;
        try
        {
            using var previous = JsonDocument.Parse(File.ReadAllBytes(path), Strict);
            var root = previous.RootElement;
            if (kind == ConfigKind.NestedMod && (root.ValueKind != JsonValueKind.Object ||
                    !root.TryGetProperty("ModSettings", out root)))
                return;
            if (root.ValueKind != JsonValueKind.Object)
                return;
            foreach (var property in root.EnumerateObject())
                if (!_known.Contains(property.Name) &&
                    !(kind == ConfigKind.Preferences && property.NameEquals("ModSettings")))
                    property.WriteTo(json);
        }
        // The damaged file is copied aside before it is replaced.
        catch (JsonException) { }
    }

    private void PreserveOtherSection(Utf8JsonWriter json)
    {
        if (!File.Exists(path))
            return;
        try
        {
            using var previous = JsonDocument.Parse(File.ReadAllBytes(path), Strict);
            if (previous.RootElement.ValueKind == JsonValueKind.Object)
                foreach (var property in previous.RootElement.EnumerateObject())
                    if (property.NameEquals("ModSettings") == (kind == ConfigKind.Preferences))
                        property.WriteTo(json);
        }
        catch (JsonException) { warn($"{path}: replacing corrupt configuration."); }
    }

    internal static KeyBind ReadKey(JsonElement json)
    {
        int vk = json.GetProperty("VirtualKey").GetInt32();
        int mods = json.GetProperty("Modifiers").GetInt32();
        if (vk is < 0 or > 255 || mods is < 0 or > 7)
            throw new FormatException("Invalid virtual key or modifiers.");
        return new(vk, (KeyModifiers)mods);
    }

    internal static void WriteKey(Utf8JsonWriter json, KeyBind key)
    {
        json.WriteStartObject();
        json.WriteNumber("VirtualKey", key.VirtualKey);
        json.WriteNumber("Modifiers", (int)key.Modifiers);
        json.WriteEndObject();
    }
}

internal sealed class Preferences(ConfigFile file)
{
    internal HashSet<string> Disabled { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
    internal bool AutoReload { get; set; } = true;
    internal KeyBind MenuKey { get; set; } = new(0x72);

    internal void Load() => file.Read(new()
    {
        ["Disabled"] = value => Disabled = value.EnumerateArray()
            .Select(item => item.GetString() ?? throw new FormatException()).ToHashSet(StringComparer.OrdinalIgnoreCase),
        ["AutoReload"] = value => AutoReload = value.GetBoolean(),
        ["MenuKey"] = value =>
        {
            var key = ConfigFile.ReadKey(value);
            if (!Keys.CanToggle(key))
                throw new FormatException("Choose a menu key that leaves navigation available.");
            MenuKey = key;
        }
    });

    internal void Save() => file.Write(json =>
    {
        json.WriteStartArray("Disabled");
        foreach (var name in Disabled.Order(StringComparer.Ordinal))
            json.WriteStringValue(name);
        json.WriteEndArray();
        json.WriteBoolean("AutoReload", AutoReload);
        json.WritePropertyName("MenuKey");
        ConfigFile.WriteKey(json, MenuKey);
    });
}
