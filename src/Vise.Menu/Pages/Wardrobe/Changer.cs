// VISE 2b9fe256 trainer.cpp model changer pages (letilav0, MIT).
using ViseMenu.Data;
using ViseMenu.Framework;
using ViseMenu.Pages.Npcs;
using ViseMenu.Previews;

namespace ViseMenu.Pages.Wardrobe;

internal sealed partial class Wardrobe
{
    private LoadedModel[]? _livePeds;

    private void Become(ulong model, string label) => Morph.Become(model, label);

    private static string MorphHelp(PedCatalogEntry entry) =>
        $"{PedCatalogPages.CategoryName(entry)} | Enter to morph [0x{entry.ModelHash64:X16}].";

    private void RegisterChanger(Page page)
    {
        var catalog = PedCatalogPages.Of(_menu);
        page.Submenu($"Search All Peds ({PedCatalogPages.Count})", "Search every named ped and animal - Enter to morph.",
            "model_all");
        page.Section($"PED CATEGORIES ({Catalogs.PedCategories.Count})");
        catalog.CategoryLinks(page, "model_cat_", "ped models.");
        page.Section("LIVE & CUSTOM");
        page.Submenu("Live Loaded Ped Models (CModelInfo)", "Morph into any ped model currently loaded by the game.",
            "model_live");
        page.Text("Custom Name / 0xHash", "Enter any ped model name or 64-bit 0xHash, then press Enter to morph.",
            () => "", raw =>
            {
                if (PedCatalogPages.TryParseModel(raw, out ulong hash, out string label)) Become(hash, label);
                else _menu.Toast("Enter a valid ped model name or 0x... hash64");
            });
        catalog.ShowAllToggle(page);

        _menu.Dynamic("model_quick_picks", $"QUICK PICKS ({PedCatalogPages.QuickPicks.Length} FAVORITES)", (p, _) =>
        {
            catalog.QuickRows(p, true, pick => $"Verified model '{pick.Model}' [0x{pick.Hash:X16}] - Enter to morph.", Become);
            p.Section("PROTAGONIST RECOVERY");
            RecoveryRows(p);
            SwapRows(p);
        });
        _menu.Dynamic("model_all", $"ALL PEDS ({PedCatalogPages.Count})", (p, _) =>
        {
            catalog.ShowAllToggle(p);
            catalog.Rows(p, -1, MorphHelp, Become);
        });
        _menu.Dynamic("model_cat_*", "PED CATEGORY", (p, suffix) =>
        {
            if (!PedCatalogPages.Category(suffix, out int index))
            {
                p.Status(() => "Invalid ped category (Press Back)");
                return;
            }
            catalog.ShowAllToggle(p);
            catalog.Rows(p, index, MorphHelp, Become);
        });
        _menu.Dynamic("model_verified", "VERIFIED PED & WILDLIFE", (p, _) =>
        {
            foreach (var entry in Catalogs.VerifiedPedCatalog)
            {
                p.Action(entry.DisplayName, entry.Description, () => Become(entry.Hash64, entry.DisplayName),
                    badge: entry.Category);
                p.Show(Picture.Animal(entry.Hash64));
            }
        });
        _menu.Dynamic("model_live", "LIVE LOADED PED MODELS", (p, _) => LivePeds(p));
    }

    private void RefreshLivePeds() => _livePeds = _menu.Calls.LoadedModels(EntityKind.Ped) ?? [];

    private void LivePeds(Page page)
    {
        if (_livePeds is not { Length: > 0 }) RefreshLivePeds();
        page.Action("Refresh Live Ped Models (CModelInfo)", "Scan every loaded ped model.", RefreshLivePeds, badge: "REFRESH");
        page.Action("Filter Live Ped Models (/ or Ctrl+F)", "Search by name or hash.", _menu.Search);
        if (_livePeds!.Length == 0)
            page.Action("No live ped models scanned yet (Select Refresh)", "Scan the loaded ped models.", RefreshLivePeds);
        foreach (var model in _livePeds)
        {
            page.Action(model.Label, $"Morph into live ped 0x{model.Hash:X16}.", () => Become(model.Hash, model.Label),
                badge: model.Known ? "KNOWN" : "LIVE");
            page.Show(Picture.Animal(model.Hash));
        }
    }
}
