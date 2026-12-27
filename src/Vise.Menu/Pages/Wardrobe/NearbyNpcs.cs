using System.Numerics;
using Vise;
using ViseMenu.Data;
using ViseMenu.Framework;
using ViseMenu.Previews;
using ViseMenu.Pages.Npcs;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Wardrobe;

internal sealed partial class Wardrobe
{
    private readonly List<NearbyEntity> _nearby = [];
    private static readonly Lazy<Dictionary<ulong, string>> Names = new(() =>
        Catalogs.PedCatalog.GroupBy(p => p.ModelHash64).ToDictionary(g => g.Key, g => g.First().DisplayName ?? g.First().Name));

    private void Scan()
    {
        _nearby.Clear();
        var player = _menu.Player();
        if (_menu.Entities.Position(player, out var center))
            _nearby.AddRange(_menu.Nearby.Peds(player, center, 120, 32));
    }

    internal static string PedName(ulong model) => Names.Value.GetValueOrDefault(model, $"Ped 0x{model:X16}");

    private static string Label(NearbyEntity npc) => PedName(npc.Model);

    private void ListNearby(Page page, string suffix)
    {
        page.Action("Refresh Nearby NPCs", "Scan nearby characters within 120 metres.", Scan, badge: "REFRESH");
        if (_nearby.Count == 0)
            page.Action("No nearby NPCs found (Select Refresh)", "Scan the area again.", Scan);
        for (int i = 0; i < _nearby.Count; i++)
        {
            var npc = _nearby[i];
            if (!_menu.Exists(npc.Handle)) continue;
            page.Submenu(Label(npc), $"{npc.Distance:F1}m | HP {C.Call(GET_ENTITY_HEALTH, npc.Handle).Int32} | 0x{npc.Model:X16}",
                $"model_nearby_act_{i}");
            page.Show(Picture.Animal(npc.Model));
        }
    }

    private void Inspect(Page page, string suffix)
    {
        if (!int.TryParse(suffix, out int index) || (uint)index >= _nearby.Count || !_menu.Exists(_nearby[index].Handle))
        {
            page.Action("NPC entry expired (Refresh Nearby NPCs)", "Return to the list and scan again.", Scan);
            return;
        }
        var npc = _nearby[index];
        var target = npc.Handle;
        string name = Label(npc);
        void Live(Action<NativeHandle> action) => WithPlayer(player =>
        {
            if (target == player || !_menu.Exists(target) || C.Call(GET_ENTITY_MODEL, target).Low != npc.Model)
                _menu.Toast("NPC entry expired");
            else action(player);
        });

        page.Section("NPC INSPECTOR");
        page.Action("Model Name", name, () => _menu.Toast(name), badge: name);
        page.Action("MM3-64 Hash", "Model hash", () => _menu.Toast($"0x{npc.Model:X16}"), badge: $"0x{npc.Model:X16}");
        page.Action("Distance & Health", "Refresh distance and health.", () => Live(player =>
        {
            if (_menu.Entities.Position(player, out var a) && _menu.Entities.Position(target, out var b))
                _nearby[index] = npc with { Position = b, Distance = Vector3.Distance(a, b) };
        }), badge: $"{npc.Distance:F1}m | HP {C.Call(GET_ENTITY_HEALTH, target).Int32}/{C.Call(GET_PED_MAX_HEALTH, target).Int32}");
        page.Section("QUICK ACTIONS");
        if (_menu.Calls.Available)
        {
            page.Action("Become This NPC", $"Morph into {name} and copy their exact outfit.",
                () => Live(_ => Morph.Become(npc.Model, name, target, true)), badge: "MORPH");
            page.Action("Become This NPC (Model Only)", $"Morph into {name} using its default ped appearance.",
                () => Live(_ => Morph.Become(npc.Model, name, target, false)), badge: "MODEL");
        }
        page.Action("Copy Outfit from This NPC", "Copy this character's outfit.", () => Live(_ => Copy(target)), badge: "OUTFIT");
        page.Action("Teleport To NPC", "Move behind this character and save your last location.", () => Live(_ =>
        {
            if (Offset(target, -2, out var point, out float angle))
                _menu.Waypoint.Start(point, name, false, angle);
        }), badge: "TP");
        page.Action("Bring NPC Here", "Move this character in front of you.", () => Live(player =>
        {
            if (Offset(player, 2, out var point, out float angle))
            {
                float heading = MathF.IEEERemainder(angle + MathF.PI, MathF.Tau);
                if (C.Call(SET_ENTITY_COORDS_HEADING_NO_OFF, target, point, heading, false, false, 0f).Ok)
                    _nearby[index] = npc with { Distance = 2, Position = point };
            }
        }), badge: "BRING");
        page.Action("Heal NPC", "Restore health and clean blood and wetness.",
            () => Live(_ => Bodyguards.Heal(C, target, false)), badge: "HEAL");
        if (_menu.Calls.Available)
            page.Action("Spawn Copy as Bodyguard", $"Spawn a copy of {name} and recruit it into your bodyguard squad.",
                () => Live(_ => Bodyguards.SpawnCopy(_menu, npc.Model, name, target)), badge: "GUARD");
        page.Action("Delete NPC", "Remove this NPC unless protected.", () => Live(_ =>
        {
            var partner = C.Call(GET_PARTNER_PED);
            if (!partner.Ok || partner.Handle == target || Morph.Preserved == target ||
                C.Call(IS_PED_A_PLAYER, target) is not { Ok: true, Count: > 0, Bool: false })
            {
                _menu.Toast("Protected NPC");
                return;
            }
            if (Outfits.Of(_menu).BusyWith(target))
            {
                _menu.Toast("Wait for this NPC's outfit request to finish");
                return;
            }
            Bodyguards.Release(_menu, target);
            NpcSpawner.Release(_menu, target);
            _menu.Delete(target);
            _nearby[index] = default;
        }), badge: "DEL");
    }

    private bool Offset(NativeHandle h, float distance, out Vector3 point, out float angle)
    {
        angle = _menu.Entities.Heading(h);
        if (!_menu.Entities.Position(h, out point)) return false;
        var forward = C.Call(GET_ENTITY_FORWARD_VECTOR, h).Vector;
        forward.Z = 0;
        if (!Entities.Finite(forward) || forward.LengthSquared() <= .01f)
            forward = new(-MathF.Sin(angle), MathF.Cos(angle), 0);
        point += forward * distance + Vector3.UnitZ * .1f;
        return Entities.Finite(point);
    }
}
