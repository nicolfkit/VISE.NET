// VISE 2b9fe256 trainer.cpp NPC spawner and spawned-NPC pages (letilav0, MIT).
using System.Globalization;
using System.Runtime.CompilerServices;
using Vise;
using ViseMenu.Data;
using ViseMenu.Framework;
using ViseMenu.Pages.Animations;
using ViseMenu.Pages.Wardrobe;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Npcs;

internal sealed record SpawnedNpc(NativeHandle Handle, string Label);

internal sealed class NpcSpawner : IMenuArea
{
    private static readonly ConditionalWeakTable<Menu, NpcSpawner> Instances = new();
    private readonly List<SpawnedNpc> _spawned = [];
    private Menu _menu = null!;
    private ModelSpawn _spawn = null!;
    private PedCatalogPages _catalog = null!;
    private ViseContext C => _menu.Context;

    internal static NpcSpawner? Of(Menu menu) => Instances.TryGetValue(menu, out var found) ? found : null;
    internal static bool Tracked(Menu menu, NativeHandle ped) => Of(menu)?._spawned.Any(n => n.Handle == ped) == true;
    internal SpawnedNpc? At(int index) => (uint)index < _spawned.Count ? _spawned[index] : null;

    public void Register(Menu menu)
    {
        _menu = menu;
        // Creating a ped needs a game task, so the spawner is not offered without game calls.
        if (!menu.Calls.Available) return;
        Instances.Add(menu, this);
        _spawn = new(menu);
        _catalog = PedCatalogPages.Of(menu);

        var page = menu.Root(20, "npc_spawner", "NPC SPAWNER", "NPC Spawner", "Spawn, search, and manage separate world NPCs.");
        page.Submenu("Spawn Quick Picks", "Spawn animals, police, SWAT, firefighters and other favorites as separate NPCs.",
            "npc_spawn_quick");
        page.Submenu("Search All NPCs", "Browse and spawn NPCs from the full ped catalog.", "npc_spawn_all");
        page.Submenu("Browse Categories", "Browse NPCs by category: police, animals, gangs, workers and more.",
            "npc_spawn_categories");
        page.Text("Custom NPC (Name / 0xHash)", "Enter a ped model name or 64-bit 0xHash, then press Enter to spawn it near you.",
            () => "", raw =>
            {
                if (PedCatalogPages.TryParseModel(raw, out ulong hash, out string label)) Spawn(hash, label);
                else menu.Toast("Enter a valid ped model name or 0x... hash64");
            });
        page.Submenu("Spawned NPCs", "View and manage NPCs created by this spawner.", "npc_spawned");

        menu.Dynamic("npc_spawn_quick", "NPC SPAWNER QUICK PICKS", (p, _) => _catalog.QuickRows(p, true,
            pick => $"Verified model '{pick.Model}' [0x{pick.Hash:X16}] - Enter to spawn NPC.", Spawn));
        menu.Dynamic("npc_spawn_all", $"SPAWN ALL NPCS ({PedCatalogPages.Count})", (p, _) =>
        {
            _catalog.ShowAllToggle(p);
            _catalog.Rows(p, -1, Help, Spawn);
        });
        menu.Dynamic("npc_spawn_categories", "NPC SPAWNER CATEGORIES", (p, _) =>
            _catalog.CategoryLinks(p, "npc_spawn_cat_", "models to spawn as NPCs."));
        menu.Dynamic("npc_spawn_cat_*", "NPC SPAWNER CATEGORY", (p, suffix) =>
        {
            if (PedCatalogPages.Category(suffix, out int index)) _catalog.Rows(p, index, Help, Spawn);
            else p.Status(() => "Invalid category (Press Back)");
        });
        menu.Dynamic("npc_spawned", "SPAWNED NPCS", (p, _) => List(p));
        menu.Dynamic("npc_spawned_npc_*", "SPAWNED NPC", Inspect);
        menu.Dynamic("npc_spawned_outfit_*", "NPC OUTFIT CUSTOMIZER", Outfit);
    }

    private static string Help(PedCatalogEntry entry) =>
        $"{PedCatalogPages.CategoryName(entry)} | Enter to spawn NPC [0x{entry.ModelHash64:X16}].";

    internal void Spawn(ulong model, string label)
    {
        if (!_menu.Player().IsValid) { _menu.Toast("Local player not ready"); return; }
        if (_spawn.Busy) { _menu.Toast("NPC spawn already in progress"); return; }
        if (!C.Call(IS_MODEL_A_PED, model).Bool) { _menu.Toast("Model is not a valid ped: " + label); return; }
        _menu.Toast($"Spawning NPC: {label}...");
        _spawn.Start(model,
            () => _menu.Ahead(2.5f, out var at, out float heading) ? new(EntityKind.Ped, model, at, heading) : null,
            ped =>
            {
                _menu.Calls.SetVisible(ped, true);
                C.Call(SET_ENTITY_AS_MISSION_ENTITY, ped, true, true);
                // Forget the ones the game removed, so that the list stays within what the world holds.
                foreach (var gone in _spawned.Where(n => !_menu.Exists(n.Handle)).ToArray()) Forget(gone.Handle, stop: false);
                _spawned.Add(new(ped, label));
                _menu.Toast($"Spawned NPC: {label} (tracked: {_spawned.Count})");
                _menu.Refresh();
            },
            state => _menu.Toast(ModelSpawn.Failure(_menu, "NPC", label, state)));
    }

    public void Tick(double seconds)
    {
        _spawn?.Tick(seconds);
    }

    private string? Protected(NativeHandle ped)
    {
        var player = _menu.Player();
        if (ped == player || C.Call(IS_PED_A_PLAYER, ped).Bool) return "Refused: cannot modify player ped";
        if (ModelMorph.Original(_menu) == ped) return "Refused: cannot modify preserved protagonist";
        var partner = C.Call(GET_PARTNER_PED).Handle;
        return partner.IsValid && partner == ped ? "Refused: cannot modify story partner" : null;
    }

    // The row's NPC, when it is still the same one and still in the world.
    internal SpawnedNpc? Live(int index, NativeHandle expected)
    {
        var npc = At(index);
        if (npc == null || npc.Handle != expected) { _menu.Toast("Spawned NPC changed; select it again"); return null; }
        if (_menu.Exists(npc.Handle)) return npc;
        Forget(npc.Handle, stop: false);
        _menu.Toast("NPC no longer exists");
        return null;
    }

    private void Forget(NativeHandle ped, bool stop)
    {
        Animations.Animations.Forget(_menu, ped, stop);
        _spawned.RemoveAll(n => n.Handle == ped);
    }

    // Used when another page deletes a ped this spawner may own.
    internal static void Release(Menu menu, NativeHandle ped) => Of(menu)?.Forget(ped, stop: true);

    private bool Delete(SpawnedNpc npc)
    {
        Animations.Animations.Forget(_menu, npc.Handle, stop: true);
        if (!_menu.Entities.DeleteNow(npc.Handle, DELETE_PED)) return false;
        _spawned.Remove(npc);
        return true;
    }

    private void DeleteAll()
    {
        var outfits = Outfits.Of(_menu);
        if (_spawned.Any(n => outfits.BusyWith(n.Handle)))
        {
            _menu.Toast("Wait for the NPC outfit request to finish before deleting all");
            return;
        }
        if (_spawn.Busy) { _menu.Toast("Wait for the NPC spawn to finish before deleting all"); return; }
        int deleted = 0, failed = 0;
        foreach (var npc in _spawned.ToArray())
        {
            if (!_menu.Exists(npc.Handle)) Forget(npc.Handle, stop: false);
            else if (Protected(npc.Handle) != null) continue;
            else if (Delete(npc)) ++deleted;
            else ++failed;
        }
        _menu.Toast($"Deleted {deleted} spawned NPC(s)" + (failed > 0 ? $"; failed to delete {failed} NPC(s)" : ""));
    }

    private void List(Page page)
    {
        page.Action("Delete All Spawned NPCs", "Delete every NPC created by this spawner.", DeleteAll, badge: "DEL ALL");
        if (_spawned.Count == 0)
        {
            page.Action("No Spawned NPCs", "Spawn an NPC first to see it listed here.", () => { }, badge: "EMPTY");
            return;
        }
        page.Section($"TRACKED NPCS ({_spawned.Count})");
        for (int i = 0; i < _spawned.Count; i++)
            page.Submenu(_spawned[i].Label, "Customize this NPC's outfit, animations, or delete it.", "npc_spawned_npc_" + i);
    }

    private SpawnedNpc? Entry(Page page, string suffix, out int index)
    {
        var npc = int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out index) ? At(index) : null;
        if (npc == null)
            page.Action("NPC no longer tracked", "Return to the spawned NPC list.", () => { }, badge: "INVALID");
        return npc;
    }

    private void Inspect(Page page, string suffix)
    {
        if (Entry(page, suffix, out int index) is not { } npc) return;
        page.Status(() => npc.Label);
        page.Submenu("Animation Player", "Play animations on this spawned NPC.", "npc_spawned_anim_" + index);
        page.Submenu("Customize Outfit", "Remove individual clothing and accessory slots.", "npc_spawned_outfit_" + index);
        page.Action("Delete NPC", "Delete this NPC from the world.", () =>
        {
            if (Live(index, npc.Handle) is not { } target) return;
            if (Outfits.Of(_menu).BusyWith(target.Handle)) _menu.Toast("Wait for this NPC's outfit request to finish");
            else if (Protected(target.Handle) is { } reason) _menu.Toast(reason);
            else _menu.Toast(Delete(target) ? "Deleted NPC: " + target.Label : "NPC deletion failed; NPC remains tracked");
        }, badge: "DELETE");
    }

    private void Outfit(Page page, string suffix)
    {
        if (Entry(page, suffix, out int index) is not { } npc) return;
        page.Action("Remove All Clothes",
            "Removes all worn clothing slots while keeping or adding the modeled base anatomy parts when enabled.",
            () => Strip(index, npc.Handle, new(ViseContext.Joaat("all_clothes"), "all_clothes", "All Clothes", "")),
            badge: "ALL");
        foreach (var tag in Catalogs.WardrobeStripTags)
            page.Action("Remove " + tag.DisplayName, tag.Description, () => Strip(index, npc.Handle, tag), badge: tag.TagName);
    }

    private void Strip(int index, NativeHandle expected, WardrobeTagEntry tag)
    {
        var outfits = Outfits.Of(_menu);
        if (outfits.Busy) { _menu.Toast("Another outfit request is still pending"); return; }
        if (Live(index, expected) is not { } npc) return;
        if (Protected(npc.Handle) is { } reason) { _menu.Toast(reason); return; }
        string name = tag.DisplayName;
        if (outfits.Strip(npc.Handle, tag.TagHash, outfits.BaseParts,
                applied => _menu.Toast((applied ? "NPC outfit stripped: " : "NPC outfit removal failed: ") + name),
                out var result, out var strip))
            _menu.Toast("NPC outfit removal queued: " + name);
        else if (result != TaskResult.Complete) _menu.Toast("Failed to create NPC outfit collection");
        else if (strip.KnockedProps) _menu.Toast("NPC outfit stripped: " + name);
        else _menu.Toast((strip.Removed > 0 ? "NPC outfit request not armed: " : "No matching outfit items found: ") + name);
    }

    public void Restore()
    {
        // Upstream leaves spawned NPCs in the world and only forgets them.
        _spawn?.Cancel();
        _spawned.Clear();
        Instances.Remove(_menu);
    }
}
