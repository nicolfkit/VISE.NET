using System.Text.Json;
using ViseMenu.Framework;

namespace ViseMenu.Pages.Vehicle;

internal sealed record CustomPreset(string Name, string Model, string Display, bool God, bool Tyres, bool Nitrous,
    float TopSpeed, int Lights, bool Clean)
{
    internal string Describe()
    {
        var tags = new List<string>();
        if (God) tags.Add("God");
        if (Tyres) tags.Add("BP Tyres");
        if (Nitrous) tags.Add("Nitrous");
        if (TopSpeed > 1.01f) tags.Add(FormattableString.Invariant($"{TopSpeed:0.00}x Top"));
        if (Lights is >= 1 and <= 3) tags.Add(Lights == 1 ? "Lights Off" : Lights == 2 ? "Lights On" : "High Beams");
        return $"{Display} [{(tags.Count == 0 ? "Stock" : string.Join(", ", tags))}]";
    }
}

internal sealed record RecentSpawn(string Model, string Display, uint Factory);

// Spawn options, recent spawns and custom presets. Favorites live in the shared favorites file.
internal sealed class SpawnStore
{
    internal const int MaxRecent = 10, MaxPresets = 32;
    private const string FileName = "vehicle-spawner.json";
    private readonly JsonStore _store;

    internal bool Inside = true, Upgraded, DeletePrevious = true, Unlock = true, Trackers, God, Tag;
    internal List<RecentSpawn> Recent { get; } = [];
    internal List<CustomPreset> Presets { get; } = [];

    internal SpawnStore(JsonStore store)
    {
        _store = store;
        store.Read(FileName, root =>
        {
            if (root.TryGetProperty("options", out var o))
            {
                (Inside, Upgraded, DeletePrevious) = (Flag(o, "spawn_inside", true), Flag(o, "spawn_upgraded"),
                    Flag(o, "delete_previous_spawn", true));
                (Unlock, Trackers, God, Tag) = (Flag(o, "unlock_on_spawn", true), Flag(o, "remove_trackers_on_spawn"),
                    Flag(o, "spawn_godmode"), Flag(o, "tag_spawned_vehicles_blip"));
            }
            if (root.TryGetProperty("recent", out var recent))
                foreach (var e in recent.EnumerateArray().Take(MaxRecent))
                    if (Text(e, "model") is { Length: > 0 } model)
                        Recent.Add(new(model, Text(e, "display_name"), (uint)Number(e, "factory_preset", 0)));
            if (root.TryGetProperty("presets", out var presets))
                foreach (var e in presets.EnumerateArray().Take(MaxPresets))
                    if (Text(e, "name") is { Length: > 0 } name && Text(e, "model") is { Length: > 0 } model)
                        Presets.Add(new(name, model, Text(e, "display_name"), Flag(e, "god_mode"),
                            Flag(e, "bulletproof_tyres"), Flag(e, "nitrous"),
                            Math.Clamp((float)Number(e, "top_speed_mult", 1), 1, 5),
                            (int)Math.Clamp(Number(e, "lights_mode", 0), 0, 3), Flag(e, "clean")));
            return true;
        }, false);
    }

    private static bool Flag(JsonElement e, string key, bool fallback = false) =>
        e.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean() : fallback;

    private static double Number(JsonElement e, string key, double fallback) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) &&
        d is >= 0 and <= uint.MaxValue ? d : fallback;

    private static string Text(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
            ? new string(v.GetString()!.Where(c => !char.IsControl(c)).Take(96).ToArray()).Trim() : "";

    internal void Record(string model, string display, uint factory)
    {
        Recent.RemoveAll(r => r.Factory == factory && r.Model.Equals(model, StringComparison.OrdinalIgnoreCase));
        Recent.Insert(0, new(model, display, factory));
        if (Recent.Count > MaxRecent) Recent.RemoveRange(MaxRecent, Recent.Count - MaxRecent);
        Save();
    }

    // A preset with the same name replaces the old one.
    internal bool Put(CustomPreset preset)
    {
        int index = Presets.FindIndex(p => p.Name.Equals(preset.Name, StringComparison.OrdinalIgnoreCase));
        if (index >= 0) Presets[index] = preset;
        else if (Presets.Count >= MaxPresets) return false;
        else Presets.Add(preset);
        return Save();
    }

    internal bool Save() => _store.Write(FileName, json =>
    {
        json.WriteStartObject();
        json.WriteStartObject("options");
        foreach (var (key, value) in ((string, bool)[])
        [
            ("spawn_inside", Inside), ("spawn_upgraded", Upgraded), ("delete_previous_spawn", DeletePrevious),
            ("unlock_on_spawn", Unlock), ("remove_trackers_on_spawn", Trackers), ("spawn_godmode", God),
            ("tag_spawned_vehicles_blip", Tag)
        ])
            json.WriteBoolean(key, value);
        json.WriteEndObject();
        json.WriteStartArray("recent");
        foreach (var r in Recent)
        {
            json.WriteStartObject();
            json.WriteString("model", r.Model);
            json.WriteString("display_name", r.Display);
            if (r.Factory != 0) json.WriteNumber("factory_preset", r.Factory);
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteStartArray("presets");
        foreach (var p in Presets)
        {
            json.WriteStartObject();
            json.WriteString("name", p.Name);
            json.WriteString("model", p.Model);
            json.WriteString("display_name", p.Display);
            json.WriteBoolean("god_mode", p.God);
            json.WriteBoolean("bulletproof_tyres", p.Tyres);
            json.WriteBoolean("nitrous", p.Nitrous);
            json.WriteNumber("top_speed_mult", p.TopSpeed);
            json.WriteNumber("lights_mode", p.Lights);
            json.WriteBoolean("clean", p.Clean);
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteEndObject();
    });
}
