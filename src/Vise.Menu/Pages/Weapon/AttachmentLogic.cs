using ViseMenu.Framework;

namespace ViseMenu.Pages.Weapon;

// Port of the pure parts of upstream weapon_loadout_logic.hpp.
internal static class AttachmentLogic
{
    internal const int MaxPerWeapon = 16;
    private const uint NoSlot = 0xA1212100;

    internal static bool SpecificSlot(uint slot) => slot is not (0 or NoSlot);

    // Drops invalid hashes and second items for one item or slot, and keeps at most sixteen.
    internal static Attachment[] Sanitize(uint weapon, IEnumerable<Attachment> raw)
    {
        var kept = new List<Attachment>();
        foreach (var a in raw)
        {
            if (kept.Count >= MaxPerWeapon) break;
            if (a.Item == 0 || a.Item == weapon) continue;
            uint slot = a.Slot == NoSlot ? 0 : a.Slot;
            if (kept.Exists(k => k.Item == a.Item || SpecificSlot(slot) && k.Slot == slot)) continue;
            kept.Add(new(a.Item, slot));
        }
        return kept.ToArray();
    }

    // Active attachments that the target would replace.
    internal static IEnumerable<WeaponMod> Conflicts(IEnumerable<WeaponMod> mods, uint item, uint slot) =>
        SpecificSlot(slot) ? mods.Where(m => m.Item != 0 && m.Item != item && m.Active && m.Slot == slot) : [];

    // The game's labels carry markup and button prompts. Empty when it is not a name.
    internal static string Label(string raw, int max = 26)
    {
        if (raw.Contains("~INPUT_", StringComparison.OrdinalIgnoreCase) ||
            raw.Contains("~PAD_", StringComparison.OrdinalIgnoreCase)) return "";
        var text = new System.Text.StringBuilder();
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (c == '~')
            {
                int close = raw.IndexOf('~', i + 1);
                if (close < 0 || close - i > 24) return "";
                if (raw[(i + 1)..close] is "n" or "N") c = ' ';
                else { i = close; continue; }
                i = close;
            }
            if (char.IsControl(c)) c = ' ';
            if (c != ' ' || text.Length > 0 && text[^1] != ' ') text.Append(c);
        }
        string clean = text.ToString().TrimEnd(' ');
        if (clean.Length >= 56 || clean.Contains(". ", StringComparison.Ordinal) ||
            ((string[])["press ", "hold ", "use ", "toggle "]).Any(p => clean.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            return "";
        return clean.Length <= max ? clean : clean[..(max - 3)].TrimEnd(' ', '-', '/') + "...";
    }

    internal static string CategoryName(WeaponMod mod) => Label(mod.CategoryName, 22) is { Length: > 0 } name ? name
        : mod.Slot switch
        {
            0x386173CC or 0xCD6D48B3 => "Muzzles", 0x155872EB => "Magazines", 0xFFA045CD => "Optics",
            0x02474CD2 => "Finishes", _ => "Mods",
        };

    internal static string ModName(WeaponMod mod) => Label(mod.Name) is { Length: > 0 } name ? name
        : $"{mod.Slot switch { 0x386173CC or 0xCD6D48B3 => "Muzzle", 0x155872EB => "Mag", 0xFFA045CD => "Optic", 0x02474CD2 => "Finish", _ => "Mod" }} #{mod.Item & 0xFFFF:X4}";

    // Working parts first, colors and finishes last.
    internal static int Rank(uint category, string title, uint slot)
    {
        switch (category)
        {
            case 0xBF26DD9F: return 1;
            case 0xE86BF909: return 2;
            case 0x7986A5A2: return 3;
            case 0x3953CF29: return 7;
            case 0x0C790DEA: return 8;
            case 0xD1289586: return 100;
            case 0x8DD51487: return 101;
        }
        bool Has(params string[] words) => words.Any(w => title.Contains(w, StringComparison.OrdinalIgnoreCase));
        if (Has("muzzle", "suppressor", "silencer")) return 1;
        if (Has("optic", "sight", "scope", "range")) return 2;
        if (Has("mag", "clip", "drum")) return 3;
        if (Has("barrel")) return 4;
        if (Has("grip")) return 5;
        if (Has("light", "laser", "rail", "tactical") && !Has("modern", "color", "finish")) return 6;
        if (Has("stock", "brace", "slide")) return 7;
        if (Has("trigger", "hammer", "bolt", "action", "receiver", "frame")) return 8;
        if (Has("color", "colour", "finish", "paint", "tint", "camo", "metal", "coat", "wrap", "engrav", "pattern",
                "livery", "classic", "modern", "luxury", "pastel", "neon", "matte", "gloss", "style", "theme")) return 100;
        return slot == 0x02474CD2 ? 100 : 50;
    }
}
