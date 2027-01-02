# Adding a VISE Menu area

Create a parameterless `IMenuArea` under `Pages/<Area>/`. The loader finds it once per load. Use upstream page ids, titles and labels. Root order is the main-menu position times ten. See [Wanted](Pages/Wanted/Wanted.cs).

```csharp
using ViseMenu.Framework;

internal sealed class Example : IMenuArea
{
    public void Register(Menu menu)
    {
        var root = menu.Root(900, "example", "EXAMPLE", "Example", "Inspect an item");
        root.Submenu("Item 42", "Inspect", "example_item_42");
        menu.Dynamic("example_item_*", "ITEM", (page, id) =>
            page.Action("Inspect", "Show the id", () => menu.Toast(id),
                favorite: new Favorite("example", id), aliases: id));
    }
}
```

## Navigation and lifecycle

- `Add(id, title)` creates a static child. `Dynamic(pattern, title, build)` accepts exact ids or a trailing star. Exact ids and then the longest matching prefix win. The builder receives the suffix. Missing links are hidden. Use `Navigate(id, search: true)` to enter with search active, `Refresh()` after external changes, and `CurrentPage` or `SelectedRow` for context.
- [Page](Framework/Page.cs) supports actions, toggles, choices, sliders, sections and live status. `Text(label, help, get, commit)` accepts Enter and cancels on Esc. Use `confirm: true` for two presses within three seconds. Slash or Ctrl+F filters labels and aliases. `Search()` starts filtering from a row.
- Right, F7 and X run `secondary:` or toggle `favorite:` by group and stable id. A custom secondary takes priority. `Favorites.Items(group)`, `Contains`, `Toggle` and `Clear` share `favorites.json` with 64 entries per group.
- Keep registration free of natives. Area `Tick(seconds)` runs even when closed. `Restore()` runs synchronously. Register extra callbacks with `OnTick`, `OnRestore` (reverse order) or `OnDraw(frame => ...)` (open menu, tick thread). Restore native changes when `Context.CanInvokeNatives` is true.
- Use `Settings` for preferences and guard saved gameplay toggles. `Store.Read(name, element => ..., fallback)` and `Store.Write(name, writer => ...)` use JSON filenames under `Context.ConfigDirectory`, atomic replacement and a 4 MiB limit. Copy values before the read callback returns.

## Game helpers on Menu

- `Memory` uses the 1.0.2.1 target image. `Resolve(rva, size, out address)`, `ReadRva`, `Read`, `ReadBytes`, `Write`, `WriteBytes` and `Prologue(rva, expected)` return success flags. Check each. Writes require writable data. **Hide rows needing game functions when `!Calls.Available`**. Only the future guarded bridge may implement those calls.
- `Player()`, `Exists` and `GameplayReady()` check game state. `Entities.Vehicle(ped)`, `MoveTarget(ped)`, `Position`, `Heading` and `Teleport(entity, point, heading)` handle local moves. Use `Waypoint.Start(point, label, ground: true)` for streaming and ground/water checks. Use `ground: false` for exact Z. See `Active`, `FromMap()`, `Undo()` and `Stop()`.
- `Nearby.Peds` and `Vehicles` take a player, center, radius and limit. `Managed` copies a borrowed scrArray address immediately. `Objects(center, radius, models: hashes)` queries the closest instance per model. Without hashes it samples live object models. Full pool coverage needs the bridge. Run scans on demand.
- `Blips.Add(entityOrPoint)` returns a tracked id. Use `Style`, `Move` and `Remove`. Remaining blips are removed during restore.
- Keep the lease from `Assets.Request(AssetKind.Model, hash)` across ticks. Poll `State` and dispose it when finished. Animation dictionaries and particle assets use `Animation` and `Particle`.
- `Tasks.Spawn(new SpawnRequest(kind, model, point))` returns a job. Poll `State`, consume `Entity` on completion, and dispose to cancel. Spawning currently reports `Unavailable`. `Tasks.Sequence(ped, p => Context.Call(..., p, ...))` records native steps synchronously using the supplied placeholder ped.

While the menu is open the player has no control of the character (`SET_PLAYER_CONTROL`), so a controller cannot
drive or shoot through it. The D-pad navigates. Control returns when the menu closes or the mod unloads.
Turn off `Settings > Lock Game Input` to keep the game's controls enabled while browsing; the keyboard stays with
the menu. `lock_game_input = true|false` under `[vise]` in `vise.ini` overrides the saved setting.
The garage file is upstream's schema 2; schema 1 is read.

`Settings > At Start` (or F7 / X on a toggle row) chooses OFF, ON, SAVE or LEAVE for each toggle at launch; the
choices are in `start_states.json`. `Flight Keys` on the Self and Camera pages selects the keyboard layout for
flying. Nothing here has been tested in the game.

Regenerate `Data.Catalogs` and `Natives` with `python3 src/Vise.Menu/tools/convert.py`. Build with `dotnet build src/Vise.Menu -c Release -warnaserror`. Record gaps in [parity](PARITY.md) and retain [credits](NOTICES.md).

## Translations and picture previews

`Settings > Language` picks a built-in pack (de, es, fr, pt-BR, ru, tr, vi). A `<config>/locales/<code>.json`
file of `"English text": "translation"` pairs adds to or replaces a pack (`_name` is its display name);
`Reload Locale Files` reads them again. Regenerate the built-in packs with `tools/gen_i18n.py`. The HUD
font has no CJK or Hangul glyphs, so upstream's Chinese and Korean packs are not shipped.

`Row.Picture` (set with `page.Show(Picture.Vehicle(model))`, `Animal`, `Object`, `InventoryIcon`,
`Clothing` or `Paint`) shows a card beside the menu for the selected row. Textures are read from the
installed game's `data/ttdb/ui/ttdb_ui.ttpf`, found above the config, process or current folder;
`VISE_GAME_DIR` overrides the search.
