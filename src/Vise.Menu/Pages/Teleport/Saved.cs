using System.Numerics;
using System.Text.Json;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Shell;

internal sealed partial class ShellArea
{
    private sealed record Spot(string Name, Vector3 Point, float Heading);
    private readonly List<Spot> _locations = [], _bookmarks = [];
    private readonly Dictionary<Spot, int> _pins = new(ReferenceEqualityComparer.Instance);
    private double _pinTimer;

    private void LoadSpots()
    {
        Load("saved_locations.json", "locations", _locations, true);
        Load("bookmarks.json", "bookmarks", _bookmarks, false);

        void Load(string file, string key, List<Spot> list, bool degrees)
        {
            // Refused as a whole: anything skipped or not understood here would be lost by the next save.
            list.AddRange(_menu.Store.Read(file, root =>
            {
                // Upstream's saved locations carry a schema version.
                if (degrees && root.TryGetProperty("schema_version", out var schema))
                {
                    JsonStore.Only(root, key, "schema_version");
                    if (schema.GetInt32() != 1) throw new InvalidDataException("Unknown version.");
                }
                else JsonStore.Only(root, key);
                var spots = new List<Spot>();
                foreach (var item in root.GetProperty(key).EnumerateArray())
                {
                    string turn = degrees ? "heading_deg" : "heading_rad";
                    JsonStore.Only(item, "name", "x", "y", "z", turn, degrees ? "zone_name" : turn);
                    string name = item.GetProperty("name").GetString()!.Trim();
                    float x = Number(item, "x"), y = Number(item, "y"), z = Number(item, "z");
                    float heading = item.TryGetProperty(turn, out _) ? Number(item, turn) : 0;
                    if (name.Length is 0 or > 80 || name.Any(char.IsControl) || Region(x, y) == "Out of Bounds" ||
                        spots.Count >= 64 || item.TryGetProperty("zone_name", out var zone) &&
                        zone.ValueKind != JsonValueKind.String)
                        throw new InvalidDataException("Bad entry in " + file);
                    spots.Add(new(name, new(x, y, z), degrees ? heading % 360 * MathF.PI / 180 : heading));
                }
                return spots;
            }, new List<Spot>()));
        }

        static float Number(JsonElement item, string key) =>
            item.GetProperty(key).GetSingle() is var value && float.IsFinite(value)
                ? value : throw new InvalidDataException("Bad " + key);
    }

    private void Commit(List<Spot> list, List<Spot> next, string message)
    {
        bool locations = list == _locations;
        if (!_menu.Store.Write(locations ? "saved_locations.json" : "bookmarks.json", w =>
        {
            w.WriteStartObject();
            if (locations) w.WriteNumber("schema_version", 1);
            w.WriteStartArray(locations ? "locations" : "bookmarks");
            foreach (var spot in next)
            {
                w.WriteStartObject();
                w.WriteString("name", spot.Name);
                w.WriteNumber("x", spot.Point.X);
                w.WriteNumber("y", spot.Point.Y);
                w.WriteNumber("z", spot.Point.Z);
                if (locations)
                {
                    w.WriteNumber("heading_deg", Degrees(spot.Heading));
                    w.WriteString("zone_name", Region(spot.Point.X, spot.Point.Y));
                }
                else w.WriteNumber("heading_rad", spot.Heading);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }))
        {
            _menu.Toast("Save failed. List unchanged.");
            return;
        }
        list.Clear();
        list.AddRange(next);
        _pinTimer = 0;
        _menu.Toast(message);
    }

    private static float Degrees(float radians) => (radians % MathF.Tau * (180 / MathF.PI) + 360) % 360;

    private void SaveSpot(bool location)
    {
        var list = location ? _locations : _bookmarks;
        if (list.Count >= 64) { _menu.Toast("Limit reached (64/64). Delete one first."); return; }
        if (!Current(out var target, out var point)) return;
        string region = Region(point.X, point.Y);
        if (region == "Out of Bounds") { _menu.Toast(region); return; }
        int index = list.Count + 1;
        string name;
        do name = $"{region} #{index++}";
        while (list.Any(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)));
        Commit(list, [.. list, new(name, point, _menu.Entities.Heading(target))], "Saved " + name);
    }

    private void Delete(List<Spot> list, Spot? item)
    {
        if (item == null || !list.Contains(item)) { _menu.Toast("Nothing to delete"); return; }
        var copy = list.ToList();
        copy.Remove(item);
        Commit(list, copy, "Deleted " + item.Name);
    }

    private void Saved(Page page, bool locations)
    {
        var list = locations ? _locations : _bookmarks;
        page.Action(locations ? "Save Current Spot" : "Save Current Position",
            "Save your coordinates and heading with an automatic region name.", () => SaveSpot(locations), badge: $"{list.Count}/64");
        page.Toggle("Show Bookmark Blips on Minimap", "Show saved locations and bookmarks on the minimap.",
            () => _menu.BookmarkBlips, v => { _menu.BookmarkBlips = v; _pinTimer = 0; });
        if (list.Count > 0)
        {
            page.Section((locations ? "SAVED SPOTS" : "BOOKMARKS") + $" ({list.Count})");
            foreach (var item in list)
            {
                var (x, y, z) = (item.Point.X, item.Point.Y, item.Point.Z);
                page.Action(item.Name, $"({x:F1}, {y:F1}, {z:F1})  {Degrees(item.Heading):F0} deg. Enter to warp, F7 to delete.",
                    () => Warp(item.Point, item.Name, true, item.Heading), badge: $"{x:F0}, {y:F0}",
                    secondary: () => Delete(list, item));
            }
        }
        if (!locations && list.Count == 0) return;
        page.Section(locations ? "MANAGE SAVED SPOTS" : "MANAGE BOOKMARKS");
        page.Action(locations ? "Delete Last Saved Spot" : "Delete Last Bookmark",
            "Remove the most recent entry.", () => Delete(list, list.LastOrDefault()));
        if (locations)
            page.Action("Clear All Saved Spots", "Remove all saved locations. Press twice to confirm.",
                () => Commit(list, [], "Cleared all saved spots"), confirm: true);
        else page.Submenu("Delete Individual Bookmark", "Select a bookmark to remove.", "tp_saved_delete");
    }

    private void DeleteBookmarks(Page page)
    {
        if (_bookmarks.Count == 0) { page.Status(() => "No Saved Bookmarks"); return; }
        page.Section($"SELECT BOOKMARK TO DELETE ({_bookmarks.Count})");
        foreach (var spot in _bookmarks)
            page.Action("Delete " + spot.Name, "Remove this bookmark.", () => Delete(_bookmarks, spot), badge: "DEL");
    }

    private void SyncPins(double dt)
    {
        if (!_menu.BookmarkBlips && _pins.Count == 0 || (_pinTimer -= dt) > 0) return;
        _pinTimer = .5;
        foreach (var (spot, id) in _pins)
        {
            if (_menu.BookmarkBlips && (_locations.Contains(spot) || _bookmarks.Contains(spot)) && _menu.Blips.Exists(id)) continue;
            _menu.Blips.Remove(id);
            _pins.Remove(spot);
        }
        if (!_menu.BookmarkBlips) return;
        foreach (var spot in _locations.Concat(_bookmarks))
        {
            if (_pins.ContainsKey(spot)) continue;
            int id = _menu.Blips.Add(spot.Point);
            if (id == 0) continue;
            _pins.Add(spot, id);
            Context.Call(BLIP_OVERRIDE_COLOUR, id, true, 0x96085F9Cu);
            Context.Call(SET_BLIP_SCALE, id, .85f);
        }
    }
}
