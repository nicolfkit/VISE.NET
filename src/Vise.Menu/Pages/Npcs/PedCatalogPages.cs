// VISE 2b9fe256 trainer.cpp ped pages and trainer.hpp kPedQuickPicks (letilav0, MIT).
using System.Globalization;
using System.Runtime.CompilerServices;
using ViseMenu.Data;
using ViseMenu.Framework;
using ViseMenu.Previews;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Npcs;

internal readonly record struct QuickPick(string Name, string Model, ulong Hash, string Badge, bool Animal);

// The ped catalog rows shared by the NPC spawner, the bodyguard spawner and the Model Changer.
internal sealed class PedCatalogPages
{
    private static readonly ConditionalWeakTable<Menu, PedCatalogPages> Shared = new();

    internal static readonly QuickPick[] QuickPicks =
    [
        new("American Bullfrog", "cra_frog_bullamerican_m_00", 0xE5AC21F019D0FEAB, "ANIMAL", true),
        new("Cane Toad", "cra_toad_cane_m_00", 0x1D114E22446C969D, "ANIMAL", true),
        new("American Alligator", "crr_alligator_american_m_02", 0xCC163C23E5B4C53A, "ANIMAL", true),
        new("Two-Headed Alligator", "crr_alligator_twohead_m_00", 0x16CE78044EED2B21, "ANIMAL", true),
        new("Mutated Crocodile", "crr_crocodile_mutated_m_00", 0x261B04D6FAF12141, "ANIMAL", true),
        new("Bull Shark", "crf_shark_bull_m_00", 0x849096680F879F41, "MARINE", true),
        new("Great Hammerhead Shark", "crf_shark_hammerheadgreat_m_00", 0x617DEE7EADF9B4E4, "MARINE", true),
        new("Orca Whale", "crm_whale_orca_m_00", 0x32AB66A590F10B28, "MARINE", true),
        new("Florida Manatee", "crm_manatee_florida_m_00", 0x41DB242711A2662C, "MARINE", true),
        new("Common Dolphin", "crm_dolphin_shortbeakedcommon_m_00", 0xB232025905F80B59, "MARINE", true),
        new("White-Tailed Deer", "crm_deer_agh_m_00", 0xF66D786383A564C6, "WILDLIFE", true),
        new("Nine-Banded Armadillo", "crm_armadillo_ninebanded_m_00", 0xB2C77AE94D15791C, "WILDLIFE", true),
        new("Green Iguana", "crr_iguana_green_m_01", 0x6C1530B04FACC889, "ANIMAL", true),
        new("Northern Mockingbird", "crb_mockingbird_northern_m_00", 0x7FAA4948BF9821A5, "BIRD", true),
        new("Vice City Police Officer", "s_m_x_vc_policedispatch_00", 0x905A787467808668, "POLICE", false),
        new("Vice Beach Police (Female)", "s_f_x_vb_policebeach_00", 0xF9F15F93B83EE75D, "POLICE", false),
        new("Armored SWAT", "s_m_x_aa_armoredswat_00", 0xE30935864A8FDB5A, "SWAT", false),
        new("Park Ranger", "s_m_x_aa_parkranger_00", 0xA5624D7F943BF2D0, "LAW", false),
        new("Vice-Dale Firefighter", "s_m_x_vd_firefighteruniform_00", 0x49CBEA11ECC603FC, "FIRE", false),
        new("Paramedic / EMT", "s_m_x_aa_emt_00", 0x903978ED51A7B94A, "EMS", false),
        new("Coast Guard Tactical", "s_m_x_aa_coastguardtacticalheavy_00", 0xBE4BEFBBA7BE8A4D, "USCG", false),
        new("Navy Pilot", "s_m_x_aa_navypilot_00", 0x6CDD53B4F85A54FC, "PILOT", false),
    ];

    private readonly Menu _menu;
    private readonly Dictionary<ulong, bool> _valid = [];
    private bool _showAll;

    private PedCatalogPages(Menu menu) => _menu = menu;

    internal static PedCatalogPages Of(Menu menu) => Shared.GetValue(menu, m => new(m));

    internal static int Count => Catalogs.PedCatalog.Count;

    internal static bool TryParseModel(string raw, out ulong hash, out string label)
    {
        label = raw.Trim();
        hash = 0;
        if (label.Length == 0) return false;
        if (label.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return ulong.TryParse(label.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out hash) && hash != 0;
        hash = TextureStore.Name64(label);
        return true;
    }

    internal void QuickRows(Page page, bool animalsFirst, Func<QuickPick, string> help, Action<ulong, string> run)
    {
        foreach (bool animals in new[] { animalsFirst, !animalsFirst })
        {
            page.Section(animals ? "ANIMALS & WILDLIFE" : "POLICE, SWAT & FIRST RESPONDERS");
            foreach (var pick in QuickPicks)
                if (pick.Animal == animals)
                {
                    page.Action(pick.Name, help(pick), () => run(pick.Hash, pick.Name), badge: pick.Badge);
                    page.Show(Picture.Animal(pick.Hash));
                }
        }
    }

    // IS_MODEL_A_PED per category, once. Upstream checks a category when its page is opened.
    private void Validate(int category)
    {
        var info = Catalogs.PedCategories[category];
        if (!_menu.Context.CanInvokeNatives) return;
        for (int i = (int)info.FirstIndex; i < info.FirstIndex + info.Count && i < Count; i++)
        {
            ulong hash = Catalogs.PedCatalog[i].ModelHash64;
            if (!_valid.ContainsKey(hash) && _menu.Context.Call(IS_MODEL_A_PED, hash) is { Ok: true, Count: > 0 } result)
                _valid[hash] = result.Bool;
        }
    }

    internal void ShowAllToggle(Page page) => page.Toggle("Show Unshipped / Unavailable Models",
        "When OFF, hides models that failed live IS_MODEL_A_PED checks.", () => _showAll, v => _showAll = v);

    internal void CategoryLinks(Page page, string prefix, string help)
    {
        for (int i = 0; i < Catalogs.PedCategories.Count; i++)
        {
            var category = Catalogs.PedCategories[i];
            page.Submenu(category.Name, $"Browse & search {category.Count} {category.Name} {help}", prefix + i);
        }
    }

    // category -1 lists every ped.
    internal void Rows(Page page, int category, Func<PedCatalogEntry, string> help, Action<ulong, string> run)
    {
        int first = 0, end = Count;
        if (category >= 0)
        {
            var info = Catalogs.PedCategories[category];
            (first, end) = ((int)info.FirstIndex, Math.Min((int)(info.FirstIndex + info.Count), Count));
            Validate(category);
        }
        for (int i = first; i < end; i++)
        {
            var entry = Catalogs.PedCatalog[i];
            bool known = _valid.TryGetValue(entry.ModelHash64, out bool valid);
            if (!_showAll && known && !valid) continue;
            string name = entry.DisplayName ?? entry.Name;
            page.Action(name, help(entry), () => run(entry.ModelHash64, entry.Name),
                badge: known ? valid ? "VALID" : "N/A" : "", aliases: entry.Name);
            page.Show(Picture.Animal(entry.ModelHash64));
        }
    }

    internal static bool Category(string suffix, out int index) =>
        int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out index) && index < Catalogs.PedCategories.Count;

    internal static string CategoryName(PedCatalogEntry entry) =>
        entry.CategoryIdx < Catalogs.PedCategories.Count ? Catalogs.PedCategories[entry.CategoryIdx].Name : "Ped";
}
