using Vise;
using ViseMenu.Data;
using ViseMenu.Framework;
using ViseMenu.Previews;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Vehicle;

// The spawner, its catalogs, favorites, recent spawns, presets and options.
internal sealed partial class VehicleArea
{
    private const string FavoriteGroup = "vehicle";

    private static readonly string[] Letters =
        ["All", .. Enumerable.Range('A', 26).Select(c => ((char)c).ToString()), "0-9"];
    private static readonly string[] Makes =
    [
        "All Makes", "Bravado", "Vapid", "Declasse", "Grotti", "Pegassi", "Pfister", "Karin", "HVY", "Hauners",
        "Bottcher", "Maibatsu", "Buckingham", "Whiffler", "Albany", "Benefactor", "Brute", "Calder", "Dinka",
        "Interstate", "Nagasaki", "Rugger", "Ubermacht", "Western"
    ];
    private static readonly string[] Domains =
    [
        "All Types", "Favorites Only", "Street & Sport", "Off-Road & SUV", "Air (Planes & Helis)", "Water (Boats)",
        "Utility & Trains", "Emergency & Military"
    ];
    private static readonly string[][] DomainCategories =
    [
        [], [],
        ["super", "sports", "sports_classics", "muscle", "coupes_sedans", "coupes", "sedans", "compacts",
            "motorcycles", "bicycles"],
        ["offroad", "suvs", "pickups", "vans"], ["planes", "helicopters"], ["boats"],
        ["utility", "commercial", "industrial", "service", "trailers", "trains", "variants"],
        ["emergency", "military"]
    ];

    private int _letter, _make, _domain;
    private VehiclePreset[]? _scan;
    private string _scanModel = "", _scanDisplay = "";
    private bool _unlistedOnly = true;

    private void RegisterSpawner()
    {
        _spawn = new(_menu.Store);
        Areas.AddOrUpdate(_menu, this);
        if (!_menu.Calls.Available) return;
        _menu.Dynamic("veh_spawner", "VEHICLE SPAWNER", (page, _) => BuildSpawner(page));
        _menu.Dynamic("veh_favorites", "FAVORITE VEHICLES", (page, _) => BuildFavorites(page));
        _menu.Dynamic("veh_recent", "RECENTLY SPAWNED", (page, _) => BuildRecent(page));
        _menu.Dynamic("veh_search", "QUICK SEARCH & FILTER", (page, _) => BuildSearch(page));
        _menu.Dynamic("veh_versions", "FACTORY VERSIONS", (page, _) => BuildVersions(page));
        _menu.Dynamic("veh_versions_*", "FACTORY VERSIONS", BuildModelVersions);
        _menu.Dynamic("veh_standout_variants", "STANDOUT & NAMED VARIANTS", (page, _) => BuildStandout(page));
        _menu.Dynamic("veh_live_presets", "LIVE PRESET CATALOG (RUNTIME)", (page, _) => BuildLivePresets(page));
        _menu.Dynamic("veh_presets", "CUSTOM VEHICLE PRESETS", (page, _) => BuildPresets(page));
        _menu.Dynamic("veh_spawn_opts", "SPAWN OPTIONS", (page, _) => BuildSpawnOptions(page));
        foreach (var category in Catalogs.VehicleCategories)
            _menu.Dynamic(category.Id, category.Label.ToUpperInvariant(), (page, _) => BuildCategory(page, category));
    }

    private IReadOnlyList<string> Favorites => _menu.Favorites.Items(FavoriteGroup);

    // A favorite is a model, or "model:0xPRESET" for one factory version of it.
    private static string FavoriteKey(string model, uint preset) => preset == 0 ? model : $"{model}:0x{preset:X8}";

    private static (string Model, uint Preset) Parts(string key)
    {
        int colon = key.IndexOf(':');
        return colon > 0 && VehicleModels.ParsePreset(key[(colon + 1)..], out uint preset)
            ? (key[..colon], preset) : (key, 0);
    }

    private static string DisplayName(string key)
    {
        var (model, preset) = Parts(key);
        return preset != 0 && VehicleModels.Preset(preset) is { } known && known.Model == model ? known.Label
            : VehicleModels.FindName(model)?.Display ?? model;
    }

    private void Star(string key)
    {
        var favorite = new Favorite(FavoriteGroup, key);
        if (!_menu.Favorites.Toggle(favorite)) _menu.Toast("Could not save favorites");
        else _menu.Toast((_menu.Favorites.Contains(favorite) ? "Starred " : "Unstarred ") + DisplayName(key));
    }

    private void SpawnRow(Page page, string model, string display, uint preset = 0, string help = "", string? badge = null)
    {
        if (!VehicleModels.ParseSpawn(model, out ulong hash, out _, out _)) return;
        string key = FavoriteKey(model, preset);
        if (help.Length == 0)
            help = (preset != 0 ? $"{key} | Spawn '{model}' with its preset."
                : $"Spawn '{model}'.") + " Left/Right, F7, or Gamepad X stars/unstars.";
        page.Action(display, help, () => SpawnByName(model, display, factory: preset), badge: badge ?? model,
            secondary: () => Star(key), favorite: new Favorite(FavoriteGroup, key));
        page.Show(Picture.Vehicle(hash, preset != 0));
    }

    private void FavoriteRow(Page page, string key)
    {
        var (model, preset) = Parts(key);
        SpawnRow(page, model, DisplayName(key), preset);
    }

    // A model with factory versions opens its picker: stock, or one of the presets.
    private void ModelRow(Page page, string model, string display)
    {
        int count = Catalogs.FactoryModels.FirstOrDefault(m => m.Model == model).Count;
        if (count == 0)
        {
            SpawnRow(page, model, display);
            return;
        }
        page.Rows.Add(new(display, model + " | Choose stock or factory preset. Left/Right, F7, or Gamepad X stars/unstars.",
            RowKind.Submenu, () => count.ToString(), Target: "veh_versions_" + model,
            Secondary: () => Star(model), Favorite: new Favorite(FavoriteGroup, model)));
        page.Show(Picture.Vehicle(VehicleModels.Hash(model)));
    }

    private static bool CrossCategory(VehicleVariant variant) =>
        VehicleModels.FindName(variant.Model)?.Category != variant.Category;

    private void BuildSpawner(Page page)
    {
        var favorites = Favorites;
        if (favorites.Count > 0)
        {
            page.Section($"FAVORITES ({favorites.Count})");
            foreach (var key in favorites.Take(5)) FavoriteRow(page, key);
            page.Submenu($"Manage Favorites ({favorites.Count})", "Every starred vehicle.", "veh_favorites");
        }
        else page.Submenu("Favorite Vehicles (0)", "Star vehicles to pin them here.", "veh_favorites");
        page.Submenu($"Recently Spawned Vehicles ({_spawn.Recent.Count})", "The last vehicles you spawned.", "veh_recent");
        page.Submenu("Quick Search & Filter", "Filter the catalog by first letter, make and type.", "veh_search");
        page.Submenu($"Factory Versions ({Catalogs.FactoryVersions.Count})",
            "Factory presets grouped by model.", "veh_versions");
        page.Submenu($"Standout & Named Variants ({Catalogs.VehicleVariants.Count})",
            "Named story and standout builds.", "veh_standout_variants");
        page.Submenu("Live Preset Catalog (Runtime)", "Discover the presets the running game knows.",
            "veh_live_presets");
        page.Text("Spawn by Name / 0xHash",
            "Enter a vehicle model name or 0x... hash64 (optional :0xPresetHash).", () => "",
            text => SpawnByName(text, ""));
        page.Submenu($"Custom Vehicle Presets ({_spawn.Presets.Count})", "Your saved and the featured presets.",
            "veh_presets");
        page.Section($"VEHICLE CLASSES ({Catalogs.VehicleCategories.Count})");
        foreach (var category in Catalogs.VehicleCategories)
        {
            int count = category.Count +
                Catalogs.VehicleVariants.Count(v => v.Category == category.Id && CrossCategory(v));
            page.Submenu($"{category.Label} ({count})", category.Description, category.Id);
        }
    }

    private void BuildCategory(Page page, VehicleCategoryInfo category)
    {
        foreach (var entry in Catalogs.VehicleCatalog)
            if (entry.Category == category.Id) ModelRow(page, entry.Model, entry.Display);
        foreach (var variant in Catalogs.VehicleVariants)
            // A variant of a model listed here is in that model's picker.
            if (variant.Category == category.Id && CrossCategory(variant))
                SpawnRow(page, variant.Model, variant.Display, variant.PresetHash);
    }

    private void BuildFavorites(Page page)
    {
        page.Action("Star / Unstar Current Vehicle", "Toggles the vehicle you are in, or the last one spawned.", () =>
        {
            if (CurrentModel() is { } model) Star(model);
            else _menu.Toast("Enter or spawn a catalog vehicle first");
        });
        page.Section($"STARRED VEHICLES ({Favorites.Count})");
        foreach (var key in Favorites) FavoriteRow(page, key);
        page.Section("MANAGE");
        page.Action("Clear All Favorites", "Removes every starred vehicle.", () =>
        {
            _menu.Toast(_menu.Favorites.Clear(FavoriteGroup) ? "Cleared all favorite vehicles" : "Could not save favorites");
        }, confirm: true);
    }

    // The catalog name of the current vehicle, else the last one spawned.
    private string? CurrentModel()
    {
        var vehicle = Current();
        if (vehicle.IsValid && VehicleModels.Find(Context.Call(GET_ENTITY_MODEL, vehicle).Low) is { } entry)
            return entry.Model;
        return _lastSpawnedModel.Length > 0 ? _lastSpawnedModel : null;
    }

    private void BuildRecent(Page page)
    {
        if (_spawn.Recent.Count == 0)
        {
            page.Section("NO RECENT SPAWNS YET");
            page.Submenu("Open Vehicle Spawner", "Spawn something first.", "veh_spawner");
            return;
        }
        page.Section($"LAST {_spawn.Recent.Count} SPAWNED VEHICLES");
        foreach (var recent in _spawn.Recent) SpawnRow(page, recent.Model, recent.Display, recent.Factory);
        page.Action("Clear Recent Spawn History", "Forgets the recent spawns.", () =>
        {
            _spawn.Recent.Clear();
            _spawn.Save();
            _menu.Toast("Cleared recent spawn history");
        });
    }

    private bool Matches(VehicleEntry entry)
    {
        bool First(char c) => _letter == 27 ? char.IsAsciiDigit(c) : char.ToUpperInvariant(c) == Letters[_letter][0];
        bool Starts(string text) => text.FirstOrDefault(char.IsAsciiLetterOrDigit) is var c && c != 0 && First(c);
        if (_letter != 0 && !Starts(entry.Model) && !Starts(entry.Display) &&
            !entry.Display.Split([' ', '-', '\'', '(', ')'], StringSplitOptions.RemoveEmptyEntries).Any(Starts))
            return false;
        if (_make != 0 && !entry.Display.Contains(Makes[_make], StringComparison.OrdinalIgnoreCase) &&
            !entry.Model.Contains(Makes[_make], StringComparison.OrdinalIgnoreCase))
            return false;
        return _domain switch
        {
            0 => true,
            1 => Favorites.Any(key => Parts(key).Model == entry.Model),
            _ => DomainCategories[_domain].Contains(entry.Category.Replace("veh_cat_", "", StringComparison.Ordinal))
        };
    }

    private void BuildSearch(Page page)
    {
        page.Choice("First Letter", "Filter by the first letter of a word in the name.", Letters,
            () => _letter, v => _letter = v);
        page.Choice("Make", "Filter by manufacturer.", Makes, () => _make, v => _make = v);
        page.Choice("Type", "Filter by vehicle type.", Domains, () => _domain, v => _domain = v);
        if ((_letter | _make | _domain) != 0)
            page.Action("Reset All Filters", "Shows the whole catalog again.", () => _letter = _make = _domain = 0);
        var matches = Catalogs.VehicleCatalog.Where(Matches).ToList();
        var variants = Catalogs.VehicleVariants.Where(v =>
            Matches(new(v.Model, v.Display, v.Category, 0, false))).ToList();
        page.Section($"MATCHES ({matches.Count + variants.Count})");
        foreach (var entry in matches) ModelRow(page, entry.Model, entry.Display);
        foreach (var variant in variants) SpawnRow(page, variant.Model, variant.Display, variant.PresetHash);
    }

    private void BuildVersions(Page page)
    {
        page.Action("Find Vehicle", "Search the models that have factory versions.", _menu.Search);
        foreach (var model in Catalogs.FactoryModels)
        {
            page.Submenu($"{model.Display} ({model.Count})", "Factory presets of " + model.Model + ".",
                "veh_versions_" + model.Model);
            page.Show(Picture.Vehicle(VehicleModels.Hash(model.Model)));
        }
    }

    private void BuildModelVersions(Page page, string name)
    {
        foreach (var model in Catalogs.FactoryModels)
        {
            if (model.Model != name) continue;
            page.Action("Filter Versions", "Search this model's factory versions.", _menu.Search);
            SpawnRow(page, model.Model, model.Display, badge: "STOCK");
            page.Section($"VERSIONS ({model.Count})");
            for (int i = model.First; i < model.First + model.Count; i++)
            {
                var version = Catalogs.FactoryVersions[i];
                SpawnRow(page, model.Model, version.Display, version.Preset,
                    "Spawn this factory preset. The picture shows the base model.");
            }
        }
    }

    private void BuildStandout(Page page)
    {
        foreach (var variant in Catalogs.VehicleVariants)
            SpawnRow(page, variant.Model, variant.Display, variant.PresetHash);
    }

    private void ApplyPresetToCurrent(uint preset, string tag)
    {
        var vehicle = Current();
        if (!vehicle.IsValid) _menu.Toast("Sit in a vehicle first");
        else _menu.Toast(ApplyKit(vehicle, preset) ? "Applied preset: " + tag : "Preset rejected on this vehicle: " + tag);
    }

    private void Scan(NativeHandle? vehicle)
    {
        var found = _menu.Calls.VehiclePresets(vehicle);
        if (found == null)
        {
            _menu.Toast("Runtime preset discovery is unavailable");
            return;
        }
        (_scan, _scanModel, _scanDisplay) = (found, "", "");
        int unlisted = found.Count(p => VehicleModels.Preset(p.Preset) == null);
        if (vehicle is { } current)
        {
            ulong hash = Context.Call(GET_ENTITY_MODEL, current).Low;
            var entry = VehicleModels.Find(hash);
            _scanModel = entry?.Model ?? $"0x{hash:X16}";
            _scanDisplay = entry?.Display ?? _scanModel;
            _menu.Toast(found.Length == 0 ? "No runtime presets returned for " + _scanDisplay
                : $"Found {found.Length} preset(s) for {_scanDisplay} ({unlisted} unlisted / standout)");
        }
        else _menu.Toast(found.Length == 0 ? "No runtime vehicle presets found (game catalog not loaded yet)"
            : $"Found {found.Length} live preset(s) ({unlisted} unlisted / standout)");
    }

    private void BuildLivePresets(Page page)
    {
        page.Action("Filter Runtime Presets", "Search discovered preset hashes.", _menu.Search);
        page.Text("Apply Preset by 0xHash (Current Vehicle)", "Enter any 32-bit 0xPresetHash.", () => "0xPRESET", raw =>
        {
            if (VehicleModels.ParsePreset(raw, out uint preset)) ApplyPresetToCurrent(preset, $"0x{preset:X8}");
            else _menu.Toast("Enter a 32-bit 0xPresetHash (e.g. 0x1AF8E89A)");
        });
        page.Action("Scan Current Vehicle Presets", "Lists every preset valid for your current vehicle.", () =>
        {
            var vehicle = Current();
            if (vehicle.IsValid) Scan(vehicle);
            else _menu.Toast("Sit in a vehicle first");
        });
        page.Action("Scan Live Vehicle Preset Catalog", "Walks the game's preset catalog, including story variants.",
            () => Scan(null));
        page.Toggle("Unlisted / Standout Presets Only",
            "Show only presets absent from Factory Versions and Named Variants.", () => _unlistedOnly,
            v => _unlistedOnly = v);
        if (_scan == null)
        {
            page.Section("NOT SCANNED YET");
            page.Action("Press a Scan action above to inspect runtime presets", "Nothing has been read yet.",
                () => { }, badge: "IDLE");
            return;
        }
        var shown = _scan.Where(p => !_unlistedOnly || VehicleModels.Preset(p.Preset) == null).ToList();
        string count = $"({shown.Count} / {_scan.Length})";
        page.Section(_scanModel.Length > 0
            ? $"{(_unlistedOnly ? "UNLISTED" : "PRESETS")} FOR {_scanDisplay} {count}"
            : $"{(_unlistedOnly ? "UNLISTED RUNTIME PRESETS" : "ALL LIVE PRESETS")} {count}");
        if (shown.Count == 0)
            page.Status(() => "No matching presets");
        foreach (var entry in shown)
        {
            string code = $"0x{entry.Preset:X8}";
            var known = VehicleModels.Preset(entry.Preset);
            string label = known?.Label ?? "Runtime Preset " + code;
            page.Action(label, code + " | Apply to your current vehicle.",
                () => ApplyPresetToCurrent(entry.Preset, label),
                badge: known?.Model ?? (_scanModel.Length > 0 ? _scanModel : "UNLISTED"));
        }
    }

    private static readonly CustomPreset[] Featured =
    [
        new("Tempesta Track Spec", "tempesta", "Pegassi Tempesta", false, true, true, 1.5f, 3, true),
        new("APC Armored Spec", "apc", "Hauners APC", true, true, false, 1.25f, 2, true),
        new("Lazer Air Superiority", "lazer", "Hauners P-996 LAZER", true, true, false, 1.5f, 0, true)
    ];

    private void SavePreset()
    {
        var vehicle = Current();
        if (!vehicle.IsValid)
        {
            _menu.Toast("Not in a vehicle");
            return;
        }
        if (VehicleModels.Find(Context.Call(GET_ENTITY_MODEL, vehicle).Low) is not { } entry)
        {
            _menu.Toast("Current vehicle is not in the catalog");
            return;
        }
        var preset = new CustomPreset($"Preset #{_spawn.Presets.Count + 1} ({entry.Display})", entry.Model, entry.Display,
            _toggles.God || _spawn.God, _toggles.Bulletproof || _spawn.God, _toggles.Nitrous, _topSpeed,
            _headlights == 2 && _fullbeam ? 3 : _headlights, true);
        _menu.Toast(_spawn.Put(preset) ? "Saved preset: " + preset.Name : "Could not save preset");
    }

    private void BuildPresets(Page page)
    {
        page.Action("Save Current Vehicle as Preset", "Stores the model with your current vehicle toggles.", SavePreset,
            badge: "SAVE");
        void Row(CustomPreset preset, string help)
        {
            page.Action(preset.Name, help + preset.Describe(),
                () => SpawnByName(preset.Model, preset.Display, preset));
            page.Show(Picture.Vehicle(VehicleModels.Hash(preset.Model)));
        }
        page.Section($"CUSTOM PRESETS ({_spawn.Presets.Count})");
        foreach (var preset in _spawn.Presets) Row(preset, "Spawn preset: ");
        if (_spawn.Presets.Count > 0)
            page.Action("Delete Last Custom Preset", "Removes the newest custom preset.", () =>
            {
                if (_spawn.Presets.Count == 0) return;
                string name = _spawn.Presets[^1].Name;
                _spawn.Presets.RemoveAt(_spawn.Presets.Count - 1);
                _spawn.Save();
                _menu.Toast("Deleted " + name);
            }, confirm: true);
        page.Section("FEATURED PRESETS");
        foreach (var preset in Featured) Row(preset, "Spawn verified preset: ");
    }

    private void Option(Page page, string label, string help, Func<bool> get, Action<bool> set) =>
        page.Toggle(label, help, get, v =>
        {
            set(v);
            _spawn.Save();
        });

    private void TagOption(Page page) => Option(page, "Tag Spawned Vehicles on Minimap",
        "Adds a minimap blip to each vehicle you spawn. Turning it off removes them.", () => _spawn.Tag, v =>
        {
            _spawn.Tag = v;
            if (!v) ClearSpawnBlips();
            else if (_menu.Exists(_lastSpawned)) TagVehicle(_lastSpawned);
        });

    private void BuildSpawnOptions(Page page)
    {
        Option(page, "Auto-Warp Into Spawned Vehicle", "Puts you in the driver seat of a new spawn.",
            () => _spawn.Inside, v => _spawn.Inside = v);
        Option(page, "Spawn Upgraded / Pit-Stopped", "Repairs, washes and refuels a new spawn and protects its tyres.",
            () => _spawn.Upgraded, v => _spawn.Upgraded = v);
        Option(page, "Delete Previous Spawned Vehicle", "Removes the last spawn once you are in the new one.",
            () => _spawn.DeletePrevious, v => _spawn.DeletePrevious = v);
        Option(page, "Unlock & Clear Hotwire", "Spawned vehicles are unlocked and ready to drive.",
            () => _spawn.Unlock, v => _spawn.Unlock = v);
        Option(page, "Remove Trackers on Spawn", "Strips tracker parts and clears theft and alarm state.",
            () => _spawn.Trackers, v => _spawn.Trackers = v);
        Option(page, "Spawn Godmode", "Spawned vehicles are invincible.", () => _spawn.God, v => _spawn.God = v);
        TagOption(page);
    }

    // Rows of the vehicle page that need the game calls.
    private void SpawnRows(Page page)
    {
        page.Action("Quick-Spawn Top Favorite", "Spawns the first starred vehicle.", () =>
        {
            if (Favorites.Count == 0) _menu.Toast("No favorite vehicles pinned yet");
            else
            {
                var (model, preset) = Parts(Favorites[0]);
                SpawnByName(model, DisplayName(Favorites[0]), factory: preset);
            }
        }, badge: Favorites.Count > 0 ? Favorites[0] : "None");
        page.Action("Pin / Unpin Current Vehicle to Favorites", "Toggles the vehicle you are in.", () =>
        {
            if (CurrentModel() is not { } model)
            {
                _menu.Toast("Enter or spawn a catalog vehicle first");
                return;
            }
            var key = new Favorite(FavoriteGroup, model);
            if (!_menu.Favorites.Toggle(key)) _menu.Toast("Could not save favorites");
            else _menu.Toast(_menu.Favorites.Contains(key) ? $"Pinned {DisplayName(model)} to Favorites"
                : $"Unpinned {DisplayName(model)} from Favorites");
        }, badge: "PIN");
        page.Submenu("My Garage", "Save and restore your customized vehicles.", "veh_garage");
        page.Submenu("Vehicle Spawner",
            $"Spawn {Catalogs.VehicleCatalog.Count} vehicle configurations across {Catalogs.VehicleCategories.Count} classes.",
            "veh_spawner");
        page.Submenu("Recently Spawned Vehicles", "The last vehicles you spawned.", "veh_recent");
        page.Submenu("Spawn Options", "Seating, cleanup, unlock, trackers, godmode and blips.", "veh_spawn_opts");
    }
}
