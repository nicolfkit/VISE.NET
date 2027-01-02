using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Vise;
using ViseMenu.Framework;

namespace ViseMenu.Pages.Shell;

// Script menus from %LOCALAPPDATA%\VISE\custom_menu.json. C++ plugin submenus need native exports.
internal sealed partial class ShellArea
{
    private sealed class ExtItem
    {
        internal required string Id, Label, Description;
        internal bool IsToggle, On;
    }

    private sealed record ExtMenu(string Id, string Title, string Description, List<ExtItem> Items);

    private readonly List<ExtMenu> _extensions = [];
    private Page _extensionsPage = null!;
    private string _bridge = "";
    private (DateTime Written, long Size) _bridgeStamp;
    private double _nextBridge;
    private long _sequence;
    private readonly string _session = DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture);

    private void RegisterExtensions()
    {
        string local = Environment.GetEnvironmentVariable("LOCALAPPDATA") is { Length: > 0 } set ? set : Path.GetTempPath();
        _bridge = Path.Combine(local, "VISE");
        _extensionsPage = Root(120, "extensions", "EXTENSIONS & CUSTOM MENUS", "Extensions & Custom Menus",
            "Script menus from custom_menu.json and plugin reload.");
        _menu.Dynamic("ext_*", "EXTENSION", ExtensionRows);
        SyncBridge(force: true);
        ExtensionMenus(_extensionsPage);
    }

    private void TickBridge()
    {
        if (_elapsed >= _nextScan && _menu.Open &&
            _menu.CurrentPage is "luau_scripts" or "misc_diagnostics" or "settings_perf")
        {
            _nextScan = _elapsed + 1.5;
            RefreshScripts();
        }
        if (_elapsed < _nextBridge) return;
        _nextBridge = _elapsed + 1;
        if (SyncBridge(force: false)) RebuildExtensions();
    }

    private void RebuildExtensions()
    {
        _extensionsPage.Rows.Clear();
        ExtensionMenus(_extensionsPage);
        _menu.Refresh();
    }

    private static string Clean(string text, int max) =>
        new string(text.Where(c => !char.IsControl(c)).Take(max).ToArray()).Trim();

    private static string CleanId(string text) =>
        new string(text.Where(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.').Take(64).ToArray());

    private static List<ExtMenu> Parse(string json)
    {
        using var document = JsonDocument.Parse(json, new() { MaxDepth = 16 });
        string Text(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        var menus = new List<ExtMenu>();
        int total = 0;
        foreach (var menu in document.RootElement.GetProperty("menus").EnumerateArray().Take(64))
        {
            string id = CleanId(Text(menu, "id")), title = Clean(Text(menu, "title"), 80);
            if (id.Length == 0 || title.Length == 0) throw new FormatException("A menu needs an id and a title.");
            var items = new List<ExtItem>();
            if (menu.TryGetProperty("items", out var list))
                foreach (var item in list.EnumerateArray().Take(512 - total))
                {
                    string label = Clean(Text(item, "label"), 80);
                    if (label.Length == 0) throw new FormatException("An item needs a label.");
                    bool toggle = Text(item, "type") == "toggle";
                    items.Add(new()
                    {
                        Id = CleanId(Text(item, "id")) is { Length: > 0 } own ? own : CleanId(label),
                        Label = label,
                        Description = Clean(Text(item, "description"), 240),
                        IsToggle = toggle,
                        On = toggle && item.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.True,
                    });
                }
            total += items.Count;
            if (menus.Any(m => m.Id == id)) continue;
            string description = Clean(Text(menu, "description"), 240);
            menus.Add(new(id, title, description.Length > 0 ? description
                : "Custom submenu loaded from custom_menu.json (.luau bridge).", items));
        }
        return menus;
    }

    // True when the menus changed. A bad file keeps the previous menus.
    private bool SyncBridge(bool force)
    {
        try
        {
            var file = new FileInfo(Path.Combine(_bridge, "custom_menu.json"));
            if (!file.Exists)
            {
                bool had = _extensions.Count > 0;
                _extensions.Clear();
                _bridgeStamp = default;
                return had;
            }
            var stamp = (file.LastWriteTimeUtc, file.Length);
            if (file.LinkTarget != null || file.Length is 0 or > 256 * 1024 || !force && stamp == _bridgeStamp) return false;
            var menus = Parse(File.ReadAllText(file.FullName));
            _bridgeStamp = stamp;
            // Keep the state of toggles that survive the reload.
            foreach (var menu in menus)
                foreach (var item in menu.Items)
                    if (_extensions.Find(m => m.Id == menu.Id)?.Items.Find(i => i.Id == item.Id) is { IsToggle: true } old)
                        item.On = old.On;
            _extensions.Clear();
            _extensions.AddRange(menus);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException
                                       or InvalidOperationException or KeyNotFoundException)
        {
            Context.Log("Cannot read custom_menu.json. " + ex.Message, LogLevel.Warn);
            return false;
        }
    }

    private bool Send(string menu, string item, string type, bool value)
    {
        try
        {
            Directory.CreateDirectory(_bridge);
            string path = Path.Combine(_bridge, "custom_menu_cmd.json");
            File.WriteAllText(path + ".tmp", Json(w =>
            {
                w.WriteString("session", _session);
                w.WriteNumber("seq", ++_sequence);
                w.WriteString("menu_id", menu);
                w.WriteString("item_id", item);
                w.WriteString("type", type);
                w.WriteBoolean("value", value);
            }));
            File.Move(path + ".tmp", path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Context.Log("Cannot write custom_menu_cmd.json. " + ex.Message, LogLevel.Warn);
            return false;
        }
    }

    private void ExtensionRows(Page page, string id)
    {
        if (_extensions.Find(m => m.Id == id) is not { } menu)
        {
            page.Action("Submenu no longer registered", "The plugin or script that registered this submenu has unloaded it.",
                () => { });
            return;
        }
        if (menu.Items.Count == 0)
            page.Action("No items in this submenu", "This extension submenu has no visible items.", () => { });
        foreach (var item in menu.Items)
        {
            string help = item.Description.Length > 0 ? item.Description : menu.Description;
            // Two items with one id cannot be told apart.
            string? identity = menu.Items.Count(i => i.Id == item.Id) == 1 ? menu.Id + "/" + item.Id : null;
            if (item.IsToggle)
            {
                page.Toggle(item.Label, help, () => item.On, value =>
                {
                    if (!Send(menu.Id, item.Id, "toggle", value)) _menu.Toast("Could not send command for " + item.Label);
                    else
                    {
                        item.On = value;
                        _menu.Toast($"{item.Label} {(value ? "ON" : "OFF")}");
                    }
                });
                page.Rows[^1] = page.Rows[^1] with { Identity = identity };
            }
            else
                page.Action(item.Label, help, () =>
                {
                    if (!Send(menu.Id, item.Id, "action", false)) _menu.Toast("Could not send command for " + item.Label);
                });
        }
    }

    private static unsafe (nint Count, nint Reload) CoreReload()
    {
        if (!OperatingSystem.IsWindows()) return default;
        nint core = GetModuleHandleW("vise_core.dll");
        return core != 0 && NativeLibrary.TryGetExport(core, "vise_core_get_reloadable_plugin_count", out nint count) &&
            NativeLibrary.TryGetExport(core, "vise_core_reload_plugin", out nint reload) &&
            ((delegate* unmanaged<uint>)count)() > 0 ? (count, reload) : default;
    }

    private static unsafe bool ReloadPlugins(nint reload) => ((delegate* unmanaged<byte*, int>)reload)(null) != 0;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint GetModuleHandleW(string name);

    private void ExtensionMenus(Page page)
    {
        if (CoreReload() is { Reload: not 0 } core)
            page.Action("Reload Eligible Plugins",
                "Restart eligible native plugins from disk, including quarantined plugins. See vise.log for results.",
                () => _menu.Toast(ReloadPlugins(core.Reload) ? "Plugin reload requested" : "Plugin reload unavailable"));
        if (_extensions.Count > 0)
        {
            page.Section("REGISTERED SUBMENUS");
            foreach (var menu in _extensions)
                page.Rows.Add(new(menu.Title, menu.Description, RowKind.Submenu, () => $"Luau ({menu.Items.Count})",
                    Target: "ext_" + menu.Id));
        }
        else
        {
            page.Section("NO EXTENSIONS REGISTERED");
            page.Action("No custom plugin or script menus yet",
                "Luau scripts can write %LOCALAPPDATA%\\VISE\\custom_menu.json.",
                () => _menu.Toast("See %LOCALAPPDATA%\\VISE\\custom_menu.json"));
        }
        page.Section("SCRIPT BRIDGE");
        page.Action("Refresh Script Menus (custom_menu.json)",
            "Re-reads %LOCALAPPDATA%\\VISE\\custom_menu.json to pick up newly registered .luau script menus.", () =>
            {
                bool changed = SyncBridge(force: true);
                if (changed) RebuildExtensions();
                _menu.Toast(changed ? "Custom script menus reloaded" : "No custom_menu.json found or no changes");
            });
    }
}
