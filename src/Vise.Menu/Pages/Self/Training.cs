using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;
using Skill = ViseMenu.Pages.Self.TrainingVm.Skill;

namespace ViseMenu.Pages.Self;

internal sealed class Training : IMenuArea
{
    private const uint StatPrefix = 0x29BF0DEE;
    private static readonly uint[] StatSkills = [0xBA36579A, 0x151FA137, 0xE391E9E5];
    private static readonly string[] Names = ["Jason", "Lucia"], Levels = ["Strength Level", "Cardio Level", "Focus Level"],
        Points = ["Strength Points", "Cardio Points", "Focus Points"], Locks = ["Lock Strength", "Lock Cardio", "Lock Focus"];
    private static readonly int[] FitnessIndices = [Attributes.MaxHealth, Attributes.MaxStamina, Attributes.Muscle, Attributes.Weight];

    private sealed class Character
    {
        internal bool Ready, Playing;
        internal readonly Skill[] Skills = new Skill[3];
        internal readonly Skill?[] Locked = new Skill?[3];
        internal int[] Fitness = [-1, -1, -1, -1];
        internal int Health = -1, MaxHealth = -1;
    }

    private Menu _menu = null!;
    private ViseContext Context => _menu.Context;
    private TrainingVm _vm = null!;
    private readonly Character[] _characters = [new(), new()];
    private double _clock, _nextPoll, _nextFitness;
    private string _shown = "";

    public void Register(Menu menu)
    {
        _menu = menu;
        _vm = new(menu.Memory);
        menu.Dynamic("self_training", "TRAINING & FITNESS", (page, _) => Hub(page));
        menu.Dynamic("self_training_jason", "TRAINING: JASON", (page, _) => Build(page, 0));
        menu.Dynamic("self_training_lucia", "TRAINING: LUCIA", (page, _) => Build(page, 1));
    }

    private string Summary(int who) => _characters[who] is { Ready: true } c
        ? $"{c.Skills[0].Level + 1} / {c.Skills[1].Level + 1} / {c.Skills[2].Level + 1}" : "";

    private void Hub(Page page)
    {
        for (int i = 0; i < 2; ++i)
        {
            int who = i;
            page.Link(Names[who], "Strength, Cardio, and Focus levels, workout sessions, points, locks, and Health/Fitness attributes.",
                who == 0 ? "self_training_jason" : "self_training_lucia", () => Summary(who));
        }
        page.Section("NOTES");
        page.Action("Story VM Sync (1.0.2.1)",
            "Updates ScriptCharacterPhysique (Fitness app), CurrentLevel stats, muscle look, and +10 max health/stamina rewards. Focus duration and depletion controls are unverified in 1.0.2.1. Save and reload after changing Strength to refresh body geometry.",
            () => { }, badge: "1.0.2.1");
    }

    private void Build(Page page, int who)
    {
        var c = _characters[who];
        page.Section("TRAINING SKILLS (FITNESS APP)");
        if (c.Ready)
        {
            page.Action("Max Out Training",
                "Sets Strength, Cardio, and Focus to level 4 (progress 0), updating stats, muscle, and +10 health/stamina rewards. Preserves Lucia's special level 5.",
                () => MaxOut(who), badge: "MAX");
            for (int i = 0; i < 3; ++i)
            {
                int skill = i;
                page.Slider(Levels[skill],
                    who == 1 && skill == 0 ? "1-4 regular levels (+10 max health each); level 5 is Lucia's special physique (body type 16)."
                    : skill == 2 ? "Sets the Fitness app Focus level and resets its progress to 0. The level has no verified effect on Focus duration or depletion in 1.0.2.1."
                    : "Set Fitness app training level (resets current workout progress to 0).",
                    () => c.Skills[skill].Level + 1, v => Edit(who, skill, current =>
                    {
                        int level = Math.Clamp((int)v - 1, 0, TrainingVm.Highest(who, skill));
                        return level == current.Level ? current : new(level, 0, 0);
                    }, "Could not update training record"), 1, TrainingVm.Highest(who, skill) + 1, 1);
                if (skill != 2)
                    page.Slider(skill == 0 ? "Strength Workouts" : "Cardio Workouts",
                        "Completed workout sessions within the current level (0-3).", () => c.Skills[skill].Sessions,
                        v => Edit(who, skill, current => current with { Sessions = Math.Clamp((int)v, 0, 3) },
                            "Could not update training record"), 0, 3, 1);
                page.Text(Points[skill], "Enter non-negative points earned in this level.", () => c.Skills[skill].Points.ToString(),
                    raw =>
                    {
                        if (int.TryParse(raw.Trim(), System.Globalization.NumberStyles.None,
                                System.Globalization.CultureInfo.InvariantCulture, out int points))
                            Edit(who, skill, current => current with { Points = points }, "Could not update training points");
                        else _menu.Toast("Enter a non-negative whole number");
                    });
                page.Toggle(Locks[skill], "Hold this character's current level, points, and workouts for the session.",
                    () => c.Locked[skill] != null, on =>
                    {
                        if (!on) c.Locked[skill] = null;
                        else if (_vm.Read(who, out var record)) c.Locked[skill] = record.Get(skill);
                        else _menu.Toast("Training data is not ready to lock");
                    });
            }
        }
        else
        {
            page.Action("Story VM Training Record",
                "Scanning 1.0.2.1 story VM arena for this character's physique record. Controls appear automatically once located in-game.",
                () => { }, badge: "PENDING");
            for (int i = 0; i < 3; ++i)
            {
                int skill = i;
                if (c.Locked[skill] != null)
                    page.Toggle(Locks[skill], "Turn off active session lock.", () => c.Locked[skill] != null,
                        on => { if (!on) c.Locked[skill] = null; });
            }
        }

        page.Section("HEALTH & FITNESS ATTRIBUTES");
        Attribute(page, who, 0, "Max Health Rank (Attr 30)",
            "Character maximum health attribute (each Strength level adds +10). Writes character stat and live ped attribute.", "Max Health", 100);
        Attribute(page, who, 1, "Max Stamina Rank (Attr 31)",
            "Character maximum stamina attribute (each Cardio level adds +10). Writes character stat and live ped attribute.", "Max Stamina", 100);
        Attribute(page, who, 2, "Muscle Rank (Attr 29)",
            "Character muscle presentation rank (0-100; regular tiers map to 40/60/80/90/100).", "Muscle", 40);
        Attribute(page, who, 3, "Weight Rank (Attr 14)",
            "Character weight presentation rank (0-100; regular tiers map to 40/60/80/100).", "Weight", 40);
        if (c.Playing)
            page.Live(Names[who] + " Live Ped Health", "Current and maximum entity health on the live protagonist ped.",
                () => c.Health >= 0 && c.MaxHealth > 0 ? $"{c.Health} / {c.MaxHealth}" : "-", () => { });
        page.Action("Refresh Body Appearance Tip",
            "After changing Strength or Muscle/Weight, save once and reload that save to refresh the visible body mesh.",
            () => { }, badge: "INFO");
    }

    private void Attribute(Page page, int who, int slot, string label, string help, string name, int fallback)
    {
        var c = _characters[who];
        int index = FitnessIndices[slot];
        page.Slider(label, help, () => Attributes.Clamp(index, c.Fitness[slot] >= Attributes.Min(index) ? c.Fitness[slot] : fallback),
            v =>
            {
                int id = CharacterId(who);
                if (id < 0)
                {
                    _menu.Toast("Character attributes are not available right now");
                    return;
                }
                int value = Attributes.Clamp(index, (int)v);
                WriteAttribute(_menu.Player(), who, id, index, value);
                c.Fitness[slot] = value;
                _nextFitness = 0;
                _menu.Toast($"{Names[who]} {name}: {value}");
            }, Attributes.Min(index), Attributes.Max(index), 10);
    }

    private void Edit(int who, int skill, Func<Skill, Skill> change, string failure)
    {
        if (!_vm.Read(who, out var record))
        {
            _menu.Toast("Training data is not ready yet (1.0.2.1 story VM)");
            return;
        }
        if (!WriteAndSync(_menu.Player(), who, skill, change(record.Get(skill)))) _menu.Toast(failure);
    }

    private void MaxOut(int who)
    {
        var ped = _menu.Player();
        int changed = 0;
        for (int skill = 0; skill < 3; ++skill)
        {
            if (!_vm.Read(who, out var record))
            {
                _menu.Toast("Training data is not ready");
                return;
            }
            if (record.Get(skill).Level >= 3) continue;
            if (!WriteAndSync(ped, who, skill, new(3, 0, 0)))
            {
                _menu.Toast("Could not max out training record");
                return;
            }
            ++changed;
        }
        _menu.Toast(changed > 0 ? $"{Names[who]}: Strength, Cardio, and Focus set to level 4" : $"{Names[who]}: training is already maxed out");
    }

    private int CharacterId(int who) => Math.Max(-1, Context.Call(GET_PLAYER_ID_FROM_PLAYER_CHARACTER_HASH, TrainingVm.Characters[who]).Int32);

    private int Stat(int id, int index)
    {
        var result = Context.Call(GET_CHARACTER_STAT_VALUE, id, index);
        return result.Ok && result.Count > 0 && result.Int32 is >= 0 and <= Attributes.MaxRank ? result.Int32 : -1;
    }

    private bool Playing(int who) => Context.Call(GET_PLAYER_CHARACTER_HASH, 0).UInt32 == TrainingVm.Characters[who];

    private void WriteAttribute(NativeHandle ped, int who, int id, int index, int rank)
    {
        rank = Attributes.Clamp(index, rank);
        if (Stat(id, index) != rank) Context.Call(SET_CHARACTER_STAT_VALUE, id, index, rank);
        if (Playing(who) && ped.IsValid && Context.Call(GET_ATTRIBUTE_RANK, ped, index).Int32 != rank)
            Context.Call(SET_ATTRIBUTE_BASE_RANK, ped, index, rank);
    }

    private bool WriteAndSync(NativeHandle ped, int who, int skill, Skill desired)
    {
        if (!_vm.Write(who, skill, desired, out var old)) return false;
        var c = _characters[who];
        c.Skills[skill] = desired;
        if (c.Locked[skill] != null) c.Locked[skill] = desired;
        _nextFitness = 0;
        if (old.Level == desired.Level) return true;

        SyncStat(who, skill, desired.Level);
        int id = CharacterId(who);
        if (id < 0) return true;
        if (skill == 0 && Stat(id, Attributes.Muscle) is >= 0 and <= 100)
        {
            // Jason: 40/60/80/100. Lucia: 40/60/80/90, then 100 at the special level.
            int[] muscle = [40, 60, 80, who == 0 ? 100 : 90, 100];
            WriteAttribute(ped, who, id, Attributes.Muscle, muscle[desired.Level]);
        }
        // +10 max health or stamina per regular level. Focus gives nothing.
        int steps = skill == 2 ? 0 : Math.Min(desired.Level, 3) - Math.Min(old.Level, 3);
        int attribute = skill == 0 ? Attributes.MaxHealth : Attributes.MaxStamina;
        int before = steps == 0 ? -1 : Stat(id, attribute);
        if (before >= 1) WriteAttribute(ped, who, id, attribute, before + steps * 10);
        return true;
    }

    private void SyncStat(int who, int skill, int level)
    {
        var stat = new NativeOut<(uint, uint, uint, uint)>((StatPrefix, StatSkills[skill], TrainingVm.Scopes[who], ~0u));
        var current = new NativeOut<long>(-1);
        if (Context.Call(STAT_ID_IS_VALID, stat).Bool && Context.Call(STAT_ID_GET_INT, stat, current).Bool && current.Value != level)
            Context.Call(STAT_ID_SET_INT, stat, level);
    }

    public void Tick(double seconds)
    {
        _clock += seconds;
        string page = _menu.Open ? _menu.CurrentPage : "";
        int watch = page == "self_training" ? 3 : page == "self_training_jason" ? 1 : page == "self_training_lucia" ? 2 : 0;
        int locked = 0;
        for (int who = 0; who < 2; ++who)
            if (Array.Exists(_characters[who].Locked, l => l != null)) locked |= 1 << who;
        int wanted = watch | locked;
        if (wanted == 0 || _clock < _nextPoll) return;

        var ped = _menu.Player();
        bool ready = ped.IsValid && !Context.Call(IS_PLAYER_SWITCH_IN_PROGRESS).Bool && !Context.Call(IS_SCREEN_FADED_OUT).Bool;
        int located = _vm.Poll(_clock, wanted, ready);
        _nextPoll = _clock + ((wanted & ~located) != 0 ? .03 : .5);
        bool fitness = watch != 0 && _clock >= _nextFitness;
        if (fitness) _nextFitness = _clock + .5;

        bool rebuild = false;
        for (int who = 0; who < 2; ++who)
        {
            var c = _characters[who];
            bool found = (located & 1 << who) != 0;
            // The record can change between the poll and this read: stale values are never shown as ready.
            TrainingVm.Record record = default;
            found = found && _vm.Read(who, out record);
            rebuild |= c.Ready != found;
            c.Ready = found;
            if (found)
                for (int skill = 0; skill < 3; ++skill)
                {
                    var current = record.Get(skill);
                    if (c.Locked[skill] is { } target && current != target && WriteAndSync(ped, who, skill, target))
                        current = target;
                    c.Skills[skill] = current;
                }
            if (!fitness || (watch & 1 << who) == 0) continue;
            int id = CharacterId(who);
            c.Fitness = id < 0 ? [-1, -1, -1, -1] : FitnessIndices.Select(index => Stat(id, index)).ToArray();
            bool playing = Playing(who);
            rebuild |= c.Playing != playing;
            c.Playing = playing;
            c.Health = playing && ped.IsValid ? Context.Call(GET_ENTITY_HEALTH, ped).Int32 : -1;
            c.MaxHealth = playing && ped.IsValid ? Context.Call(GET_ENTITY_MAX_HEALTH, ped, false).Int32 : -1;
        }
        // Rows depend on what has been found.
        if (rebuild || page != _shown) _menu.Refresh();
        _shown = page;
    }

    public void Restore()
    {
        foreach (var c in _characters) Array.Clear(c.Locked);
        _vm.Forget();
    }
}
