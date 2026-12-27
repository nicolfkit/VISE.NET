using Vise;
using ViseMenu.Framework;
using Switch = ViseMenu.Framework.ProtagonistSwitch;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Self;

internal sealed class Protagonist : IMenuArea
{
    private Menu _menu = null!;
    private ViseContext Context => _menu.Context;
    private uint _current;
    private double _refresh;

    public void Register(Menu menu)
    {
        _menu = menu;
        var page = menu.Add("self_protagonist", "PROTAGONIST (JASON <-> LUCIA)");
        page.Section("SAFE PATH A SWITCH (_CHANGE_PLAYER_TO_PED)");
        page.Live("Swap to Partner", "Safely swaps between Jason and Lucia via Path A when the partner ped is spawned and ready.",
            () => "Now: " + (Switch.Name(_current) is { Length: > 0 } n ? n : "Unknown"), () => menu.Protagonist.Swap(0));
        page.Action("Switch to Jason", "Switches to Jason (player_jason 0x072B3FF4) if his live PersChar ped is spawned and ready.",
            () => menu.Protagonist.Swap(Switch.Jason), badge: "0x072B3FF4");
        page.Action("Switch to Lucia", "Switches to Lucia (player_lucia 0xD058819F) if her live PersChar ped is spawned and ready.",
            () => menu.Protagonist.Swap(Switch.Lucia), badge: "0xD058819F");
        page.Section("POST-SWAP RECOVERY");
        page.Live("Teleport to Pre-Swap Spot",
            "Safely warps your current protagonist back to your recorded pre-swap location via multi-tick ground sweep (handy if the partner was inside an interior).",
            () => menu.Protagonist.PreSwap is { } s ? $"{s.Position.X:0}, {s.Position.Y:0}" : "None", () =>
            {
                if (menu.Protagonist.PreSwap is not { } spot) menu.Toast("No pre-swap spot recorded yet");
                else menu.Waypoint.Start(spot.Position, "pre-swap spot", ground: true, heading: spot.Heading);
            });
        page.Section("LIVE STATUS");
        page.Live("Check Protagonist & Partner Status",
            "Queries current character hash, partner hash, partner ped readiness, and switch lock flag.",
            () => Switch.Name(_current) is { Length: > 0 } n ? n : "Unknown", Status);
    }

    private void Status()
    {
        _current = _menu.Protagonist.Current();
        uint partner = Context.Call(GET_PARTNER_PLAYER_CHARACTER_HASH).UInt32;
        var ped = Context.Call(GET_PARTNER_PED).Handle;
        bool exists = _menu.Exists(ped);
        bool ready = exists && Context.Call(IS_PROTAGONIST_PED_READY_FOR_SWITCH, ped).Bool;
        _menu.Memory.ReadRva(Switch.SwitchFlag, out byte busy);
        _menu.Toast($"Active: {(Switch.Name(_current) is { Length: > 0 } c ? c : "Unknown")} (0x{_current:X8}) | Partner: " +
            $"{(Switch.Name(partner) is { Length: > 0 } p ? p : "None")} ({(ready ? "Ready" : exists ? "Spawned" : "Not Spawned")}) | Lock: {busy}");
    }

    public void Tick(double seconds)
    {
        if (_menu.Open && _menu.CurrentPage == "self_protagonist" && (_refresh -= seconds) <= 0)
        {
            _refresh = .5;
            _current = _menu.Protagonist.Current();
        }
        _menu.Protagonist.Tick();
    }

    public void Restore() => _menu.Protagonist.Cancel();
}
