// VISE 2b9fe256 trainer.cpp bodyguards and bodyguard spawner (letilav0, MIT).
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using Vise;
using ViseMenu.Data;
using ViseMenu.Framework;
using ViseMenu.Pages.Wardrobe;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Npcs;

internal sealed class Bodyguards : IMenuArea
{
    private static readonly ConditionalWeakTable<Menu, Bodyguards> Squads = new();
    private readonly Dictionary<NativeHandle, uint> _partners = [];
    private Menu _menu = null!;
    private ViseContext C => _menu.Context;
    // Guards this page spawned. Dismissing deletes them; the partner is only released.
    private readonly HashSet<NativeHandle> _created = [];
    private ModelSpawn _spawn = null!;
    private PedCatalogPages _catalog = null!;
    private uint _cursor;
    private bool _god;
    private int _formation;

    // Cleanup actions leave these alone: bodyguards, and the parked protagonist of a model morph.
    internal static bool Tracked(Menu menu, NativeHandle entity) =>
        entity.IsValid && ModelMorph.Original(menu) == entity ||
        Squads.TryGetValue(menu, out var squad) && squad._partners.ContainsKey(entity);

    public void Register(Menu menu)
    {
        _menu = menu;
        Squads.Add(menu, this);
        var page = menu.Add("self_bodyguards", "BODYGUARDS");
        page.Section("RECRUIT & SPAWN (1.0.2.1 VERIFIED)");
        page.Action("Recruit Partner as Bodyguard", "Add your active partner to your group with combat and buddy AI.", Recruit,
            badge: "PARTNER");
        if (menu.Calls.Available) RegisterSpawner(page);
        page.Section("SQUAD MANAGEMENT");
        page.Action("Teleport All Bodyguards to Me", "Bring the squad in front of you.", Teleport);
        page.Action("Heal All Bodyguards", "Restore health and armour and clear blood and wetness.", () =>
        {
            if (!Any("No active bodyguards tracked")) return;
            Each(guard => Heal(C, guard, true));
            menu.Toast($"Healed {Plural(_partners.Count)}");
        });
        page.Toggle("Bodyguard God Mode", "Make tracked bodyguards invincible.", () => _god, enabled =>
        {
            _god = enabled;
            Each(h => C.Call(SET_ENTITY_INVINCIBLE, h, enabled));
            menu.Toast(enabled ? "Bodyguard God Mode ON" : "Bodyguard God Mode OFF");
        });
        page.Choice("Group Formation", "Change the player's group formation.",
            ["Loose", "Surround Inward", "Surround Ahead", "Line Abreast", "Follow In Line"],
            () => _formation, index =>
            {
                _formation = index;
                var player = menu.Player();
                if (!player.IsValid) return;
                var group = C.Call(GET_PED_GROUP_INDEX, player).Handle;
                if (group.IsValid && C.Call(DOES_GROUP_EXIST, group).Bool)
                    C.Call(SET_GROUP_FORMATION, group, index);
            });
        page.Action("Dismiss All Bodyguards", "Delete spawned guards and release the recruited partner.", () =>
        {
            if (!Any("No active bodyguards to dismiss")) return;
            int count = _partners.Count;
            Dismiss();
            menu.Toast($"Dismissed {Plural(count)}");
        }, badge: "CLEAR");
    }

    private void RegisterSpawner(Page page)
    {
        _spawn = new(_menu);
        _catalog = PedCatalogPages.Of(_menu);
        page.Action("Spawn Random Bodyguard", "Spawn a loaded ped nearby and recruit it into your squad.", () =>
        {
            var player = _menu.Player();
            if (!player.IsValid) { _menu.Toast("Local player not ready"); return; }
            ulong model = _menu.Calls.PickPedModel(_cursor++);
            if (model == 0) model = C.Call(GET_ENTITY_MODEL, player).Low;
            if (model == 0) _menu.Toast("No loaded ped model available");
            else Spawn(model, $"Bodyguard (0x{model:X16})");
        }, badge: "SPAWN");
        page.Submenu("Spawn Any NPC as Bodyguard",
            "Pick any named NPC, SWAT, police, gang member, animal, or custom 0xHash to spawn as your bodyguard.",
            "bg_spawn_hub");

        _menu.Dynamic("bg_spawn_hub", $"SPAWN ANY NPC AS BODYGUARD ({PedCatalogPages.Count})", Hub);
        _menu.Dynamic("bg_spawn_quick", "BODYGUARD QUICK PICKS", (p, _) => _catalog.QuickRows(p, false,
            pick => $"Spawn '{pick.Model}' [0x{pick.Hash:X16}] as bodyguard.", (hash, label) => Spawn(hash, label)));
        _menu.Dynamic("bg_spawn_all", $"ALL BODYGUARD NPCS ({PedCatalogPages.Count})",
            (p, _) => _catalog.Rows(p, -1, Help, (hash, label) => Spawn(hash, label)));
        _menu.Dynamic("bg_spawn_cat_*", "BODYGUARD CATEGORY", (p, suffix) =>
        {
            if (PedCatalogPages.Category(suffix, out int index)) _catalog.Rows(p, index, Help, (hash, label) => Spawn(hash, label));
            else p.Status(() => "Invalid category (Press Back)");
        });
    }

    private static string Help(PedCatalogEntry entry) =>
        $"{PedCatalogPages.CategoryName(entry)} | Enter to spawn as bodyguard [0x{entry.ModelHash64:X16}].";

    private void Hub(Page page, string _)
    {
        page.Section("PICK ANY NPC");
        page.Submenu("Quick Picks (SWAT, Police & Animals)",
            "1-click favorites: Police, SWAT, Firefighter, EMT, Alligator, Sharks and more as bodyguards.", "bg_spawn_quick");
        page.Submenu("Search All NPCs (Press /)", "Search all named peds and animals and spawn any as your bodyguard.",
            "bg_spawn_all");
        page.Section("NPC CATEGORIES");
        _catalog.CategoryLinks(page, "bg_spawn_cat_", "models to spawn as bodyguards.");
        page.Section("CUSTOM");
        page.Text("Custom Name / 0xHash", "Enter any ped model name or 64-bit 0xHash to spawn as your bodyguard.", () => "", raw =>
        {
            if (PedCatalogPages.TryParseModel(raw, out ulong hash, out string label)) Spawn(hash, label);
            else _menu.Toast("Enter a valid ped model name or 0x... hash64");
        });
        _catalog.ShowAllToggle(page);
    }

    internal static void SpawnCopy(Menu menu, ulong model, string label, NativeHandle source)
    {
        if (Squads.TryGetValue(menu, out var squad)) squad.Spawn(model, label, source);
    }

    // Stops tracking a ped that another page deletes.
    internal static void Release(Menu menu, NativeHandle entity)
    {
        if (!Squads.TryGetValue(menu, out var squad)) return;
        squad._partners.Remove(entity);
        squad._created.Remove(entity);
    }

    private void Spawn(ulong model, string label, NativeHandle source = default)
    {
        if (_spawn == null) return;
        if (!_menu.Player().IsValid) { _menu.Toast("Local player not ready"); return; }
        if (_spawn.Busy) { _menu.Toast("Bodyguard spawn already in progress"); return; }
        if (!C.Call(IS_MODEL_A_PED, model).Bool) { _menu.Toast("Model is not a valid ped: " + label); return; }
        _menu.Toast($"Spawning bodyguard: {label}...");
        _spawn.Start(model,
            () => _menu.Ahead(2.5f, out var at, out float heading) ? new(EntityKind.Ped, model, at, heading) : null,
            guard =>
            {
                _menu.Calls.SetVisible(guard, true);
                C.Call(SET_ENTITY_AS_MISSION_ENTITY, guard, true, true);
                if (source.IsValid) Outfits.Of(_menu).Copy(source, guard);
                _created.Add(guard);
                var player = _menu.Player();
                if (player.IsValid) Configure(player, guard);
                else _partners[guard] = 0;
                _menu.Toast("Spawned bodyguard: " + label);
                _menu.Refresh();
            },
            state => _menu.Toast(ModelSpawn.Failure(_menu, "Bodyguard", label, state)));
    }

    private static string Plural(int count) => $"{count} bodyguard{(count == 1 ? "" : "s")}";

    private bool Any(string otherwise)
    {
        Each(_ => { });
        if (_partners.Count == 0) _menu.Toast(otherwise);
        return _partners.Count > 0;
    }

    private void Each(Action<NativeHandle> action)
    {
        foreach (var guard in _partners.Keys.ToArray())
        {
            if (_menu.Exists(guard)) action(guard);
            else
            {
                _partners.Remove(guard);
                _created.Remove(guard);
            }
        }
    }

    private void Recruit()
    {
        var player = _menu.Player();
        var guard = C.Call(GET_PARTNER_PED).Handle;
        if (!player.IsValid || guard == player || !_menu.Exists(guard))
        {
            _menu.Toast("No active partner");
            return;
        }
        if (Configure(player, guard)) _menu.Toast("Partner recruited");
        else _menu.Toast("Player group unavailable");
    }

    private bool Configure(NativeHandle player, NativeHandle guard)
    {
        var group = C.Call(GET_PED_GROUP_INDEX, player).Handle;
        if (!group.IsValid || !C.Call(DOES_GROUP_EXIST, group).Bool)
        {
            group = C.Call(CREATE_GROUP).Handle;
            if (group.IsValid) C.Call(SET_PED_AS_GROUP_LEADER, player, group, true);
        }
        _partners.TryAdd(guard, C.Call(GET_PED_RELATIONSHIP_GROUP_HASH, guard).UInt32);
        if (!group.IsValid) return false;
        C.Call(SET_GROUP_SEPARATION_RANGE, group, 250f);
        C.Call(SET_GROUP_FORMATION, group, _formation);
        C.Call(SET_PED_AS_GROUP_MEMBER, guard, group);
        C.Call(SET_PED_CAN_TELEPORT_TO_LEADER, guard, group, true);
        Relationship(guard, C.Call(GET_PED_RELATIONSHIP_GROUP_HASH, player).UInt32);
        foreach (int flag in new[] { 7, 59, 222, 31 }) C.Call(SET_PED_CONFIG_FLAG, guard, flag, true);
        foreach (int flag in new[] { 33, 41, 50 }) C.Call(SET_PED_CONFIG_FLAG, guard, flag, false);
        C.Call(SET_PED_KEEP_TASK, guard, true);
        C.Call(SET_PED_FLEE_ATTRIBUTES, guard, 0, false);
        foreach (int flag in new[] { 6, 7, 8, 36, 38, 42, 43, 65, 107 })
            C.Call(SET_PED_COMBAT_ATTRIBUTES, guard, flag, flag is not (8 or 65));
        C.Call(SET_PED_COMBAT_ABILITY, guard, 2);
        C.Call(SET_PED_ACCURACY, guard, 100);
        C.Call(BUDDY_ADD_PED, player, guard);
        C.Call(SET_ENABLE_BUDDY_MODE, guard, true);
        if (_god) C.Call(SET_ENTITY_INVINCIBLE, guard, true);
        return true;
    }

    private void Relationship(NativeHandle h, uint hash)
    {
        if (hash == 0) return;
        C.Call(SET_PED_RELATIONSHIP_GROUP_DEFAULT, h, hash);
        C.Call(SET_PED_RELATIONSHIP_GROUP_HASH, h, hash);
    }

    public void Tick(double seconds)
    {
        _spawn?.Tick(seconds);
        if (_partners.Count == 0) return;
        var player = _menu.Player();
        uint hash = player.IsValid ? C.Call(GET_PED_RELATIONSHIP_GROUP_HASH, player).UInt32 : 0;
        Each(guard =>
        {
            if (_god) C.Call(SET_ENTITY_INVINCIBLE, guard, true);
            Relationship(guard, hash);
            C.Call(SET_PED_CONFIG_FLAG, guard, 33, false);
            if (C.Call(IS_PED_FLEEING, guard).Bool) C.Call(CLEAR_PED_TASKS_IMMEDIATELY, guard, false, false);
        });
    }

    private void Teleport()
    {
        var ped = _menu.Player();
        if (!_menu.Entities.Position(ped, out var position) || !Any("No active bodyguards tracked")) return;
        float heading = _menu.Entities.Heading(ped);
        int i = 0;
        Each(h =>
        {
            float angle = heading + (i++ - (_partners.Count - 1) * .5f) * .65f;
            var target = position + new Vector3(-MathF.Sin(angle) * 2.5f, MathF.Cos(angle) * 2.5f, .25f);
            C.Call(SET_ENTITY_COORDS_HEADING_NO_OFF, h, target, heading, false, false, 0f);
        });
        _menu.Toast($"Teleported {Plural(_partners.Count)} to you");
    }

    internal static int Heal(ViseContext c, NativeHandle h, bool armour)
    {
        int health = Math.Max(200, c.Call(GET_PED_MAX_HEALTH, h).Int32);
        c.Call(SET_ENTITY_HEALTH, h, health, default(NativeHandle), false, false);
        if (armour)
        {
            bool any = false;
            for (int i = 0; i < 6; i++)
            {
                float max = c.Call(GET_PED_MAX_ARMOUR_BODY_PART, h, i).Float;
                if (float.IsFinite(max) && max > 0)
                {
                    c.Call(FORCE_SET_PED_ARMOUR_ON_BODY_PART, h, max, i, false);
                    any = true;
                }
            }
            if (!any)
                for (int i = 0; i < 6; i++) c.Call(FORCE_SET_PED_ARMOUR_ON_BODY_PART, h, 100f, i, false);
        }
        c.Call(CLEAR_PED_BLOOD_DAMAGE, h);
        c.Call(CLEAR_PED_WETNESS, h);
        return health;
    }

    private void Dismiss()
    {
        Each(h =>
        {
            C.Call(SET_ENTITY_INVINCIBLE, h, false);
            C.Call(SET_ENABLE_BUDDY_MODE, h, false);
            C.Call(REMOVE_PED_FROM_GROUP, h);
            Relationship(h, _partners[h]);
            if (!_created.Contains(h)) return;
            _menu.Entities.DeleteNow(h, DELETE_PED);
        });
        _partners.Clear();
        _created.Clear();
    }

    public void Restore()
    {
        _spawn?.Cancel();
        // Upstream unload releases the squad and leaves the peds in the world.
        _created.Clear();
        if (C.CanInvokeNatives) Dismiss();
        _partners.Clear();
        Squads.Remove(_menu);
    }
}
