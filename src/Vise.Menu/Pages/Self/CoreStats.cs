using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Self;

internal static class Attributes
{
    internal const int Weight = 14, Muscle = 29, MaxHealth = 30, MaxStamina = 31, MaxRank = 1000;

    internal static int Min(int index) => index is MaxHealth or MaxStamina ? 1 : 0;
    internal static int Max(int index) => index is MaxHealth or MaxStamina ? MaxRank : 100;
    internal static int Clamp(int index, int rank) => Math.Clamp(rank, Min(index), Max(index));
}

internal sealed class CoreStats : IMenuArea
{
    private static readonly (int Index, string Name, string Help)[] Ranks =
    [
        (Attributes.MaxHealth, "Max Health Rank (Attr 30)", "Live protagonist maximum health attribute rank (1-1000)."),
        (Attributes.MaxStamina, "Max Stamina Rank (Attr 31)", "Live protagonist maximum stamina attribute rank (1-1000)."),
        (Attributes.Muscle, "Muscle Rank (Attr 29)", "Live protagonist muscle presentation rank (0-100)."),
        (Attributes.Weight, "Weight Rank (Attr 14)", "Live protagonist weight presentation rank (0-100).")
    ];

    // Successful writes per ped, so that only those are undone.
    private sealed class Edits(NativeHandle ped)
    {
        internal readonly NativeHandle Ped = ped;
        internal readonly int?[] Ranks = new int?[4];
        internal int OriginalMax, LastMax;
    }

    private Menu _menu = null!;
    private ViseContext Context => _menu.Context;
    private readonly List<Edits> _edits = [];
    private readonly int[] _ranks = new int[4];
    private int _maxHealth = 200;
    private float _regen = 1, _regenCap = 1, _depletion = 1, _recharge = 1;
    private bool _healthBoost, _staminaBoost, _focusBoost, _breath, _modified;
    private (int Health, float Stamina, float MaxStamina, float Armour, bool Focus, float Meter)? _sample;
    private double _poll;

    public void Register(Menu menu)
    {
        _menu = menu;
        var page = menu.Add("self_core_stats", "PROTAGONIST CORE STATS");
        page.Section("ONE-CLICK CORE PRESETS");
        page.Live("Refill All Cores (Health + Stamina + Focus + Armor + Breath)",
            "Instantly refills Health, 6-zone Body Armor, Stamina, Focus (if unlocked), and Underwater Breath.",
            () => _sample is { } s ? $"HP {s.Health}/{_maxHealth} | ARM {s.Armour:0}" : "REFILL",
            () => menu.WithPlayer(ped =>
            {
                var (health, armour, focus) = RefillAll(ped);
                menu.Toast($"Cores refilled (HP {health} | ARM {armour:0} | Focus {(focus ? "FULL" : "N/A")})");
            }));
        page.Action("Max Out Protagonist Cores (HP 500 + Boosts)",
            "Sets Max Health to 500, enables Health/Stamina/Focus boosts, increases recovery, removes stamina drain, and refills all cores.",
            () => menu.WithPlayer(ped =>
            {
                (_regen, _regenCap, _depletion, _recharge) = (4, 1, 0, 5);
                _healthBoost = _staminaBoost = _focusBoost = _modified = true;
                SetMaxHealth(ped, 500);
                Regen(ped);
                Stamina(ped);
                Context.Call(SET_PLAYER_HEALTH_BOOST_ACTIVE, ped, true, false);
                Context.Call(SET_PLAYER_STAMINA_BOOST_ACTIVE, ped, true, false);
                Context.Call(SET_PLAYER_SPECIAL_ABILITY_BOOST_ACTIVE, ped, true, false);
                RefillAll(ped);
                menu.Toast("Protagonist cores maxed (HP 500, Boosts ON)");
            }), badge: "MAX");
        page.Action("Restore Default Core Stats",
            "Restores session-edited Max Health, recharge/depletion multipliers, boosts, breath flag, and live attribute ranks.",
            () =>
            {
                Undo(menu.Player());
                (_maxHealth, _regen, _regenCap, _depletion, _recharge) = (200, 1, 1, 1, 1);
                _healthBoost = _staminaBoost = _focusBoost = _breath = _modified = false;
                _poll = 0;
                menu.Toast(_edits.Count > 0 ? "Some core stat edits could not be restored yet" : "Protagonist core stats restored to defaults");
            }, badge: "RESET");

        page.Section("HEALTH & ARMOR CORES");
        page.Slider("Max Health",
            "Adjusts protagonist Max Health [100..2000] via PED::SET_PED_MAX_HEALTH (0xB0CBE62C0A09C873) and heals to match.",
            () => _maxHealth, v =>
            {
                _maxHealth = (int)v;
                _modified = true;
                menu.WithPlayer(ped => SetMaxHealth(ped, (int)v));
            }, 100, 2000, 50);
        page.Slider("Health Recharge Multiplier",
            "Scales ped health regen rate [0.0x..10.0x] via PED::_SET_HEALTH_RECHARGE_MULTIPLIER (0x57C5EAAF21E4E6F8).",
            () => _regen, v => { _regen = v; _modified = true; menu.WithPlayer(Regen); }, 0, 10, .5f, "0.0x");
        page.Slider("Max Health Recharge Cap",
            "Fraction of max health auto-regen can reach [0.00..1.00] via PED::_SET_MAX_HEALTH_RECHARGE_PERCENT.",
            () => _regenCap, v => { _regenCap = v; _modified = true; menu.WithPlayer(Regen); }, 0, 1, .1f, "0.0");
        page.Live("Refill 6-Zone Body Armor",
            "Fills all 6 CPedECS_C4B body armor zones via _FORCE_SET_PED_ARMOUR_ON_BODY_PART.",
            () => _sample is { } s ? $"ARM {s.Armour:0}" : "FILL", () => menu.WithPlayer(ped =>
            {
                float total = Batch3.RefillArmour(Context, ped);
                _poll = 0;
                menu.Toast($"Body Armor refilled (total {total:0})");
            }));

        page.Section("STAMINA, FOCUS & BREATH CORES");
        page.Live("Refill Stamina Now", "Restores stamina to 100% via PED::_RESTORE_PED_STAMINA (0x76405DE098A97F2F).",
            () => _sample is { MaxStamina: > 0 } s ? $"{s.Stamina:0}/{s.MaxStamina:0}" : "FILL", () => menu.WithPlayer(ped =>
            {
                Context.Call(RESTORE_PED_STAMINA, ped, 1f);
                _poll = 0;
                menu.Toast("Stamina refilled");
            }));
        page.Slider("Stamina Depletion Multiplier",
            "0.0x = no stamina drain, 1.0x = normal, 2.0x = double drain (_SET_STAMINA_DEPLETION_MULTIPLIER).",
            () => _depletion, v => { _depletion = v; _modified = true; menu.WithPlayer(Stamina); }, 0, 2, .25f, "0.00x");
        page.Slider("Stamina Recharge Multiplier",
            "Scales stamina recovery speed [0.5x..10.0x] via _SET_STAMINA_RECHARGE_MULTIPLIER.",
            () => _recharge, v => { _recharge = v; _modified = true; menu.WithPlayer(Stamina); }, .5f, 10, .5f, "0.0x");
        page.Live("Refill Focus / Special Ability",
            "Refills the unlocked Focus meter. Focus duration and depletion controls are unverified in 1.0.2.1.",
            () => _sample is not { } s ? "FILL" : s.Focus ? s.Meter.ToString("0.0") : "LOCKED", () => menu.WithPlayer(ped =>
            {
                bool ok = RefillFocus(ped);
                _poll = 0;
                menu.Toast(ok ? "Focus meter refilled" : "Focus unavailable (locked for current character)");
            }));
        Boost(page, "Health Core Boost",
            "Toggles protagonist Health Boost via PLAYER::_SET_PLAYER_HEALTH_BOOST_ACTIVE (0xB47AFE1F79A7F3AB).",
            SET_PLAYER_HEALTH_BOOST_ACTIVE, () => _healthBoost, v => _healthBoost = v);
        Boost(page, "Stamina Core Boost",
            "Toggles protagonist Stamina Boost via PLAYER::_SET_PLAYER_STAMINA_BOOST_ACTIVE (0x5C7300FDB87C96D6).",
            SET_PLAYER_STAMINA_BOOST_ACTIVE, () => _staminaBoost, v => _staminaBoost = v);
        Boost(page, "Focus Core Boost",
            "Toggles the verified Special Ability Boost flag. Focus duration and depletion controls are unverified in 1.0.2.1.",
            SET_PLAYER_SPECIAL_ABILITY_BOOST_ACTIVE, () => _focusBoost, v => _focusBoost = v);
        page.Toggle("Infinite Underwater Breath (Engine Flag)",
            "Writes CPlayerInfo+0x5F24 directly via PLAYER::_PLAYER_SET_INFINITE_BREATH (0xF646A4510EBC893F).",
            () => _breath, v =>
            {
                _breath = v;
                _modified = true;
                Context.Call(PLAYER_SET_INFINITE_BREATH, 0, v);
                if (v) Context.Call(REFILL_BREATH, true, 100f);
                menu.Toast(v ? "Infinite Breath Flag ON" : "Infinite Breath Flag OFF");
            });

        page.Section("LIVE PROTAGONIST ATTRIBUTE RANKS");
        for (int i = 0; i < Ranks.Length; ++i)
        {
            int slot = i;
            var (index, name, help) = Ranks[i];
            page.Slider(name, help, () => Attributes.Clamp(index, _ranks[slot]),
                v => menu.WithPlayer(ped => SetRank(ped, slot, (int)v)), Attributes.Min(index), Attributes.Max(index), 10);
        }
    }

    private void Boost(Page page, string label, string help, ulong native, Func<bool> get, Action<bool> set) =>
        page.Toggle(label, help, get, v =>
        {
            set(v);
            _modified = true;
            _menu.WithPlayer(ped =>
            {
                Context.Call(native, ped, v, false);
                _menu.Toast($"{label} {(v ? "ON" : "OFF")}");
            });
        });

    private bool RefillFocus(NativeHandle ped)
    {
        if (!Context.Call(IS_SPECIAL_ABILITY_ENABLED, ped, 0).Bool) return false;
        float previous = Batch3.Finite(Context.Call(GET_PLAYER_SPECIAL_ABILITY_METER, ped, 0).Float);
        // Each charge is capped, so charge until the meter stops rising.
        for (int step = 0; step < 8; ++step)
        {
            Context.Call(CHANGE_PED_SPECIAL_ABILITY_METER, ped, 0, 100f, true, false);
            float current = Context.Call(GET_PLAYER_SPECIAL_ABILITY_METER, ped, 0).Float;
            if (!float.IsFinite(current) || current <= previous + .01f) break;
            previous = current;
        }
        return true;
    }

    private (int Health, float Armour, bool Focus) RefillAll(NativeHandle ped)
    {
        int health = Batch3.HealFull(Context, ped);
        Context.Call(RESTORE_PED_STAMINA, ped, 1f);
        Context.Call(REFILL_BREATH, true, 100f);
        float armour = Batch3.RefillArmour(Context, ped);
        bool focus = RefillFocus(ped);
        _poll = 0;
        return (health, armour, focus);
    }

    private Edits EditsFor(NativeHandle ped)
    {
        var edits = _edits.Find(e => e.Ped == ped);
        if (edits == null) _edits.Add(edits = new(ped));
        return edits;
    }

    private void SetMaxHealth(NativeHandle ped, int requested)
    {
        int value = Math.Clamp(requested, 100, 2000);
        int original = Context.Call(GET_PED_MAX_HEALTH, ped).Int32;
        if (original <= 0) return;
        if (original != value)
        {
            if (!Context.Call(SET_PED_MAX_HEALTH, ped, value).Ok) return;
            var edits = EditsFor(ped);
            if (edits.OriginalMax == 0 || original != edits.LastMax) edits.OriginalMax = original;
            edits.LastMax = value;
        }
        _maxHealth = value;
        Context.Call(SET_ENTITY_HEALTH, ped, value, default(NativeHandle), false, false);
        _poll = 0;
    }

    private void Regen(NativeHandle ped)
    {
        Context.Call(SET_HEALTH_RECHARGE_MULTIPLIER, ped, _regen);
        Context.Call(SET_MAX_HEALTH_RECHARGE_PERCENT, ped, _regenCap);
    }

    private void Stamina(NativeHandle ped)
    {
        Context.Call(SET_STAMINA_DEPLETION_MULT, ped, _depletion);
        Context.Call(SET_STAMINA_RECHARGE_MULT, ped, _recharge);
    }

    private int? ReadRank(NativeHandle ped, int index)
    {
        var result = Context.Call(GET_ATTRIBUTE_RANK, ped, index);
        return result.Ok && result.Count > 0 ? result.Int32 : null;
    }

    private void SetRank(NativeHandle ped, int slot, int rank)
    {
        int index = Ranks[slot].Index, value = Attributes.Clamp(index, rank);
        if (ReadRank(ped, index) is not { } current) return;
        if (current != value)
        {
            if (!Context.Call(SET_ATTRIBUTE_BASE_RANK, ped, index, value).Ok) return;
            EditsFor(ped).Ranks[slot] = value;
        }
        _ranks[slot] = value;
        _poll = 0;
    }

    private void Undo(NativeHandle active)
    {
        foreach (var edits in _edits)
        {
            if (!_menu.Exists(edits.Ped)) continue;
            if (edits.OriginalMax > 0)
            {
                int current = Context.Call(GET_PED_MAX_HEALTH, edits.Ped).Int32;
                if (current > 0 && (current != edits.LastMax || Context.Call(SET_PED_MAX_HEALTH, edits.Ped, edits.OriginalMax).Ok))
                    edits.OriginalMax = 0;
            }
            for (int i = 0; i < Ranks.Length; ++i)
            {
                if (edits.Ranks[i] is not { } written || ReadRank(edits.Ped, Ranks[i].Index) is not { } current) continue;
                // Training edits and story progress can replace ours: leave those alone.
                if (current != written || Context.Call(SET_ATTRIBUTE_BASE_RANK_TO_DEFAULT, edits.Ped, Ranks[i].Index).Ok)
                    edits.Ranks[i] = null;
            }
        }
        _edits.RemoveAll(e => e.OriginalMax == 0 && e.Ranks.All(r => r == null));
        if (!_modified || !active.IsValid) return;
        if (_healthBoost) Context.Call(SET_PLAYER_HEALTH_BOOST_ACTIVE, active, false, false);
        if (_staminaBoost) Context.Call(SET_PLAYER_STAMINA_BOOST_ACTIVE, active, false, false);
        if (_focusBoost) Context.Call(SET_PLAYER_SPECIAL_ABILITY_BOOST_ACTIVE, active, false, false);
        if (_breath) Context.Call(PLAYER_SET_INFINITE_BREATH, 0, false);
        if (MathF.Abs(_regen - 1) > .01f || MathF.Abs(_regenCap - 1) > .01f) Context.Call(RESET_HEALTH_RECHARGE_FOR_PED, active);
        if (MathF.Abs(_depletion - 1) > .01f) Context.Call(SET_STAMINA_DEPLETION_MULT, active, 1f);
        if (MathF.Abs(_recharge - 1) > .01f) Context.Call(SET_STAMINA_RECHARGE_MULT, active, 1f);
    }

    public void Tick(double seconds)
    {
        // The Self menu shows no live summary for this page, so only sample while it is open.
        if (!_menu.Open || _menu.CurrentPage != "self_core_stats")
        {
            _poll = 0;
            return;
        }
        if ((_poll -= seconds) > 0 || !_menu.GameplayReady()) return;
        _poll = .5;
        var ped = _menu.Player();
        if (!ped.IsValid) return;
        int max = Context.Call(GET_PED_MAX_HEALTH, ped).Int32;
        _maxHealth = max > 0 ? max : 200;
        bool focus = Context.Call(IS_SPECIAL_ABILITY_ENABLED, ped, 0).Bool;
        float Positive(ulong native) => MathF.Max(0, Batch3.Finite(Context.Call(native, ped).Float));
        _sample = (Context.Call(GET_ENTITY_HEALTH, ped).Int32, Positive(GET_PED_STAMINA), Positive(GET_PED_MAX_STAMINA),
            Positive(GET_PED_TOTAL_ARMOUR), focus,
            focus ? MathF.Max(0, Batch3.Finite(Context.Call(GET_PLAYER_SPECIAL_ABILITY_METER, ped, 0).Float)) : 0);
        for (int i = 0; i < Ranks.Length; ++i)
            if (ReadRank(ped, Ranks[i].Index) is { } rank) _ranks[i] = Attributes.Clamp(Ranks[i].Index, rank);
    }

    public void Restore()
    {
        if (Context.CanInvokeNatives) Undo(_menu.Player());
    }
}
