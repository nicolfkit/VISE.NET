using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace ViseMenu.Framework;

internal sealed partial class Menu
{
    // The payload of vise.language is a JSON string with the language code.
    internal void UseCoreLanguage(string payload)
    {
        string? code = Read(payload, root => root.ValueKind == JsonValueKind.String ? root.GetString() : null);
        if (code != null && Translator.Languages.FirstOrDefault(l => l.Code.Equals(code, StringComparison.OrdinalIgnoreCase))
                .Code is { } known)
            Settings.Language = known;
    }

    internal void PackageSkipped(string payload)
    {
        string? message = Read(payload, root => root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null);
        Toast(message is { Length: > 0 } ? message : "A Luau package was skipped. Check vise.log.");
    }

    private static string? Read(string payload, Func<JsonElement, string?> pick)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            return pick(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // How the core is asked for its language. Replaced by tests.
    internal static Func<string?> CoreLanguage { get; set; } = QueryCoreLanguage;

    // At load, follow the core's language unless the player's settings file already names one.
    internal static void AdoptCoreLanguage(Preferences settings, string configFile, Translator translator)
    {
        try
        {
            if (File.Exists(configFile))
            {
                using var document = JsonDocument.Parse(File.ReadAllBytes(configFile));
                if (document.RootElement.TryGetProperty(nameof(Preferences.Language), out _)) return;
            }
        }
        // A damaged file says nothing about the player's choice. Leave the default.
        catch (Exception) { return; }
        if (CoreLanguage() is { } code && translator.Languages
                .FirstOrDefault(l => l.Code.Equals(code, StringComparison.OrdinalIgnoreCase)).Code is { } known)
            settings.Language = known;
    }

    private static unsafe string? QueryCoreLanguage()
    {
        if (!OperatingSystem.IsWindows()) return null;
        nint core = GetModuleHandleW("vise_core.dll");
        if (core == 0 || !NativeLibrary.TryGetExport(core, "vise_core_get_language_v1", out nint export)) return null;
        byte* text = stackalloc byte[32];
        int length = ((delegate* unmanaged<byte*, uint, int>)export)(text, 32);
        return length is > 0 and < 32 ? Encoding.UTF8.GetString(text, length) : null;
    }

    // Tells VISE which language the player picked, so that other plugins follow. Only newer cores have this.
    internal static unsafe void ShareLanguage(string code)
    {
        if (!OperatingSystem.IsWindows()) return;
        nint core = GetModuleHandleW("vise_core.dll");
        if (core == 0 || !NativeLibrary.TryGetExport(core, "vise_core_set_language_v1", out nint export)) return;
        fixed (byte* text = Encoding.UTF8.GetBytes(code + '\0'))
            ((delegate* unmanaged<byte*, int>)export)(text);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint GetModuleHandleW(string name);
}
