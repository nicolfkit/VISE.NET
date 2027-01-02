using System.Text.Json;
using Vise;
using ViseMenu.Data;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Self;

internal sealed class CriminalProfile : IMenuArea
{
    private const uint KeyJason = 0x257E5BAC, KeyLucia = 0x2FE5AF54;
    private const int Irredeemable = 4, ConditionNone = 0, ConditionIrredeemable = 3;
    private const string FileName = "criminal-profile.json";
    private static readonly string[] Tiers = ["Professional", "Hardened", "Violent", "Psycho", "Irredeemable"];
    private static readonly string[] Characters = ["Current Protagonist", "Jason", "Lucia"];
    private static readonly float[] TierValues = [0, -26, -56, -85];
    private static readonly int[] TierLevels = [7, 5, 4, 2];

    private readonly record struct Reading(float Value, int Level, int Condition);
    private readonly record struct Change(bool SetCondition, int Condition, int Delta, float Target)
    {
        internal bool HasWork => SetCondition || Delta != 0;
    }
    private readonly record struct LockState(uint Key, float Value, int Condition);

    private Menu _menu = null!;
    private ViseContext Context => _menu.Context;
    private int _character, _targetTier;
    private Reading? _reading;
    private uint _key;
    private LockState? _lock;
    private (uint Key, float Before, float Target)? _verify;
    private double _refresh, _lockAge;

    private static string NameOf(uint key) => key == KeyJason ? "Jason" : key == KeyLucia ? "Lucia" : "";
    private static float Clamp(float v) => float.IsFinite(v) ? Math.Clamp(v, -100, 10) : 0;

    private static int Tier(Reading r)
    {
        if (r.Condition == ConditionIrredeemable) return Irredeemable;
        int level = Array.IndexOf(TierLevels, r.Level);
        return level >= 0 ? level : r.Value > -11 ? 0 : r.Value > -41 ? 1 : r.Value > -71 ? 2 : 3;
    }

    private static string Describe(Reading r) => $"{Tiers[Tier(r)]} ({r.Value:0})";

    private static int Delta(float current, float target) =>
        (int)MathF.Round(Math.Clamp(Clamp(target) - Clamp(current), -110, 110), MidpointRounding.AwayFromZero);

    public void Register(Menu menu)
    {
        _menu = menu;
        _lock = menu.Store.Read<LockState?>(FileName, Parse, null);
        menu.Dynamic("self_criminal_profile", "CRIMINAL PROFILE", (page, _) => Build(page));
    }

    private static LockState? Parse(JsonElement root)
    {
        JsonStore.Only(root, "key", "value", "condition");
        return root.EnumerateObject().Any()
            ? new(root.GetProperty("key").GetUInt32(), root.GetProperty("value").GetSingle(),
                root.GetProperty("condition").GetInt32())
            : null;
    }

    private void Save()
    {
        if (!_menu.Store.Write(FileName, json =>
            {
                json.WriteStartObject();
                if (_lock is { } l)
                {
                    json.WriteNumber("key", l.Key);
                    json.WriteNumber("value", l.Value);
                    json.WriteNumber("condition", l.Condition);
                }
                json.WriteEndObject();
            }))
            _menu.Toast("Could not save the Criminal Profile lock");
    }

    private void Build(Page page)
    {
        page.Section("CHARACTER");
        page.Choice("Character", "Whose Criminal Profile to read and change: the protagonist you control now, Jason, or Lucia.",
            Characters, () => _character, v =>
            {
                _character = v;
                _reading = null;
                if (_verify == null) _refresh = 0;
            });
        string who = NameOf(_key);
        page.Live(who.Length > 0 ? $"Current Profile ({who})" : "Current Profile",
            "The tier and score the game has now (score -100 Psycho .. +10 Professional; Irredeemable is a separate condition). Refreshes every second while the menu is open.",
            () => _reading is { } r ? Describe(r) : _key == 0 && _character == 0 ? "No story protagonist" : "Reading...",
            () => { if (_verify == null) _refresh = 0; });
        page.Section("CHANGE PROFILE");
        page.Choice("Target Profile",
            "Professional (score 0), Hardened (-26), Violent (-56), Psycho (-85), or Irredeemable (condition 3, score kept). Press Apply to set it.",
            Tiers, () => _targetTier, v => _targetTier = v);
        page.Action("Apply Target Profile",
            "Moves the score to the target tier through PLAYER::_ADD_STORY_CHARACTER_TEMPERAMENT_DELTA (delta = target - current) and sets or clears the Irredeemable condition (unconfirmed on 1.0.2.1).",
            Apply, badge: "APPLY");
        page.Action("Warning: Changes Your Story Save",
            "The Criminal Profile is story progress: the next save (or autosave) keeps what you apply here. The pause menu and the check-in screen follow it.",
            () => { }, badge: "!");
        page.Toggle("Lock Profile",
            "Keeps this character's score and condition where they are now (or where Apply sets them): checked every 3 seconds and put back through the delta native when the game moves them. Saved with the menu profile and put back after a restart.",
            () => _lock != null, SetLock);
    }

    private uint Resolve(NativeHandle ped)
    {
        if (_character != 0) return _character == 1 ? KeyJason : KeyLucia;
        uint hash = 0;
        if (ped.IsValid)
        {
            var character = Context.Call(PERSCHAR_GET_INDEX_FROM_PED, ped).Handle;
            if (character.IsValid) hash = Context.Call(PERSCHAR_GET_INFO_HASH, character).UInt32;
            if (hash == 0) hash = StoryModel(Context.Call(GET_ENTITY_MODEL, ped).Low);
        }
        if (hash == 0) hash = Context.Call(GET_PLAYER_CHARACTER_HASH, 0).UInt32;
        return hash == ProtagonistSwitch.Jason ? KeyJason : hash == ProtagonistSwitch.Lucia ? KeyLucia : 0;
    }

    private static uint StoryModel(ulong model)
    {
        if (model == 0xB7431D4F0C0A634F) return ProtagonistSwitch.Jason;
        if (model == 0xA6B910D64A400959) return ProtagonistSwitch.Lucia;
        return Catalogs.PedCatalog.FirstOrDefault(p => p.ModelHash64 == model).Name switch
        {
            "player_story000_00" => ProtagonistSwitch.Jason,
            "player_story001_00" => ProtagonistSwitch.Lucia,
            _ => 0
        };
    }

    private bool Read(uint key, out Reading reading)
    {
        reading = default;
        if (key == 0) return false;
        var value = Context.Call(GET_STORY_CHAR_TEMPERAMENT_VALUE, unchecked((int)key));
        if (!value.Ok || value.Count < 1 || !float.IsFinite(value.Float)) return false;
        reading = new(value.Float, Context.Call(GET_STORY_CHAR_TEMPERAMENT_LEVEL, key).Int32,
            Context.Call(GET_STORY_CHAR_TEMPERAMENT_CONDITION, key).Int32);
        return true;
    }

    private void Run(uint key, float current, Change change)
    {
        if (change.SetCondition)
            Context.Call(SET_STORY_CHAR_TEMPERAMENT_CONDITION, unchecked((int)key), change.Condition);
        if (change.Delta == 0) return;
        Context.Call(ADD_STORY_CHAR_TEMPERAMENT_DELTA, unchecked((int)key), change.Delta, 0f);
        _verify = (key, current, change.Target);
        _refresh = 1;
    }

    private void Apply()
    {
        uint key = Resolve(_menu.Player());
        if (key == 0)
        {
            _menu.Toast("Criminal Profile: no story protagonist (Jason or Lucia) to change");
            return;
        }
        if (!Read(key, out var now))
        {
            _menu.Toast("Criminal Profile: the game did not answer (natives unavailable)");
            return;
        }
        string name = NameOf(key), tier = Tiers[_targetTier];
        Change change = _targetTier == Irredeemable
            ? new(now.Condition != ConditionIrredeemable, ConditionIrredeemable, 0, Clamp(now.Value))
            : new(now.Condition != ConditionNone, ConditionNone, Delta(now.Value, TierValues[_targetTier]), TierValues[_targetTier]);
        if (!change.HasWork)
        {
            _menu.Toast($"{name} is already {tier}");
            return;
        }
        Run(key, now.Value, change);
        if (_lock is { } l && l.Key == key)
        {
            _lock = new(key, change.Target, change.Condition);
            Save();
        }
        if (_verify == null) _refresh = 0;
        _menu.Toast($"{name}'s Criminal Profile set to {tier} (story save)");
    }

    private void SetLock(bool on)
    {
        if (!on)
        {
            _lock = null;
            Save();
            return;
        }
        uint key = Resolve(_menu.Player());
        if (!Read(key, out var now))
        {
            _menu.Toast("Criminal Profile: nothing to lock (no story protagonist or natives unavailable)");
            return;
        }
        _lock = new(key, now.Value, now.Condition);
        _lockAge = 0;
        Save();
        _menu.Toast($"{NameOf(key)}'s Criminal Profile locked on {Describe(now)}");
    }

    public void Tick(double seconds)
    {
        _lockAge += seconds;
        if ((_refresh -= seconds) > 0) return;
        _refresh = 1;
        bool visible = _menu.Open && _menu.CurrentPage == "self_criminal_profile";
        if (!visible && _lock == null && _verify == null) return;
        if (!_menu.GameplayReady()) return;

        if (_verify is { } v)
        {
            // A delta that left the score where it was is finished by the direct value setter.
            if (Read(v.Key, out var now) && MathF.Abs(now.Value - v.Before) < .5f && MathF.Abs(now.Value - v.Target) >= .5f)
                Context.Call(SET_STORY_CHAR_TEMPERAMENT_VALUE, v.Key, v.Target);
            _verify = null;
        }
        else if (_lock is { } l && _lockAge >= 3)
        {
            _lockAge = 0;
            if (Read(l.Key, out var now) && float.IsFinite(l.Value))
                Run(l.Key, now.Value, new(now.Condition != l.Condition, l.Condition,
                    MathF.Abs(Clamp(now.Value) - Clamp(l.Value)) >= .5f ? Delta(now.Value, l.Value) : 0, Clamp(l.Value)));
        }
        if (!visible) return;
        uint key = Resolve(_menu.Player());
        bool renamed = key != _key;
        _key = key;
        _reading = Read(key, out var current) ? current : null;
        if (renamed) _menu.Refresh();
    }
}
