using Vise;
using ViseMenu.Data;
using ViseMenu.Framework;
using ViseMenu.Pages.Self;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Animations;

internal sealed class Scenarios : IMenuArea
{
    private Menu _menu = null!;
    private ViseContext Context => _menu.Context;

    public void Register(Menu menu)
    {
        _menu = menu;
        var page = menu.Add("self_scenarios", $"SCENARIOS & EMOTES ({Catalogs.ScenarioCatalog.Count})");
        Stop(page);
        page.Link("Search All Scenarios (Press /)", $"Browse or live-search all {Catalogs.ScenarioCatalog.Count} verified 1.0.2.1 NPC scenarios.",
            "self_scen_all", () => Catalogs.ScenarioCatalog.Count.ToString());
        page.Section("CATEGORIES");
        foreach (var category in Catalogs.ScenarioCategories)
        {
            page.Link(category.Label, category.Description, category.Id, () => category.Count.ToString());
            menu.Dynamic(category.Id, $"{category.Subtitle} ({category.Count})", (p, _) => Entries(p, category.Id));
        }
        menu.Dynamic("self_scen_all", $"ALL SCENARIOS ({Catalogs.ScenarioCatalog.Count})", (p, _) => Entries(p, null));
    }

    private void Stop(Page page) => page.Action("Stop Current Scenario / Clear Tasks",
        "Immediately cancels the active scenario or animation on your player ped.", () => _menu.WithPlayer(ped =>
        {
            Context.Call(CLEAR_PED_TASKS_IMMEDIATELY, ped, false, false);
            _menu.Toast("Cleared active scenario & tasks");
        }), badge: "STOP");

    private void Entries(Page page, string? category)
    {
        Stop(page);
        foreach (var entry in Catalogs.ScenarioCatalog)
        {
            if (category != null && entry.Category != category) continue;
            page.Action(entry.Display, $"Plays '{entry.RawName}' (0x{entry.Hash:X8}) in place via TASK_START_SCENARIO_IN_PLACE_HASH.",
                () => _menu.WithPlayer(ped =>
                {
                    Context.Call(CLEAR_PED_TASKS_IMMEDIATELY, ped, false, false);
                    Context.Call(TASK_START_SCENARIO_IN_PLACE_HASH, ped, entry.Hash, -1, true, 0u,
                        _menu.Entities.Heading(ped), false);
                    _menu.Toast("Scenario: " + entry.Display);
                }), badge: "PLAY", aliases: entry.RawName);
        }
    }
}
