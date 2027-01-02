using System.Security.Cryptography;
using System.Text.Json;
using Vise;

namespace ViseMenu.Framework;

// Keep the serialized contract local to each page. No global reflection cache of reloadable mod types.
internal sealed class JsonStore(ViseContext context)
{
    private const int MaxBytes = 4 * 1024 * 1024;
    // Files that exist but could not be read. Writing one would replace the user's data with an empty list.
    private readonly HashSet<string> _unreadable = new(StringComparer.OrdinalIgnoreCase);

    // SHA-256 of each file as last read or written. No entry: there was no file.
    private readonly Dictionary<string, byte[]> _seen = new(StringComparer.OrdinalIgnoreCase);

    // False when someone else has changed, created or removed the file since.
    internal bool Unchanged(string name)
    {
        string path = FilePath(name);
        try
        {
            bool known = _seen.TryGetValue(name, out var seen);
            if (!File.Exists(path)) return !known;
            return known && new FileInfo(path).Length <= MaxBytes &&
                SHA256.HashData(File.ReadAllBytes(path)).AsSpan().SequenceEqual(seen);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    // For parsers: a property this version does not know would be lost by the next save.
    internal static void Only(JsonElement obj, params string[] names)
    {
        foreach (var property in obj.EnumerateObject())
            if (!names.Contains(property.Name)) throw new InvalidDataException("Unknown property " + property.Name);
    }

    private string FilePath(string name)
    {
        if (!name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || name.Length is < 6 or > 128 ||
            !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            throw new ArgumentException("Expected a JSON file name without a path.", nameof(name));
        return Path.Combine(context.ConfigDirectory, name);
    }

    internal T Read<T>(string name, Func<JsonElement, T> parse, T fallback)
    {
        string path = FilePath(name);
        _seen.Remove(name);
        if (!File.Exists(path)) return fallback;
        try
        {
            if (new FileInfo(path).Length > MaxBytes) throw new InvalidDataException("Config exceeds 4 MiB.");
            byte[] bytes = File.ReadAllBytes(path);
            _seen[name] = SHA256.HashData(bytes);
            using var stream = new MemoryStream(bytes);
            using var doc = JsonDocument.Parse(stream, new() { AllowDuplicateProperties = false });
            T value = parse(doc.RootElement);
            _unreadable.Remove(name);
            return value;
        }
        // Any failure: a hand-edited file can make a parser throw almost anything, and it must not stop the menu.
        catch (Exception ex)
        {
            _unreadable.Add(name);
            context.Log($"Cannot read {name}; it will not be overwritten. {ex.Message}", LogLevel.Warn);
            return fallback;
        }
    }

    // verify gets the finished document and throws to keep the old file. A file that changed on disk
    // since it was read or written here is never replaced.
    internal bool Write(string name, Action<Utf8JsonWriter> write, Action<JsonElement>? verify = null)
    {
        string path = FilePath(name);
        // Fixing or removing the file and reloading the mod makes it writable again.
        if (_unreadable.Contains(name) && File.Exists(path))
        {
            context.Log($"Not saving {name}: the existing file could not be read.", LogLevel.Warn);
            return false;
        }
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(context.ConfigDirectory);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using var json = new Utf8JsonWriter(stream, new() { Indented = true });
                write(json);
                json.Flush();
                if (json.CurrentDepth != 0 || stream.Length is 0 or > MaxBytes)
                    throw new InvalidDataException("Incomplete or oversized JSON.");
            }
            if (verify != null)
            {
                using var stream = File.OpenRead(temp);
                using var doc = JsonDocument.Parse(stream);
                verify(doc.RootElement);
            }
            if (!Unchanged(name))
            {
                context.Log($"Not saving {name}: it changed on disk. Reload the menu to use the new file.", LogLevel.Warn);
                return false;
            }
            byte[] written = SHA256.HashData(File.ReadAllBytes(temp));
            File.Move(temp, path, overwrite: true);
            _seen[name] = written;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
            InvalidOperationException or ArgumentException or InvalidDataException or KeyNotFoundException)
        {
            context.Log($"Cannot save {name}. {ex.Message}", LogLevel.Warn);
            return false;
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { context.Log($"Cannot remove temporary file. {ex.Message}", LogLevel.Warn); }
        }
    }
}

internal readonly record struct Favorite(string Group, string Id);

internal sealed class Favorites(JsonStore store)
{
    private const int Capacity = 64;
    private const string FileName = "favorites.json";
    private readonly Dictionary<string, List<string>> _groups = store.Read(FileName, Parse, new(StringComparer.OrdinalIgnoreCase));

    // Refused as a whole: anything skipped here would be lost by the next save.
    private static Dictionary<string, List<string>> Parse(JsonElement root)
    {
        var groups = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in root.EnumerateObject())
        {
            var items = new List<string>();
            foreach (var value in group.Value.EnumerateArray())
            {
                if (value.ValueKind != JsonValueKind.String) throw new InvalidDataException("A favorite is not text.");
                string id = value.GetString()!.Trim().ToLowerInvariant();
                if (id.Length == 0 || items.Contains(id) || items.Count >= Capacity)
                    throw new InvalidDataException("Bad favorite in " + group.Name);
                items.Add(id);
            }
            if (!groups.TryAdd(group.Name, items)) throw new InvalidDataException("Repeated group " + group.Name);
        }
        return groups;
    }

    internal IReadOnlyList<string> Items(string group) => _groups.TryGetValue(group, out var items) ? items : [];
    internal bool Contains(Favorite key) => Items(key.Group).Contains(key.Id.Trim().ToLowerInvariant());

    internal bool Toggle(Favorite key)
    {
        string id = key.Id.Trim().ToLowerInvariant();
        if (id.Length == 0 || string.IsNullOrWhiteSpace(key.Group)) return false;
        var before = Items(key.Group);
        var next = before.ToList();
        if (!next.Remove(id))
        {
            if (next.Count >= Capacity) next.RemoveAt(0);
            next.Add(id);
        }
        return Save(key.Group, next);
    }

    internal bool Clear(string group) => !_groups.ContainsKey(group) || Save(group, []);

    private bool Save(string groupName, List<string> next)
    {
        _groups.TryGetValue(groupName, out var before);
        _groups[groupName] = next;
        if (store.Write(FileName, json =>
        {
            json.WriteStartObject();
            foreach (var (group, items) in _groups)
            {
                json.WriteStartArray(group);
                foreach (string value in items) json.WriteStringValue(value);
                json.WriteEndArray();
            }
            json.WriteEndObject();
        })) return true;
        if (before == null) _groups.Remove(groupName);
        else _groups[groupName] = before;
        return false;
    }
}
