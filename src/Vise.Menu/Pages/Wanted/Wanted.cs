using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Wanted;

internal sealed class Wanted : IMenuArea
{
    private Menu _menu = null!;
    private ViseContext Context => _menu.Context;
    private readonly List<PedFlag> _flags = [];
    private int _level, _max = 6;
    private int? _originalMax;
    private bool _locked, _customMax;
    private string _pursuers = "Law pursuers: -";
    private double _refresh;
    private int _duration = 1;
    private NativeHandle _exempt;

    private sealed class PedFlag(ulong hash)
    {
        internal readonly ulong Hash = hash;
        internal bool Enabled;
        internal NativeHandle Applied;
    }

    public void Register(Menu menu)
    {
        _menu = menu;
        var page = menu.Root(40, "wanted", "WANTED LEVEL", "Wanted Level", "Adjust or freeze wanted stars and crime response.");
        page.Toggle("Never Wanted", "Locks max wanted level to 0 and clears stars every tick.",
            () => menu.Settings.NeverWanted, v =>
            {
                menu.Settings.NeverWanted = v;
                menu.Toast("Never Wanted " + (v ? "ON" : "OFF"));
            });
        Flag(page, "Police Ignore Player", "Law enforcement ignores your character.", SET_POLICE_IGNORE_PLAYER, "Police Ignore Player");
        Flag(page, "Everyone Ignore Player", "All NPCs and law ignore you.", SET_EVERYONE_IGNORE_PLAYER, "Everyone Ignore Player");
        Flag(page, "Crimes Add No Stars", "Witnessed crimes no longer trigger wanted stars.", SET_WANTED_ACTION_IGNORED_FOR_PED);
        page.Slider("Set Wanted Level", "Immediately sets wanted stars (0 to 6).", () => _level,
            v => WithPlayer(ped => SetLevel(ped, (int)v)), 0, 6, 1);
        page.Slider("Max Wanted Level", "Caps attainable wanted stars (0 to 6).", () => _max, v =>
        {
            _max = (int)v;
            _customMax = true;
            if (!menu.Settings.NeverWanted)
                ApplyMax(_max);
        }, 0, 6, 1);
        page.Action("Clear Wanted Level Now", "Immediately clears all active wanted stars.", () => WithPlayer(ped =>
        {
            _level = 0;
            Report(Context.Call(CLEAR_PLAYER_WANTED_LEVEL, ped).Ok, "Wanted level cleared");
        }));
        page.Submenu("Criminal Record & Heat", "Crime record, witnesses, recognition and law exemption.", "wanted_record");
        RegisterRecord(menu.Add("wanted_record", "CRIMINAL RECORD & HEAT"));
    }

    private void Flag(Page page, string label, string help, ulong hash, string? toast = null)
    {
        var flag = new PedFlag(hash);
        _flags.Add(flag);
        page.Toggle(label, help, () => flag.Enabled, v =>
        {
            flag.Enabled = v;
            if (toast != null) _menu.Toast($"{toast} {(v ? "ON" : "OFF")}");
        });
    }

    private void WithPlayer(Action<NativeHandle> action)
    {
        var ped = _menu.Player();
        if (ped.IsValid) action(ped);
        else _menu.Toast("Local player not ready");
    }

    private void Report(bool ok, string message) => _menu.Toast(ok ? message : "Native call failed");

    private void ApplyMax(int value)
    {
        if (_originalMax == null)
        {
            var old = Context.Call(GET_MAX_WANTED_LEVEL);
            _originalMax = old.Ok && old.Count > 0 && old.Int32 is >= 0 and <= 6 ? old.Int32 : 6;
        }
        Context.Call(SET_MAX_WANTED_LEVEL, value);
    }

    private void SetLevel(NativeHandle ped, int level)
    {
        _level = level;
        if (level > 0)
        {
            _menu.Settings.NeverWanted = false;
            _max = Math.Max(level, _max);
            _customMax = true;
            ApplyMax(_max);
        }
        Context.Call(SET_PLAYER_WANTED_LEVEL, ped, level);
    }

    private void RegisterRecord(Page page)
    {
        page.Section("STATUS");
        page.Status(() => _pursuers);
        page.Section("RECORD & IDENTITY");
        const string warning = " (unconfirmed on 1.0.2.1).";
        // Same order and neutral "any" arguments as Trainer::run_heat_wipe_step.
        (string Label, string Help, Func<NativeHandle, NativeResult> Run)[] steps =
        [
            ("Clear Crime Record", "Erase your crime record", p => Context.Call(CLEAR_CRIME_RECORD_FOR_PED, p, true)),
            ("Absolve Crimes", "Drop crimes held against you", p => Context.Call(ABSOLVE_PED_CRIMES, p, 0, default(NativeHandle))),
            ("Absolve Witnesses", "Witnesses forget what they saw", p => Context.Call(ABSOLVE_PED_FROM_WITNESSES, p, 0, true)),
            ("Absolve Recognition", "Police forget your face and outfit", p => Context.Call(ABSOLVE_PED_RECOGNITION, p, 0u, default(NativeHandle)))
        ];
        foreach (var step in steps)
            page.Action(step.Label, step.Help + warning, () => WithPlayer(p => Report(step.Run(p).Ok, step.Label + " applied")));
        page.Action("Wipe All Heat & ID", "Run all four actions in order" + warning, () => WithPlayer(p =>
        {
            bool ok = true;
            foreach (var step in steps)
                ok &= step.Run(p).Ok;
            Report(ok, "Heat and identity wiped");
        }), badge: "ALL");

        page.Section("LAW EXEMPTION & WITNESSES");
        string[] labels = ["30 s", "1 min", "5 min"];
        float[] durations = [30, 60, 300];
        page.Choice("Exemption Duration", "Length used by Timed Law Exemption.", labels, () => _duration, i => _duration = i);
        page.Action("Timed Law Exemption", "Exempt you for the chosen duration" + warning, () => WithPlayer(p =>
        {
            if (_exempt != p) RevokePrevious();
            bool ok = Context.Call(SET_PED_TIMED_LAW_EXEMPTION, p, 0u, durations[_duration]).Ok;
            if (ok) _exempt = p;
            Report(ok, "Law exemption for " + labels[_duration]);
        }));
        page.Action("Revoke Law Exemption", "End an active exemption" + warning, () => WithPlayer(p =>
        {
            bool ok = Context.Call(REVOKE_PED_TIMED_LAW_EXEMPTION, p, 0u).Ok;
            if (ok && p == _exempt) _exempt = default;
            Report(ok, "Law exemption revoked");
        }));
        Flag(page, "Auto-suppress Witness Reports", "Stop witnesses from reporting your crimes.", SUPPRESS_WITNESS_REPORTS_FOR_PED, "Witness report suppression");
    }

    private void RevokePrevious()
    {
        if (_menu.Exists(_exempt))
            Context.Call(REVOKE_PED_TIMED_LAW_EXEMPTION, _exempt, 0u);
        _exempt = default;
    }

    private void ClearFlag(PedFlag flag)
    {
        if (_menu.Exists(flag.Applied))
            Context.Call(flag.Hash, flag.Applied, false);
        flag.Applied = default;
    }

    public void Tick(double seconds)
    {
        bool never = _menu.Settings.NeverWanted;
        if (_locked && !never)
        {
            ApplyMax(_customMax ? _max : _originalMax ?? 6);
            if (!_customMax) _originalMax = null;
            _locked = false;
        }
        bool poll = _menu.Open && (_refresh -= seconds) <= 0;
        if (!poll && !never && !_exempt.IsValid && !_flags.Exists(f => f.Enabled || f.Applied.IsValid))
            return;

        var ped = _menu.Player();
        if (poll)
        {
            _refresh = .5;
            var count = ped.IsValid && _menu.GameplayReady() ? Context.Call(GET_NUM_LAW_PURSUERS, ped) : default;
            _pursuers = "Law pursuers: " + (count.Count > 0 ? Math.Min(count.UInt32, 255u).ToString() : "-");
        }
        if (_exempt.IsValid && _exempt != ped) RevokePrevious();
        if (never && ped.IsValid)
        {
            ApplyMax(0);
            _locked = true;
            Context.Call(CLEAR_PLAYER_WANTED_LEVEL, ped);
        }
        foreach (var flag in _flags)
        {
            if (flag.Applied.IsValid && (!flag.Enabled || flag.Applied != ped))
                ClearFlag(flag);
            if (flag.Enabled && ped.IsValid && Context.Call(flag.Hash, ped, true).Ok)
                flag.Applied = ped;
        }
    }

    public void Restore()
    {
        if (!Context.CanInvokeNatives)
            return;
        foreach (var flag in _flags)
            ClearFlag(flag);
        RevokePrevious();
        if (_originalMax is int original)
            Context.Call(SET_MAX_WANTED_LEVEL, original);
    }
}
