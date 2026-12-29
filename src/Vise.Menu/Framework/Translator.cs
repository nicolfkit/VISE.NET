using System.Text.Json;
using Vise;

namespace ViseMenu.Framework;

// Port of upstream menu_i18n for the display boundary only: ids, saved data and logs stay English.
// The built-in packs are upstream's locale files. A <config>/locales/<code>.json file adds to or replaces them.
internal sealed class Translator(ViseContext context)
{
    internal const string English = "en";
    private static readonly string[] BuiltIn = ["de", "es", "fr", "pt-BR", "ru", "tr", "vi"];
    private const long MaxFileBytes = 4 * 1024 * 1024;
    private const int MaxCached = 4096;

    private readonly Dictionary<string, string> _cache = [];
    private Dictionary<string, string> _table = [];
    private List<(string Code, string Name)>? _languages;
    private string _code = English;

    private string Folder => Path.Combine(context.ConfigDirectory, "locales");

    private static string Embedded(string code) => $"ViseMenu.Data.Locale_{code}.json";

    private IEnumerable<FileInfo> Files()
    {
        var folder = new DirectoryInfo(Folder);
        if (!folder.Exists || folder.LinkTarget != null) return [];
        return folder.EnumerateFiles("*.json").Take(64)
            .Where(f => f.LinkTarget == null && f.Length <= MaxFileBytes &&
                Path.GetFileNameWithoutExtension(f.Name) is { Length: > 0 and <= 16 } code &&
                code.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'));
    }

    // Merges one pack into the table and returns its display name.
    private static string Merge(byte[] json, Dictionary<string, string> table)
    {
        ReadOnlyMemory<byte> data = json;
        if (data.Span.StartsWith("\uFEFF"u8)) data = data[3..];
        using var document = JsonDocument.Parse(data);
        string name = "";
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.Name == "_meta" && property.Value.ValueKind == JsonValueKind.Object &&
                property.Value.TryGetProperty("name", out var meta) && meta.ValueKind == JsonValueKind.String)
                name = meta.GetString()!;
            else if (property.Value.ValueKind != JsonValueKind.String) continue;
            else if (property.Name == "_name") name = property.Value.GetString()!;
            else if (table.Count < 32768 && property.Value.GetString() is { Length: > 0 } text) table[property.Name] = text;
        }
        return name;
    }

    private string Load(string code, Dictionary<string, string> table)
    {
        string name = "";
        if (BuiltIn.Contains(code))
        {
            using var stream = typeof(Translator).Assembly.GetManifestResourceStream(Embedded(code))!;
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            name = Merge(bytes, table);
        }
        foreach (var file in Files().Where(f => Path.GetFileNameWithoutExtension(f.Name) == code))
        {
            try
            {
                string own = Merge(File.ReadAllBytes(file.FullName), table);
                if (own.Length > 0) name = own;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                                           or InvalidOperationException)
            {
                context.Log($"Skipping locale {file.Name}. {ex.Message}", LogLevel.Warn);
            }
        }
        return name.Length > 0 ? name : code;
    }

    // English first, then every pack with its own name for itself.
    internal List<(string Code, string Name)> Languages
    {
        get
        {
            if (_languages != null) return _languages;
            var codes = BuiltIn.Concat(Files().Select(f => Path.GetFileNameWithoutExtension(f.Name)))
                .Where(c => c != English).Distinct().Order(StringComparer.Ordinal);
            _languages = [(English, "English")];
            foreach (string code in codes) _languages.Add((code, Load(code, [])));
            return _languages;
        }
    }

    internal void Reload()
    {
        _languages = null;
        _code = "";
    }

    internal void Use(string code)
    {
        if (code == _code) return;
        _code = code;
        _cache.Clear();
        _table = [];
        if (code != English && Languages.Any(l => l.Code == code)) Load(code, _table);
    }

    internal string Text(string text)
    {
        if (_table.Count == 0 || text.Length == 0) return text;
        if (_table.TryGetValue(text, out var hit) || _cache.TryGetValue(text, out hit)) return hit;
        if (_cache.Count >= MaxCached) _cache.Clear();
        return _cache[text] = ByPrefix(text);
    }

    // The longest translated prefix of a label that was put together with a runtime value.
    private string ByPrefix(string key)
    {
        const string Boundaries = ": ('\"";
        for (int cut = key.LastIndexOfAny([.. Boundaries]); cut >= 4; cut = key.LastIndexOfAny([.. Boundaries], cut - 1))
        {
            int stem = cut - 1;
            while (stem >= 0 && Boundaries.Contains(key[stem])) stem--;
            if (stem < 3) break;
            // Keep the punctuation of entries such as "FILTER: ".
            if (cut + 1 < key.Length && _table.TryGetValue(key[..(cut + 1)], out var head))
                return head + key[(cut + 1)..];
            // A bare space in prose is not enough evidence of an appended value.
            if (key[cut] == ' ' && !(cut + 1 < key.Length &&
                    (char.IsAsciiDigit(key[cut + 1]) || key[cut + 1] != ' ' && Boundaries.Contains(key[cut + 1]))))
                continue;
            if (_table.TryGetValue(key[..cut], out head)) return head + key[cut..];
        }
        return key;
    }
}
