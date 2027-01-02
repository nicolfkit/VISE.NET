using System.Numerics;
using Vise;
using ViseMenu.Data;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Shell;

internal sealed partial class ShellArea
{
    private int _forward = 15, _up = 50;

    private void RegisterTeleport()
    {
        LoadSpots();
        var page = Root(80, "teleport", "TELEPORT MENU", "Teleport Menu", "Waypoint, roads, landmarks, shops and saved spots.");
        page.Submenu("Saved Locations", "Save custom warp points with a heading.", "tp_saved_locations");
        page.Rows.Add(new("Teleport to Waypoint", "Stream collision and probe ground at your map waypoint.",
            RowKind.Action, () => _menu.Settings.WaypointKey == "Off" ? "TP" : _menu.Settings.WaypointKey,
            _ => _menu.Waypoint.FromMap()));
        page.Toggle("Always Teleport to Waypoint", "Automatically teleports you the moment you place a new map waypoint.",
            () => _autoWaypoint, v => _autoWaypoint = v);
        page.Action("Teleport to Nearest Road", "Use the nearest road node and its heading.", NearestRoad, badge: "ROAD");
        page.Submenu("Quick Teleport Presets", "Leonida landmarks, sky overlooks and cardinal hops.", "tp_presets");
        page.Submenu("World POIs & Shops", "Search shops, safehouses and other landmarks.", "tp_pois");
        page.Action("Undo Last Teleport", "Return to the position before the last teleport.", () =>
        {
            if (!_menu.Waypoint.Undo()) _menu.Toast("No previous teleport available");
        });
        Distance("Teleport Forward (m)", () => _forward, v => _forward = v, 5, 100, 5, Forward);
        page.Action("Go Forward Now", "Move forward by the selected distance.", Forward);
        Distance("Teleport Up (m)", () => _up, v => _up = v, 10, 500, 10, Up);
        page.Action("Go Up Now", "Move up by the selected height.", Up);
        page.Action("Teleport to Space (4000m)", "Move to 4000 m above sea level.", () =>
        {
            if (Current(out _, out var pos)) Warp(pos with { Z = 4000 }, "space", false);
        });
        page.Submenu("Saved Bookmarks", "Manage up to 64 custom bookmarks.", "tp_saved");
        RegisterPresets();
        RegisterPois();
        Dynamic("tp_saved_locations", "SAVED LOCATIONS", p => Saved(p, true));
        Dynamic("tp_saved", "SAVED BOOKMARKS", p => Saved(p, false));
        Dynamic("tp_bookmarks", "SAVED BOOKMARKS", p => Saved(p, false));
        Dynamic("tp_saved_delete", "DELETE BOOKMARK", DeleteBookmarks);

        void Distance(string label, Func<int> get, Action<int> set, int min, int max, int step, Action run)
        {
            page.Rows.Add(new(label, "Left and Right adjust distance. Enter teleports.", RowKind.Slider,
                () => get().ToString(), d =>
                {
                    if (d == 0) run();
                    else set(Math.Clamp(get() + step * d, min, max));
                }, Fraction: () => (float)(get() - min) / (max - min)));
        }
    }

    private bool _autoWaypoint;
    // The last waypoint seen. Null until the first look after the row was switched on.
    private (bool Active, Vector3 Point)? _lastWaypoint;

    // Port of upstream waypoint_tp_logic: switching the row on never fires for a pin already on the map.
    private void PollWaypoint()
    {
        if (!_autoWaypoint)
        {
            _lastWaypoint = null;
            return;
        }
        if (!Context.Call(IS_WAYPOINT_ACTIVE).Bool)
        {
            _lastWaypoint = (false, default);
            return;
        }
        var result = Context.Call(GET_WAYPOINT_COORDS);
        if (result.Count < 2 || !Entities.Finite(result.Vector)) return;
        bool placed = _lastWaypoint is { } last && (!last.Active || Vector3.Distance(last.Point, result.Vector) > 1);
        // Keep the pin pending while a teleport runs or the player cannot be moved.
        if (placed && (_menu.Waypoint.Active || !_menu.GameplayReady())) return;
        _lastWaypoint = (true, result.Vector);
        if (placed) _menu.Waypoint.FromMap();
    }

    private bool Current(out NativeHandle target, out Vector3 position)
    {
        target = _menu.Entities.MoveTarget(_menu.Player());
        position = default;
        if (_menu.GameplayReady() && _menu.Entities.Position(target, out position)) return true;
        _menu.Toast("Local player or coordinates unavailable");
        return false;
    }

    private void Warp(Vector3 point, string label, bool ground = true, float? heading = null)
    {
        if (_menu.Waypoint.Active) _menu.Toast("Teleport already in progress");
        else _menu.Waypoint.Start(point, label, ground, heading);
    }

    private void Forward()
    {
        if (!Current(out var target, out var pos)) return;
        var direction = Context.Call(GET_ENTITY_FORWARD_VECTOR, target);
        if (!direction.Ok || direction.Count < 2 || !Entities.Finite(direction.Vector))
        {
            _menu.Toast("Direction unavailable");
            return;
        }
        Warp(pos + new Vector3(direction.Vector.X * _forward, direction.Vector.Y * _forward, .5f), "forward position", false);
    }

    private void Up()
    {
        if (Current(out _, out var pos)) Warp(pos + Vector3.UnitZ * _up, "higher position", false);
    }

    private void NearestRoad()
    {
        if (!Current(out var target, out var pos)) return;
        var point = new NativeOut<Vector3>();
        var heading = new NativeOut<float>();
        if (!Context.Call(PATH_GET_CLOSEST_VEH_NODE_HEADING, pos, point, heading, 1).Bool || !Entities.Finite(point.Value))
        {
            _menu.Toast("No road node found nearby");
            return;
        }
        var node = point.Value;
        bool close = node.Z > -100 && new Vector2(node.X - pos.X, node.Y - pos.Y).Length() < 150;
        Warp(node + Vector3.UnitZ * .75f, "nearest road", !close,
            float.IsFinite(heading.Value) ? heading.Value : _menu.Entities.Heading(target));
    }

    private void RegisterPresets()
    {
        var page = Add("tp_presets", $"LEONIDA LANDMARKS ({Catalogs.TeleportPresets.Count})");
        Section("VICE CITY & CENTRAL LEONIDA", "vice_city");
        Section("VICE KEYS", "vice_keys");
        Section("SOUTH COAST & GRASSRIVERS", "south_coast");
        Section("PORT GELLHORN, NW & MOUNTAINS", "north_nw");
        Section("OFFSHORE & DEEP OCEAN", "offshore");
        Section("VERIFIED SKY OVERLOOKS", "sky");
        page.Section("LOCAL SKY & CARDINAL EXPLORE");
        Hop("Snap Current X/Y to Solid Ground", "GROUND", 0, 0);
        Hop("Explore North (+1000m Y)", "N +1km", 0, 1000);
        Hop("Explore South (-1000m Y)", "S +1km", 0, -1000);
        Hop("Explore East (+1000m X)", "E +1km", 1000, 0);
        Hop("Explore West (-1000m X)", "W +1km", -1000, 0);

        void Section(string title, string key)
        {
            page.Section(title);
            foreach (var item in Catalogs.TeleportPresets.Where(p => p.Section == key))
                page.Action(item.Name, item.Description,
                    () => Warp(new(item.X, item.Y, item.FallbackZ), item.Name, item.NeedGround), badge: item.Tag);
        }

        void Hop(string label, string tag, int x, int y) =>
            page.Action(label, "Stream the destination and check ground and collision.", () =>
            {
                if (Current(out _, out var pos)) Warp(pos + new Vector3(x, y, 0), label);
            }, badge: tag);
    }

    private void RegisterPois()
    {
        int count = Catalogs.WorldPoiCatalog.Count;
        var page = Add("tp_pois", $"WORLD POIS & SHOPS ({count})");
        page.Section("SEARCH ALL LOCATIONS");
        page.Action("Search All World POIs (Press /)", "Filter the entire catalog by name or area.",
            () => _menu.Navigate("tp_poi_all", search: true), badge: count.ToString());
        page.Section("CATEGORIES");
        foreach (var category in Catalogs.WorldPoiCategories)
            page.Submenu(category.Label, category.Description, category.Id);
        // Keep large row lists out of startup and reuse them when search or teleport returns.
        var cache = new Dictionary<string, Row[]>();
        void Build(Page p, string? category)
        {
            if (!cache.TryGetValue(p.Id, out var rows))
            {
                rows = Catalogs.WorldPoiCatalog.Where(e => category == null || e.Category == category).Select(e =>
                {
                    string region = Region(e.X, e.Y);
                    return new Row(e.Name, $"{region} ({e.X:F1}, {e.Y:F1}, {e.Z:F1})  0x{e.LabelHash:X8}",
                        RowKind.Action, () => region, _ => Warp(new(e.X, e.Y, e.Z + .5f), e.Name),
                        Aliases: $"{region} {e.LabelHash:X8}");
                }).ToArray();
                cache.Add(p.Id, rows);
            }
            p.Rows.AddRange(rows);
        }
        Dynamic("tp_poi_all", $"ALL WORLD POIS ({count})  [/ SEARCH]", p => Build(p, null));
        foreach (var category in Catalogs.WorldPoiCategories)
            Dynamic(category.Id, $"{category.Subtitle} ({category.Count})  [/ SEARCH]", p => Build(p, category.Id));
    }

    private static string Region(float x, float y)
    {
        if (!float.IsFinite(x + y) || x is < -10156 or > 4712 || y is < -8574 or > 10742) return "Out of Bounds";
        if ((y <= -4500 && x >= -4500) || (x >= 0 && y is >= -4500 and <= 2500)) return "Vice Beach / Keys";
        if (y < -2200) return "South Coast";
        if (x <= -5600) return "Port Gellhorn";
        return y >= 2400 ? "Leonida Highlands" : "Vice City";
    }
}
