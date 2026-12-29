using System.Text;

namespace ViseMenu.Framework;

// Upstream's runner override: `lock_game_input` under [vise] in vise.ini wins over the saved setting,
// and changing the setting updates the key. A file without the key is never written.
internal sealed class InputLockIni
{
    private const string Key = "lock_game_input";
    private const long MaxBytes = 256 * 1024;
    private readonly string _path;

    internal bool Value { get; private set; }

    private InputLockIni(string path, bool value) => (_path, Value) = (path, value);

    // The first candidate that is a regular file decides, as upstream does.
    internal static InputLockIni? Find(params string[] candidates)
    {
        foreach (string path in candidates)
        {
            try
            {
                if (!Regular(path)) continue;
                return Line(Read(path), out _, out _, out string text) && Parse(text) is { } value
                    ? new(path, value) : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }
        return null;
    }

    // False when the file could not be updated.
    internal bool Write(bool value)
    {
        Value = value;
        string temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            if (!Regular(_path)) return false;
            string content = Read(_path);
            if (!Line(content, out int start, out int length, out _)) return true;
            File.WriteAllText(temp, content[..start] + (value ? "true" : "false") + content[(start + length)..],
                Encoding.Latin1);
            File.Move(temp, _path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool Regular(string path) => File.Exists(path) && new FileInfo(path) is { LinkTarget: null, Length: <= MaxBytes };

    // Latin-1 maps every byte to one character and back, so the rest of the file is kept as it is.
    private static string Read(string path) => Encoding.Latin1.GetString(File.ReadAllBytes(path));

    // Where the value of the first [vise] lock_game_input sits, without spaces or a trailing comment.
    private static bool Line(string content, out int start, out int length, out string value)
    {
        (start, length, value) = (0, 0, "");
        bool inside = false;
        for (int at = 0, next; at < content.Length; at = next)
        {
            int end = content.IndexOf('\n', at);
            next = end < 0 ? content.Length : end + 1;
            string line = content[at..next];
            // A UTF-8 byte order mark reads as these three characters.
            string trimmed = (at == 0 && line.StartsWith("\u00EF\u00BB\u00BF", StringComparison.Ordinal) ? line[3..] : line).Trim();
            if (trimmed.StartsWith('['))
            {
                inside = trimmed.Split(']')[0][1..].Trim().Equals("vise", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            int equals = line.IndexOf('=');
            if (!inside || equals < 0 || !line[..equals].Trim().Equals(Key, StringComparison.OrdinalIgnoreCase)) continue;
            int from = equals + 1, to = line.IndexOfAny([';', '#', '\r', '\n'], from);
            if (to < 0) to = line.Length;
            while (from < to && line[from] is ' ' or '\t') from++;
            while (to > from && line[to - 1] is ' ' or '\t') to--;
            (start, length, value) = (at + from, to - from, line[from..to]);
            return true;
        }
        return false;
    }

    private static bool? Parse(string text) =>
        text == "1" || text.Equals("true", StringComparison.OrdinalIgnoreCase) ? true
        : text == "0" || text.Equals("false", StringComparison.OrdinalIgnoreCase) ? false
        : null;
}
