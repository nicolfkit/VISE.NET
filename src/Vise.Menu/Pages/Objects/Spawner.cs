// VISE 2b9fe256 trainer.cpp object spawner and prop_sets_menu.cpp (letilav0, MIT).
using System.Globalization;
using System.Numerics;
using Vise;
using ViseMenu.Data;
using ViseMenu.Framework;
using ViseMenu.Pages.Npcs;
using ViseMenu.Pages.Self;
using ViseMenu.Previews;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Objects;

internal sealed class Spawner : IMenuArea
{
    private const int MaxObjects = PropSets.MaxProps;
    private const float Degrees = MathF.PI / 180;

    private sealed class Prop
    {
        internal required NativeHandle Handle;
        internal required ulong Model;
        internal required string Label;
        internal bool Frozen, Collision = true, Visible = true, Attached, Dynamic, FromSet;
    }

    // A null rotation is a single spawn in front of the player; otherwise a placement of a saved set.
    private sealed record Order(ulong Model, string Label, Vector3 Position, float Heading, bool Ground, bool Frozen,
        bool Dynamic, Vector3? Rotation, bool Collision);

    private sealed class Playback
    {
        internal required PropPlacement[] Props;
        internal required NativeHandle Owner;
        internal int Next, Spawned;
        internal double Delay;
    }

    private readonly List<Prop> _objects = [];
    private Menu _menu = null!;
    private ModelSpawn _spawn = null!;
    private PropSets _sets = null!;
    private Playback? _playback;
    private LoadedModel[]? _live;
    private bool _ground = true, _frozen = true, _dynamic;
    private ViseContext C => _menu.Context;

    public void Register(Menu menu)
    {
        _menu = menu;
        // Creating an object needs a game task, so the spawner is not offered without game calls.
        if (!menu.Calls.Available) return;
        _spawn = new(menu);
        _sets = new(menu.Store);

        Root(menu.Root(60, "obj_spawner", "OBJECT SPAWNER", "Object Spawner", "Spawn props, manage them, and save layouts."));
        menu.Dynamic("obj_catalog", "PROP CATALOG", (p, _) => Catalog(p));
        menu.Dynamic("obj_pictures", "WITH PICTURES", (p, _) => Props(p, null, true));
        menu.Dynamic("obj_all", "ALL PROPS", (p, _) => Props(p, null, false));
        menu.Dynamic("obj_group_*", "PROP CATALOG", (p, suffix) =>
        {
            if (int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out int i) && i < Catalogs.ExtraGroups.Count)
                Props(p, i, false);
        });
        menu.Dynamic("obj_verified", "VERIFIED PROPS CATALOG", (p, _) =>
        {
            foreach (var entry in Catalogs.VerifiedPropCatalog)
            {
                p.Action(entry.DisplayName, $"{entry.Description} [0x{entry.Hash64:X16}]",
                    () => Spawn(entry.Hash64, entry.DisplayName), badge: entry.Category);
                p.Show(Picture.Object(entry.Hash64));
            }
        });
        menu.Dynamic("obj_live", "HUMAN-SCALE WORLD PROPS", (p, _) => Live(p));
        menu.Dynamic("obj_manage", "SPAWNED OBJECTS", (p, _) => Manage(p));
        menu.Dynamic("obj_inspect_*", "OBJECT INSPECTOR", Inspect);
        menu.Dynamic("obj_sets", "SAVED PROP SETS", (p, _) => Sets(p));
        menu.Dynamic("obj_sets/*", "SAVED PROP SET", SetPage);
    }

    private void Root(Page page)
    {
        page.Submenu("Saved Prop Sets", "Save placed props and reload their layout.", "obj_sets");
        page.Submenu($"Prop Catalog ({Catalogs.ExtraProps.Count})",
            "Search by name or browse categories. Some props are large. Pictures appear where available.", "obj_catalog");
        page.Section("WORLD PROPS (HUMAN-SCALE)");
        page.Submenu("Nearby / Live World Props (Human-Scale)",
            "Human-scale chairs, crates, tables, barrels, barriers, cones, lamps and benches.", "obj_live");
        page.Action("Refresh Human-Scale World Props", "Rescan loaded human-scale props.", RefreshLive, badge: "REFRESH");
        page.Section("MANAGE SPAWNED");
        page.Link("Manage Spawned Objects",
            "Bring, teleport, ground, freeze, collision, visibility, nudge, rotate, attach and delete.", "obj_manage",
            () => _objects.Count.ToString(CultureInfo.InvariantCulture));
        page.Action("Delete All Spawned Objects", "Delete every tracked spawned object.", DeleteAll);
        page.Section("SPAWN OPTIONS");
        page.Toggle("Place On Ground", "Snap newly spawned props onto the ground.", () => _ground,
            v => Option(ref _ground, v, "Place On Ground"));
        page.Toggle("Spawn Frozen", "Freeze newly spawned props in place for precise placement.", () => _frozen,
            v => Option(ref _frozen, v, "Spawn Frozen"));
        page.Toggle("Dynamic Physics", "Spawn objects with dynamic physics instead of static props.", () => _dynamic,
            v => Option(ref _dynamic, v, "Dynamic Physics"));
        page.Section("CUSTOM PROP");
        page.Text("Custom Prop (Name / 0xHash)", "Enter a prop model name or 64-bit 0xHash, then press Enter to spawn it.",
            () => "", raw =>
            {
                if (PedCatalogPages.TryParseModel(raw, out ulong hash, out string label)) Spawn(hash, label);
                else _menu.Toast("Enter a valid prop name or 0x... hash64");
            });
    }

    private void Option(ref bool field, bool value, string name)
    {
        field = value;
        _menu.Toast($"Object Spawn: {name} {(value ? "ON" : "OFF")}");
    }

    private void Catalog(Page page)
    {
        page.Submenu($"With Pictures ({Catalogs.ExtraPictured.Count})", "Only props with artwork in the game.", "obj_pictures");
        page.Submenu("Search All Props", "Use / to filter by name, model, or category.", "obj_all");
        for (int i = 0; i < Catalogs.ExtraGroups.Count; i++)
            page.Submenu(Catalogs.ExtraGroups[i].Name, $"Browse this prop category ({Catalogs.ExtraGroups[i].Count}).",
                "obj_group_" + i);
    }

    private void Props(Page page, int? only, bool pictured)
    {
        var groups = Catalogs.ExtraGroups;
        var wanted = pictured ? Catalogs.ExtraPictured.ToHashSet() : null;
        for (int g = 0; g < groups.Count; g++)
        {
            if (only is { } selected && g != selected) continue;
            for (int i = groups[g].First; i < groups[g].First + groups[g].Count; i++)
            {
                if (wanted?.Contains(i) == false) continue;
                var prop = Catalogs.ExtraProps[i];
                page.Action(prop.Title, $"{groups[g].Name} | {prop.Model} | Enter to spawn.",
                    () => Spawn(prop.Hash, prop.Model), aliases: $"{prop.Model} {groups[g].Name}");
                page.Show(Picture.Object(prop.Hash));
            }
        }
    }

    private void RefreshLive()
    {
        _live = _menu.Calls.LoadedModels(EntityKind.Object) ?? [];
        _menu.Toast($"Loaded {_live.Length} human-scale world prop(s)");
    }

    private void Live(Page page)
    {
        if (_live is not { Length: > 0 }) _live = _menu.Calls.LoadedModels(EntityKind.Object) ?? [];
        page.Action("Refresh Human-Scale World Props", "Scan loaded human-scale props.", RefreshLive, badge: "REFRESH");
        page.Action("Filter World Props (/ or Ctrl+F)", "Search by name, size or hash.", _menu.Search);
        if (_live.Length == 0)
            page.Action("No live human-scale props scanned yet (Select Refresh)", "Scan the loaded props.", RefreshLive);
        foreach (var model in _live)
        {
            page.Action(model.Label, $"Enter: Spawn right in front of you [0x{model.Hash:X16}].",
                () => Spawn(model.Hash, model.Label),
                badge: model.Known ? "KNOWN" : model.Label.StartsWith("World Prop", StringComparison.Ordinal) ? "WORLD" : "PROP");
            page.Show(Picture.Object(model.Hash));
        }
    }

    private void Prune() => _objects.RemoveAll(o => !_menu.Exists(o.Handle));

    private void Spawn(ulong model, string label)
    {
        if (_spawn.Busy || _playback != null) { _menu.Toast("Object spawn already in progress"); return; }
        if (!_menu.Ahead(3.5f, out var position, out float heading)) { _menu.Toast("Local player not ready"); return; }
        _menu.Toast($"Loading prop {label}...");
        Start(new(model, label, position with { Z = position.Z + .5f }, heading, _ground, _frozen, _dynamic, null, true));
    }

    private void Start(Order order)
    {
        C.Call(REQUEST_COLLISION_AT_COORD, order.Position);
        _spawn.Start(order.Model,
            () => new(EntityKind.Object, order.Model, order.Position, order.Heading, Dynamic: false),
            handle => Created(order, handle),
            state =>
            {
                string message = ModelSpawn.Failure(_menu, "Prop", order.Label, state);
                if (order.Rotation == null) _menu.Toast(message);
                else
                {
                    C.Log(message, LogLevel.Warn);
                    Next(false);
                }
            });
    }

    private void Created(Order order, NativeHandle handle)
    {
        C.Call(SET_ENTITY_AS_MISSION_ENTITY, handle, true, true);
        if (order.Rotation is { } rotation) C.Call(SET_ENTITY_ROTATION, handle, rotation, 2, true);
        else C.Call(SET_ENTITY_HEADING, handle, order.Heading);
        if (order.Ground) C.Call(PLACE_OBJECT_ON_GROUND_PROPERLY, handle, false, false);
        if (order.Dynamic) C.Call(FREEZE_ENTITY_POSITION, handle, false);
        else if (order.Frozen) C.Call(FREEZE_ENTITY_POSITION, handle, true);
        C.Call(SET_ENTITY_COLLISION, handle, order.Collision, true, false);
        Prune();
        while (_objects.Count >= MaxObjects)
        {
            Delete(_objects[0]);
            _objects.RemoveAt(0);
        }
        _objects.Add(new()
        {
            Handle = handle, Model = order.Model, Label = order.Label, Frozen = order.Frozen, Collision = order.Collision,
            Dynamic = order.Dynamic, FromSet = order.Rotation != null
        });
        if (order.Rotation == null) _menu.Toast("Spawned prop: " + order.Label);
        else Next(true);
        _menu.Refresh();
    }

    private void Next(bool spawned)
    {
        if (_playback == null) return;
        if (spawned) _playback.Spawned++;
        _playback.Delay = .15;
    }

    public void Tick(double seconds)
    {
        if (_spawn == null) return;
        if (_playback is { } playback && playback.Owner != _menu.Player()) ClearPlayback();
        _spawn.Tick(seconds);
        if (_playback is not { } set || _spawn.Busy) return;
        if (set.Next == set.Props.Length)
        {
            _playback = null;
            _menu.Toast($"Placed {set.Spawned} / {set.Props.Length} props");
            return;
        }
        if ((set.Delay -= seconds) > 0) return;
        var prop = set.Props[set.Next++];
        Start(new(prop.Model, prop.Name, prop.Position, 0, false, prop.Frozen, prop.Dynamic, prop.Rotation, prop.Collision));
    }

    private void ClearPlayback()
    {
        if (_playback == null) return;
        _playback = null;
        // A submitted task is retired by the framework, which deletes what it still creates.
        _spawn.Cancel();
    }

    private void Delete(Prop prop)
    {
        if (!_menu.Exists(prop.Handle)) return;
        if (prop.Attached) C.Call(DETACH_ENTITY, prop.Handle, true, true);
        _menu.Delete(prop.Handle);
    }

    private void DeleteAll()
    {
        int count = _objects.Count;
        foreach (var prop in _objects) Delete(prop);
        _objects.Clear();
        _menu.Toast(count > 0 ? $"Deleted {count} spawned object(s)" : "No spawned objects to delete");
    }

    private void Manage(Page page)
    {
        Prune();
        if (_objects.Count == 0)
        {
            page.Action("No spawned objects tracked", "Spawn a prop from Object Spawner first, then manage it here.", () => { });
            return;
        }
        for (int i = 0; i < _objects.Count; i++)
        {
            var prop = _objects[i];
            string status = string.Join(' ', new[] { prop.Attached ? "ATT" : "", prop.Frozen ? "FRZ" : "",
                prop.Visible ? "" : "HID", prop.Collision ? "" : "NOCOL" }.Where(s => s.Length > 0));
            page.Submenu($"#{i + 1} {prop.Label}",
                $"Open Object Inspector for {prop.Label} (0x{prop.Model:X16}). {status}".TrimEnd(), "obj_inspect_" + i);
            page.Show(Picture.Object(prop.Model));
        }
        page.Section("BULK CLEANUP");
        page.Action("Delete All Spawned Objects", $"Remove all {_objects.Count} tracked spawned objects.", DeleteAll, badge: "CLEAR");
    }

    private void Inspect(Page page, string suffix)
    {
        Prune();
        if (!int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index >= _objects.Count)
        {
            page.Action("Object no longer exists (Press Back)", "This spawned object was deleted or despawned.", () => { });
            return;
        }
        var prop = _objects[index];
        void Live(Action action)
        {
            if (_objects.Contains(prop) && _menu.Exists(prop.Handle)) action();
            else _menu.Toast("Object no longer exists");
        }

        page.Status(() => $"INSPECT #{index + 1} {prop.Label}");
        page.Section("POSITION & TELEPORT");
        page.Action("Bring To Me", "Move this object in front of the player.", () => Live(() => Bring(prop)), badge: "BRING");
        page.Action("Teleport To Object", "Teleport the player beside this object.", () => Live(() =>
        {
            if (!_menu.Entities.Position(prop.Handle, out var at)) return;
            var player = _menu.Player();
            _menu.Waypoint.Start(at + new Vector3(0, 0, 1.5f), prop.Label, ground: false,
                heading: player.IsValid ? _menu.Entities.Heading(player) : 0);
        }), badge: "WARP");
        page.Action("Place On Ground", "Snap this object onto the ground below it.", () => Live(() =>
        {
            bool ok = C.Call(PLACE_OBJECT_ON_GROUND_PROPERLY, prop.Handle, true, false).Bool;
            _menu.Toast(ok ? $"Placed {prop.Label} on ground" : "Ground snap failed for " + prop.Label);
        }), badge: "SNAP");
        page.Section("PROPERTIES");
        page.Toggle("Freeze Position", "Freeze or unfreeze this object.", () => prop.Frozen, on => Live(() =>
        {
            prop.Frozen = on;
            C.Call(FREEZE_ENTITY_POSITION, prop.Handle, on);
        }));
        page.Toggle("Collision", "Enable or disable collision.", () => prop.Collision, on => Live(() =>
        {
            prop.Collision = on;
            C.Call(SET_ENTITY_COLLISION, prop.Handle, on, true, false);
        }));
        page.Toggle("Visible", "Show or hide this object.", () => prop.Visible, on => Live(() =>
        {
            prop.Visible = on;
            _menu.Calls.SetVisible(prop.Handle, on);
        }));
        page.Toggle("Attach To Player", "Attach or detach this object from the player ped.", () => prop.Attached,
            on => Live(() => { if (on) Attach(prop); else Detach(prop); }));
        page.Section("NUDGE (+/-0.5M)");
        foreach (var (axis, unit) in new[] { ("X", Vector3.UnitX), ("Y", Vector3.UnitY), ("Z", Vector3.UnitZ) })
            foreach (float step in new[] { .5f, -.5f })
            {
                string sign = step > 0 ? "+" : "-";
                page.Action($"Nudge {axis} ({sign}0.5m)", $"Move the object {sign}0.5m along world {axis}.", () => Live(() =>
                {
                    if (_menu.Entities.Position(prop.Handle, out var at))
                        C.Call(SET_ENTITY_COORDS_NO_OFFSET, prop.Handle, at + unit * step, false, false, false, 0f);
                }), badge: $"{sign}0.5 {axis}");
            }
        page.Section("ROTATE (+/-15 DEG)");
        foreach (var (name, unit, tag) in new[] { ("Yaw", Vector3.UnitZ, "Y"), ("Pitch", Vector3.UnitX, "P") })
            foreach (int degrees in new[] { 15, -15 })
            {
                string sign = degrees > 0 ? "+" : "-";
                page.Action($"Rotate {name} ({sign}15 deg)", $"Rotate the object {sign}15 degrees in {name.ToLowerInvariant()}.",
                    () => Live(() =>
                    {
                        var rotation = C.Call(GET_ENTITY_ROTATION, prop.Handle, 2).Vector;
                        if (!Entities.Finite(rotation)) rotation = default;
                        C.Call(SET_ENTITY_ROTATION, prop.Handle, rotation + unit * (degrees * Degrees), 2, true);
                    }), badge: $"{sign}15{tag}");
            }
        page.Section("REMOVE");
        page.Action("Delete Object", "Delete this object and stop tracking it.", () => Live(() =>
        {
            _objects.Remove(prop);
            Delete(prop);
            _menu.Toast("Deleted " + prop.Label);
        }), badge: "DELETE");
    }

    private void Bring(Prop prop)
    {
        if (!_menu.Ahead(3, out var at, out _)) return;
        if (prop.Attached) Detach(prop);
        C.Call(SET_ENTITY_COORDS_NO_OFFSET, prop.Handle, at with { Z = at.Z + .5f }, false, false, false, 0f);
        _menu.Toast($"Brought {prop.Label} to you");
    }

    private void Attach(Prop prop)
    {
        var player = _menu.Player();
        if (!player.IsValid) return;
        if (prop.Frozen)
        {
            C.Call(FREEZE_ENTITY_POSITION, prop.Handle, false);
            prop.Frozen = false;
        }
        C.Call(ATTACH_ENTITY_TO_ENTITY, prop.Handle, player, 0, new Vector3(0, .85f, .25f), Vector3.Zero,
            false, false, false, false, 2);
        prop.Attached = true;
        _menu.Toast($"Attached {prop.Label} to player");
    }

    private void Detach(Prop prop)
    {
        C.Call(DETACH_ENTITY, prop.Handle, true, prop.Collision);
        prop.Attached = false;
        _menu.Toast("Detached " + prop.Label);
    }

    private void Save(string name)
    {
        Prune();
        var player = _menu.Player();
        if (_objects.Count == 0 || _spawn.Busy || _playback != null || !_menu.Entities.Position(player, out var anchor))
        {
            _menu.Toast("Wait for spawning to finish and place at least one prop");
            return;
        }
        var props = _objects.Select(o =>
        {
            var known = Catalogs.VerifiedPropCatalog.FirstOrDefault(e => e.Hash64 == o.Model).InternalName;
            string model = known ?? (o.Label.Length <= 128 && TextureStore.Name64(o.Label) == o.Model ? o.Label : $"0x{o.Model:X16}");
            _menu.Entities.Position(o.Handle, out var position);
            return new PropPlacement(o.Model, model, position, C.Call(GET_ENTITY_ROTATION, o.Handle, 2).Vector, o.Frozen,
                o.Dynamic, o.Collision);
        }).ToArray();
        _menu.Toast(_sets.Put(new(name, anchor, _menu.Entities.Heading(player), props))
            ? "Saved prop set: " + name : "Could not save prop set. Check the name, space, and save file.");
    }

    private void Load(string name, bool relative)
    {
        if (_spawn.Busy || _playback != null) { _menu.Toast("Object spawn already in progress"); return; }
        var player = _menu.Player();
        if (_sets.Find(name) is not { } set || !_menu.Entities.Position(player, out var anchor))
        {
            _menu.Toast("Prop set or local player unavailable");
            return;
        }
        Prune();
        if (set.Props.Length > MaxObjects - _objects.Count)
        {
            _menu.Toast("Too many props are placed. Free up space before loading this set.");
            return;
        }
        var props = set.Props;
        if (relative)
        {
            float heading = _menu.Entities.Heading(player);
            if (!float.IsFinite(heading)) { _menu.Toast("Could not read the player's position and heading"); return; }
            props = props.Select(p => PropSets.Relative(p, set, anchor, heading)).ToArray();
        }
        foreach (var prop in props)
            if (!PropSets.ValidPosition(prop.Position) || !Entities.Finite(prop.Rotation) ||
                !C.Call(IS_MODEL_VALID, prop.Model).Bool || C.Call(IS_MODEL_A_VEHICLE, prop.Model).Bool ||
                C.Call(IS_MODEL_A_PED, prop.Model).Bool)
            {
                _menu.Toast("Invalid prop in set: " + prop.Name);
                return;
            }
        _playback = new() { Props = props, Owner = player };
        _menu.Toast("Loading prop set: " + set.Name);
    }

    private void ClearLoaded()
    {
        ClearPlayback();
        _objects.RemoveAll(o =>
        {
            if (!o.FromSet) return false;
            Delete(o);
            return true;
        });
        _menu.Toast("Cleared loaded props");
    }

    private void Sets(Page page)
    {
        page.Text("Save Current Placed Props", "Save all tracked props at their current positions.", () => "", Save);
        page.Action("Clear Loaded Props", "Remove objects spawned by a saved set.", ClearLoaded);
        foreach (var set in _sets.All)
            page.Submenu(set.Name, $"{set.Props.Length} props", "obj_sets/" + set.Name);
    }

    private void SetPage(Page page, string name)
    {
        if (_sets.Find(name) == null) return;
        page.Status(() => name);
        page.Action("Load / Spawn Set at Original World Coords", "Restore the original placement.", () => Load(name, false));
        page.Action("Spawn Relative to Player", "Move and rotate the layout from your saved position to your current position.",
            () => Load(name, true));
        page.Action("Delete Set", "Remove the saved layout from disk.",
            () => _menu.Toast(_sets.Erase(name) ? "Deleted prop set: " + name : "Could not delete prop set"));
    }

    public void Restore()
    {
        _playback = null;
        _spawn?.Cancel();
        if (C.CanInvokeNatives)
            foreach (var prop in _objects) Delete(prop);
        _objects.Clear();
    }
}
