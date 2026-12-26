using System.Collections.Immutable;

namespace Vise.Manager;

// Cross-thread snapshots never contain mod objects, delegates, or reflection metadata.
internal sealed record Row(string Label, Control Kind, string Value = "", string Category = "",
    float Fraction = -1, SettingColor Color = default, bool Editing = false);

internal sealed record View(string Title, string Subtitle, ImmutableArray<Row> Rows, int Selected,
    int First, int Count, string Description, string Hints, string ToggleKey);

internal sealed class Menu(Catalog catalog)
{
    private enum Page { Mods, Mod, Settings, Manager }
    private Page _page;
    private Mod? _mod;
    private int _revision;
    private int _index;
    private int _channel;
    private bool _capturing;
    private string? _text;
    private Preferences Preferences => catalog.Preferences;
    private List<Mod> Mods => catalog.Mods;
    private Mod Selected => _mod!;
    private Setting? Current => _page == Page.Settings && _index < Selected.Settings.Count
        ? Selected.Settings[_index] : null;
    private int Count => _page switch
    {
        Page.Mods => Mods.Count + 1,
        Page.Mod => 3,
        Page.Settings => Selected.Settings.Count + 1,
        _ => 4
    };

    internal void Reset() => Navigate(Page.Mods);

    private void Navigate(Page page, int index = 0)
    {
        _page = page;
        _revision = _mod?.Revision ?? 0;
        _index = index;
        _channel = 0;
        _capturing = false;
        _text = null;
        if (page == Page.Mods)
            _mod = null;
    }

    internal void Reconcile()
    {
        if (_mod != null && !Mods.Contains(_mod))
            Reset();
        if (_page == Page.Settings && Selected.Settings.Count == 0)
            Navigate(Page.Mod);
        if (_page == Page.Settings && Selected.Revision != _revision)
            Navigate(Page.Settings);
        _index = Math.Min(_index, Count - 1);
    }

    // False means close and release capture.
    internal bool Input(KeyBind key, bool repeat)
    {
        int vk = key.VirtualKey;
        if (repeat && vk is Keys.Enter or Keys.Escape)
            return true;
        if (_capturing)
        {
            if (repeat || Keys.IsModifier(vk))
                return true;
            if (vk is Keys.Escape or Keys.Back)
            {
                _capturing = false;
                return true;
            }
            if (_page == Page.Manager && !Keys.CanToggle(key))
                return true;
            _capturing = false;
            if (_page == Page.Manager)
            {
                Preferences.MenuKey = key;
                Preferences.Save();
            }
            else if (Current is { } binding)
                Selected.Edit(() => binding.Set(vk == Keys.Delete ? KeyBind.None : key));
            return true;
        }
        if (key == Preferences.MenuKey)
            return repeat;
        if (_text != null)
        {
            if (vk == Keys.Enter && Current is { } field)
            {
                Selected.Edit(() => field.Set(_text));
                _text = null;
            }
            else if (vk == Keys.Escape)
                _text = null;
            else if (vk == Keys.Back && _text.Length > 0)
                _text = _text[..(char.IsSurrogatePair(_text, Math.Max(0, _text.Length - 2)) ? ^2 : ^1)];
            else
            {
                char c = Keys.Translate(key);
                if (c != 0)
                    _text += c;
            }
            return true;
        }

        if (vk is Keys.Back or Keys.Escape)
        {
            if (repeat)
                return true;
            switch (_page)
            {
                case Page.Mods: return false;
                case Page.Mod: Navigate(Page.Mods, Mods.IndexOf(Selected)); break;
                case Page.Settings: Navigate(Page.Mod, 2); break;
                case Page.Manager: Navigate(Page.Mods, Mods.Count); break;
            }
            return true;
        }
        if (vk is Keys.Up or Keys.Down)
        {
            _index = (_index + (vk == Keys.Up ? -1 : 1) + Count) % Count;
            _channel = 0;
            return true;
        }
        if (vk is not (Keys.Left or Keys.Right or Keys.Enter or Keys.Delete))
            return true;
        bool enter = vk == Keys.Enter;
        bool adjust = vk is Keys.Left or Keys.Right;
        switch (_page)
        {
            case Page.Mods when enter:
                if (_index == Mods.Count)
                    Navigate(Page.Manager);
                else
                {
                    _mod = Mods[_index];
                    Navigate(Page.Mod);
                }
                break;
            case Page.Mod:
                if (_index == 0 && (enter || adjust) && !repeat)
                    catalog.Toggle(Selected);
                else if (_index == 1 && enter)
                    catalog.Reload(Selected);
                else if (_index == 2 && enter && Selected.Settings.Count != 0)
                    Navigate(Page.Settings);
                break;
            case Page.Manager:
                if (_index == 0 && enter)
                    catalog.Scan(reloadAll: true);
                else if (_index == 1 && enter)
                    catalog.Scan();
                else if (_index == 2 && (enter || adjust) && !repeat)
                {
                    Preferences.AutoReload = !Preferences.AutoReload;
                    Preferences.Save();
                    catalog.Watch();
                    if (Preferences.AutoReload)
                        catalog.Scan();
                }
                else if (_index == 3 && enter)
                    _capturing = true;
                break;
            case Page.Settings:
                if (Current is not { } setting)
                {
                    if (enter)
                        Selected.Edit(() => Selected.Settings.ForEach(s => s.Reset()));
                }
                else if (vk == Keys.Delete)
                    Selected.Edit(setting.Reset);
                else if (enter && setting.Kind == Control.Key)
                    _capturing = true;
                else if (enter && setting.Kind == Control.Text)
                    _text = setting.Display();
                else if (enter && setting.Kind == Control.Button)
                    Selected.Edit(setting.Invoke);
                else if (enter && setting.Kind == Control.Color)
                    _channel = (_channel + 1) % 4;
                else if (adjust || setting.Kind is Control.Toggle or Control.Choice)
                    Selected.Edit(() => setting.Adjust(vk == Keys.Left ? -1 : 1, _channel));
                break;
        }
        return true;
    }

    internal View Snapshot()
    {
        const int visible = 10;
        int first = Math.Clamp(_index - visible / 2, 0, Math.Max(0, Count - visible));
        var rows = ImmutableArray.CreateBuilder<Row>();
        for (int i = first; i < Math.Min(first + visible, Count); ++i)
            rows.Add(MakeRow(i));

        var (title, subtitle, description) = _page switch
        {
            Page.Mods when _index < Mods.Count => ("Mods", $"{Mods.Count} installed",
                Mods[_index].Error ?? Mods[_index].Details),
            Page.Mods => ("Mods", $"{Mods.Count} installed", "Manage automatic reloads, scan for mods and change the menu key."),
            Page.Mod => (Selected.Name, Selected.Details, Selected.Error ?? Selected.Status),
            Page.Settings => ("Settings", Selected.Name, Describe(Current)),
            _ => ("Manager", "VISE.NET", _index switch
            {
                0 => "Unload and reload all enabled mods from disk.",
                1 => "Find new mods and remove missing ones.",
                2 => "Watch the mods folder and reload changed assemblies automatically.",
                _ => "Choose a shortcut to open and close this panel."
            })
        };
        if (_capturing)
            description = _page == Page.Manager
                ? "Choose a shortcut that leaves the navigation keys available."
                : "Hold Shift, Ctrl or Alt to include a modifier.";
        else if (_text != null)
            description = "Enter saves the new text. Esc restores the previous value.";

        string hints = _capturing ? "Press a key combination     Esc  Cancel" + (_page == Page.Manager ? "" : "     Del  Clear")
            : _text != null ? "Type to edit     Backspace  Erase     Enter  Save     Esc  Cancel"
            : Current?.Kind == Control.Color ? "Left/Right  Adjust     Enter  Channel     Del  Reset     Esc  Back"
            : _page == Page.Settings ? "Up/Down  Move    Left/Right  Adjust    Enter  Select    Del  Reset    Esc  Back"
            : "Up/Down  Move       Enter  Select       Esc  Back";
        return new(title, subtitle, rows.ToImmutable(), _index, first, Count, description, hints, Keys.Name(Preferences.MenuKey));
    }

    private static string Describe(Setting? setting)
    {
        if (setting == null)
            return "Restore all settings for this mod.";
        if (!string.IsNullOrWhiteSpace(setting.Info.Description))
            return setting.Info.Description;
        return setting.Kind switch
        {
            Control.Key => "Press Enter to bind a shortcut, then press the key combination.",
            Control.Text => "Press Enter to edit the text.",
            Control.Color => "Choose a channel with Enter and adjust its value from 0 to 255.",
            Control.ReadOnly => "The mod supplies this value. It cannot be edited here.",
            Control.Button => "Press Enter to run this action.",
            Control.Toggle => "Press Enter to switch this setting on or off.",
            _ => "Use Left and Right to adjust the value."
        };
    }

    private Row MakeRow(int i)
    {
        bool capture = i == _index && _capturing;
        return _page switch
        {
            Page.Mods when i == Mods.Count => new("Manager", Control.Link, "Open"),
            Page.Mods => new(Mods[i].Name, Control.Status, Mods[i].Status),
            Page.Mod when i == 0 => new("Enabled", Control.Toggle, (!Preferences.Disabled.Contains(Selected.Folder)).ToString()),
            Page.Mod when i == 1 => new("Reload", Control.Button, "Run"),
            Page.Mod => new("Settings", Selected.Settings.Count == 0 ? Control.ReadOnly : Control.Link,
                Selected.Settings.Count == 0 ? "Unavailable" : "Open"),
            Page.Manager when i == 0 => new("Reload all", Control.Button, "Run"),
            Page.Manager when i == 1 => new("Rescan", Control.Button, "Run"),
            Page.Manager when i == 2 => new("Auto-reload", Control.Toggle, Preferences.AutoReload.ToString()),
            Page.Manager => new("Menu key", Control.Key, capture ? "Press a key..." : Keys.Name(Preferences.MenuKey), Editing: capture),
            Page.Settings when i == Selected.Settings.Count => new("Reset to defaults", Control.Button, "Reset"),
            _ => SettingRow(Selected.Settings[i], i == _index)
        };
    }

    private Row SettingRow(Setting setting, bool selected)
    {
        var color = setting.Value is SettingColor c ? c : default;
        string value = setting.Kind switch
        {
            Control.Key when selected && _capturing => "Press a key...",
            Control.Text when selected && _text != null => _text + "|",
            Control.ReadOnly => setting.Display() + "  (read only)",
            Control.Button => "Run",
            Control.Color => $"{Channel(0, color.R)}  {Channel(1, color.G)}  {Channel(2, color.B)}  {Channel(3, color.A)}",
            _ => setting.Display()
        };
        return new(setting.Info.Label, setting.Kind, value, setting.Info.Category, setting.Fraction, color,
            selected && (_text != null || _capturing));

        string Channel(int index, byte amount)
        {
            string label = "RGBA"[index] + " " + amount;
            return selected && index == _channel ? $"[{label}]" : label;
        }
    }
}
