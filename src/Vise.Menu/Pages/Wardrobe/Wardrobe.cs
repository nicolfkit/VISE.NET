// VISE 2b9fe256 trainer.cpp and hover_preview.cpp (letilav0, MIT).
using System.Globalization;
using Vise;
using ViseMenu.Data;
using ViseMenu.Framework;
using ViseMenu.Previews;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Wardrobe;

internal sealed partial class Wardrobe : IMenuArea
{
    private Menu _menu = null!;
    private ViseContext C => _menu.Context;
    private uint? _snapshot;
    private int _mood;
    private NativeHandle _moodPed;
    private readonly float[] _percent = new float[4];
    private readonly SortedSet<uint> _presets = [];
    private bool _scanned;

    public void Register(Menu menu)
    {
        _menu = menu;
        var hub = menu.Root(30, "wardrobe_models", "WARDROBE & MODEL CHANGER", "Wardrobe & Model Changer",
            "Inspect nearby NPCs, copy outfits, apply presets and adjust grooming.");
        hub.Section("CUSTOMIZATION SUBMENUS");
        hub.Submenu("Model Changer (NPCs & Peds)",
            "Categorized named peds (animals, police, gangs, story), nearby NPCs, and safe Jason/Lucia restore.", "model_changer");
        hub.Submenu("Character Customizer & Wardrobe", "Outfits, snapshots, facial expressions and grooming.", "wardrobe_customizer");
        hub.Section("PROTAGONIST RECOVERY");
        RecoveryRows(hub);
        hub.Section("QUICK ACTIONS");
        BecomeNearestRow(hub);
        CopyRow(hub);
        CleanRow(hub);
        SwapRows(hub);

        var model = menu.Add("model_changer", "MODEL CHANGER");
        model.Section("BECOME LIVE NPCS");
        BecomeNearestRow(model);
        if (menu.Calls.Available)
            model.Submenu("Quick Picks (Popular & Animals)",
                "1-click favorites: Bullfrog, Alligator, Sharks, Orca, Police, SWAT, Firefighter and EMT.", "model_quick_picks");
        model.Action("Nearby NPCs (Refresh)", "Scan nearby NPCs within 120 metres.", () =>
        {
            Scan();
            menu.Navigate("model_nearby");
        });
        if (menu.Calls.Available) RegisterChanger(model);
        model.Section("PROTAGONIST RECOVERY");
        RecoveryRows(model);
        SwapRows(model);
        menu.Dynamic("model_nearby", "NEARBY NPCS", ListNearby);
        menu.Dynamic("model_nearby_act_*", "NEARBY NPC INSPECTOR", Inspect);
        menu.Dynamic("wardrobe_customizer", "WARDROBE", Customize);
        menu.Dynamic("wardrobe_catalog", "OUTFIT PRESETS & LIVE ITEMS", Catalog);
        menu.Dynamic("wardrobe_clothing", "CLOTHING CATEGORIES", (page, _) => Categories(page, true));
        menu.Dynamic("wardrobe_hair_body", "HAIR & BODY CATEGORIES", (page, _) => Categories(page, false));
        menu.Dynamic("wardrobe_cat_*", "WARDROBE CATEGORY", CategoryPage);
        menu.Dynamic("wardrobe_all", "ALL WARDROBE ITEMS", AllItems);
        menu.Dynamic("wardrobe_strip", "STRIP / REMOVE BY SLOT TAG", StripPage);
    }

    private void WithPlayer(Action<NativeHandle> action)
    {
        var ped = _menu.Player();
        if (ped.IsValid) action(ped);
        else _menu.Toast("Local player not ready");
    }

    private void BecomeNearestRow(Page page)
    {
        if (_menu.Calls.Available)
            page.Action("Become Nearest NPC (1-Click)", "Morph into the nearest NPC's model and copy its outfit.",
                () => Morph.BecomeNearest(), badge: "MORPH");
    }

    private void CopyRow(Page page) =>
        page.Action("Copy Outfit from Nearest NPC", "Copy the closest NPC's appearance.", () =>
        {
            Scan();
            if (_nearby.Count == 0) _menu.Toast("No nearby NPCs found");
            else Copy(_nearby[0].Handle);
        }, badge: "COPY");

    private ModelMorph Morph => ModelMorph.Of(_menu);
    private Outfits Outfits => Outfits.Of(_menu);

    private uint? Capture(NativeHandle ped) => Outfits.Capture(ped);

    private void Apply(NativeHandle ped, uint id) =>
        _menu.Toast(Outfits.Apply(ped, id) ? "Outfit applied" : "Cannot apply outfit");

    private void Copy(NativeHandle source) => WithPlayer(player =>
        _menu.Toast(Outfits.Copy(source, player) ? "Outfit applied" : "Cannot copy NPC outfit"));

    private void Customize(Page page, string _)
    {
        NamedRows(page);
        RandomRows(page);
        page.Section("OUTFITS & SNAPSHOTS");
        CopyRow(page);
        page.Action("Save Current Outfit Snapshot", "Replace the saved appearance for this session.", () => WithPlayer(ped =>
        {
            if (Capture(ped) is not uint id) { _menu.Toast("Snapshot failed"); return; }
            if (_snapshot is uint old) C.Call(RELEASE_OUTFIT_COLLECTION, old);
            _snapshot = id;
            _menu.Toast("Outfit snapshot saved");
        }), badge: _snapshot.HasValue ? "SAVED" : "SAVE");
        page.Action("Restore Saved Snapshot", "Apply the previously saved appearance.", () => WithPlayer(ped =>
        {
            if (_snapshot is uint id) Apply(ped, id);
            else _menu.Toast("No saved snapshot");
        }), badge: _snapshot.HasValue ? "READY" : "NONE");
        page.Action("Reset Default Protagonist Outfit", "Restore Jason or Lucia's default outfit.", ResetDefaultOutfit,
            badge: "RESET");
        page.Submenu("Strip / Remove by Slot Tag", "Take off worn items by clothing slot.", "wardrobe_strip");
        page.Submenu("Outfit Presets & Live Catalog Items", "Browse loaded outfit presets, items and kits.", "wardrobe_catalog");
        page.Section("GROOMING & APPEARANCE");
        string[] labels = ["Dirt Level", "Wetness Level", "Hair Wetness", "Sweat Level"];
        for (int i = 0; i < labels.Length; ++i)
        {
            int index = i;
            page.Slider(labels[i], "Adjust from 0 to 100 percent.", () => _percent[index],
                value => WithPlayer(ped => Groom(ped, index, value)), 0, 100, 5, "0'%'");
        }
        CleanRow(page);
        page.Choice("Facial Mood", "Change the current facial expression.",
            Catalogs.FacialMoodPresets.Select(m => m.DisplayName).ToArray(), () => _mood,
            index => WithPlayer(ped =>
            {
                ClearMood();
                uint hash = Catalogs.FacialMoodPresets[index].MoodHash;
                if (hash == 0) C.Call(CLEAR_PLAYER_FACIAL_MOOD, ped);
                else if (C.Call(SET_PLAYER_FACIAL_MOOD, ped, hash, 4u).Ok)
                {
                    _mood = index;
                    _moodPed = ped;
                }
            }));
        page.Action("Knock Off Hat / Props", "Remove headwear, glasses and helmet.",
            () => WithPlayer(ped => C.Call(KNOCK_OFF_PED_PROP, ped, 0UL, true, true, true)), badge: "DROP");
        page.Action("Reset Props Visibility", "Show all worn props.",
            () => WithPlayer(ped => C.Call(RESET_ALL_PED_PROPS_VISIBILITY, ped)), badge: "SHOW");
    }

    private void CleanRow(Page page) =>
        page.Action("Clean All (Blood/Dirt/Wet/Sweat)", "Clear blood, dirt, wetness and sweat.", () => WithPlayer(ped =>
        {
            C.Call(CLEAR_PED_BLOOD_DAMAGE, ped);
            for (int i = 0; i < 4; i++) Groom(ped, i, 0);
        }), badge: "CLEAN");

    private void Groom(NativeHandle ped, int index, float value)
    {
        _percent[index] = value;
        float amount = value / 100;
        switch (index)
        {
            case 0:
                if (value == 0) C.Call(CLEAR_PED_ENV_DIRT, ped);
                C.Call(SET_OUTFIT_DIRT_LEVEL, ped, amount);
                break;
            case 1:
                if (value == 0) C.Call(CLEAR_PED_WETNESS, ped);
                C.Call(SET_OUTFIT_WETNESS_LEVEL, ped, amount);
                C.Call(SET_PED_WETNESS_AMOUNT, ped, amount);
                break;
            case 2: C.Call(SET_PED_HAIR_WETNESS, ped, amount); break;
            case 3:
                if (value == 0) C.Call(CLEAR_PED_SWEAT, ped);
                else C.Call(SET_PED_SWEAT, ped, value);
                break;
        }
    }

    private void Preset(uint hash) => WithPlayer(ped =>
        _menu.Toast(C.Call(SET_PRESET_OUTFIT_FOR_PED, ped, hash).Bool ? "Outfit applied" : "Preset not accepted"));

    private void Catalog(Page page, string suffix)
    {
        if (_menu.Memory.Available)
        {
            if (!_scanned) ScanCatalog();
            page.Action("Refresh Live Wardrobe Catalog", "Scan the loaded outfit presets, items and kits.", ScanCatalog, badge: "REFRESH");
            page.Action("Filter Presets & Items (/ or Ctrl+F)", "Search by name or hash.", _menu.Search);
        }
        page.Text("Equip Custom Item / Kit (Name / 0xHash)", "Type an item or kit name or 32-bit hex hash.", () => "", raw =>
        {
            uint hash = ParseHash(raw);
            if (hash != 0) EquipLive(hash, 0, $"0x{hash:X8}");
            else _menu.Toast("Invalid item name or 0xHash");
        });
        page.Text("Apply Custom Outfit Preset (Name / 0xHash)", "Type a preset name or 32-bit hex hash.", () => "", raw =>
        {
            uint hash = ParseHash(raw);
            if (hash != 0) Preset(hash);
            else _menu.Toast("Invalid preset name or 0xHash");
        });
        if (!_menu.Memory.Available) return;
        page.Section($"LIVE OUTFIT PRESETS ({_presets.Count})");
        if (_presets.Count == 0)
            page.Action("No live presets scanned yet (Select Refresh)", "Scan the live catalog.", ScanCatalog);
        foreach (uint hash in _presets)
            page.Action($"Preset 0x{hash:X8}", "Apply this outfit preset.", () => Preset(hash), badge: "PRESET");
        page.Section($"LIVE ITEMS & KITS ({_items.Count})");
        foreach (var item in _items)
        {
            page.Action(item.Label, $"Enter: equip | Right: remove (0x{item.Hash:X8}).",
                () => EquipLive(item.Hash, item.Variant, item.Label), badge: item.Kit ? "KIT" : "ITEM",
                secondary: () => RemoveLive(item.Hash, item.Label));
            page.Show(Picture.Clothing(item.Hash));
        }
    }

    private void ScanCatalog()
    {
        Reload();
        ScanPresets();
        ScanItems();
    }

    public void Tick(double seconds)
    {
        TickCleanup();
        TickRandom();
    }

    // scarlett_runtime.cpp:3506. Copy each Swiss table group as a single checked read.
    private void ScanPresets()
    {
        _presets.Clear();
        _scanned = true;
        var memory = _menu.Memory;
        if (!memory.ReadRva(0x0AB567B8, out uint count) || count is 0 or > 65536 ||
            !memory.ReadRva(0x0AB567C0, out ulong groups) || !GameMemory.Pointer(groups)) return;
        Span<byte> group = stackalloc byte[0x210];
        for (uint i = 0; i < count && _presets.Count < 256; ++i)
        {
            if (!memory.ReadBytes(groups + i * 0x210u, group)) break;
            for (int slot = 0; slot < 16 && _presets.Count < 256; ++slot)
                if (group[slot] < 0x80 && BitConverter.ToUInt32(group[(16 + slot * 32)..]) is uint hash && hash != 0)
                    _presets.Add(hash);
        }
    }

    private void ClearMood()
    {
        if (_menu.Exists(_moodPed)) C.Call(CLEAR_PLAYER_FACIAL_MOOD, _moodPed);
        _moodPed = default;
        _mood = 0;
    }

    public void Restore()
    {
        _toEquip.Clear();
        _cleanup = null;
        _dressed.Clear();
        _closet = null;
        if (!C.CanInvokeNatives) return;
        ClearMood();
        if (_snapshot is uint id) C.Call(RELEASE_OUTFIT_COLLECTION, id);
        _snapshot = null;
    }
}
