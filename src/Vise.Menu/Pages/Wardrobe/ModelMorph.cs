// VISE 2b9fe256 trainer.cpp model changer, protagonist restore and save_protection.cpp (letilav0, MIT).
using System.Numerics;
using System.Runtime.CompilerServices;
using Vise;
using ViseMenu.Framework;
using ViseMenu.Pages.Npcs;
using ViseMenu.Previews;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Wardrobe;

// Morphs the player into another ped and keeps the story protagonist parked until restored.
internal sealed class ModelMorph : IMenuArea
{
    private const uint Jason = ProtagonistSwitch.Jason, Lucia = ProtagonistSwitch.Lucia;
    private const ulong IsSaveInProgress = 0xF5B05E48C919637E, SaveWriteCount = 0x5649534553544F04;
    private const string SettingsFile = "modelchanger.json";
    private static readonly ConditionalWeakTable<Menu, ModelMorph> Instances = new();

    private Menu _menu = null!;
    private ModelSpawn _spawn = null!;
    private ViseContext C => _menu.Context;

    private readonly HashSet<NativeHandle> _temps = [];
    private NativeHandle _original, _new, _old, _vehicle, _source;
    private uint _originalCharacter;
    private ulong _originalModel;
    private bool _hidden, _switching, _protect = true, _copy;
    private int _seat = -2;
    private double _elapsed;
    private string _label = "";
    // The protagonist's personality, and the worn ped's own kind and relationship group.
    private uint _personality, _relationship;
    private bool _human;
    private ulong? _writes;
    private bool _warnedSave;

    internal static ModelMorph Of(Menu menu) => Instances.TryGetValue(menu, out var found)
        ? found : throw new InvalidOperationException("ModelMorph is not registered.");

    // The protagonist ped kept while another body is worn.
    internal static NativeHandle Original(Menu menu) => Instances.TryGetValue(menu, out var morph) ? morph._original : default;
    internal NativeHandle Preserved => _original;

    public void Register(Menu menu)
    {
        _menu = menu;
        Instances.Add(menu, this);
        _spawn = new(menu);
        menu.OnHandoff(HandOver, Recover);
        _protect = menu.Store.Read(SettingsFile, root =>
        {
            JsonStore.Only(root, "save_protection");
            return root.GetProperty("save_protection").GetBoolean();
        }, true);
    }

    internal bool Protect
    {
        get => _protect;
        set
        {
            _protect = value;
            if (!_menu.Store.Write(SettingsFile, json =>
                {
                    json.WriteStartObject();
                    json.WriteBoolean("save_protection", value);
                    json.WriteEndObject();
                }))
                _menu.Toast("Could not save the Save Protection preference");
        }
    }

    private bool BlockedBySave => _protect && C.Call(IsSaveInProgress).Bool;

    private static uint CharacterFor(ulong model) =>
        model == 0xB7431D4F0C0A634F || model == TextureStore.Name64("player_story000_00") ? Jason
        : model == 0xA6B910D64A400959 || model == TextureStore.Name64("player_story001_00") ? Lucia : 0;

    private uint CurrentCharacter() => C.Call(GET_PLAYER_CHARACTER_HASH, 0).UInt32;

    private int Seat(NativeHandle ped, NativeHandle vehicle)
    {
        if (!vehicle.IsValid) return -2;
        for (int seat = -1; seat <= 7; seat++)
            if (C.Call(GET_PED_IN_VEHICLE_SEAT, vehicle, seat).Handle == ped) return seat;
        return -1;
    }

    internal void BecomeNearest()
    {
        var player = _menu.Player();
        if (!_menu.Entities.Position(player, out var center)) { _menu.Toast("Local player not ready"); return; }
        var nearby = _menu.Nearby.Peds(player, center, 120, 16);
        if (nearby.Length == 0) { _menu.Toast("No nearby NPC found within 120m"); return; }
        var npc = nearby[0];
        Become(npc.Model, Wardrobe.PedName(npc.Model), npc.Handle, true);
    }

    internal void Become(ulong model, string label, NativeHandle source = default, bool copyOutfit = false)
    {
        if (!_menu.Calls.Available) { _menu.Toast("Model changes need game calls (unavailable)"); return; }
        if (_spawn.Busy || _switching) { _menu.Toast("Model morph already in progress"); return; }
        if (BlockedBySave) { _menu.Toast("Save Protection: wait for the current save to finish"); return; }
        var player = _menu.Player();
        if (!player.IsValid) { _menu.Toast("Local player not ready"); return; }

        // Picking a protagonist restores or switches instead of spawning a second copy.
        uint requested = CharacterFor(model);
        if (_original.IsValid && _hidden)
        {
            ulong saved = _originalModel;
            if (saved == 0 && _menu.Exists(_original)) saved = C.Call(GET_ENTITY_MODEL, _original).Low;
            uint character = _originalCharacter != 0 ? _originalCharacter : CharacterFor(saved);
            if (character == 0) character = CurrentCharacter();
            if (saved != 0 && model == saved || requested != 0 && requested == character)
            {
                if (Restore(true))
                {
                    string name = ProtagonistSwitch.Name(requested != 0 ? requested : character);
                    _menu.Toast(name.Length > 0 ? "Restored " + name : "Restored original protagonist ped");
                    return;
                }
            }
            else if (requested != 0)
            {
                Restore(true);
                _menu.Protagonist.Swap(requested);
                return;
            }
        }
        else if (requested != 0)
        {
            uint current = CurrentCharacter();
            if (current is Jason or Lucia)
            {
                if (requested == current) _menu.Toast("Already playing as " + ProtagonistSwitch.Name(current));
                else _menu.Protagonist.Swap(requested);
                return;
            }
            if (C.Call(GET_ENTITY_MODEL, player).Low == model)
            {
                _menu.Toast("Already playing as " + ProtagonistSwitch.Name(requested));
                return;
            }
        }

        if (!C.Call(IS_MODEL_VALID, model).Bool || !C.Call(IS_MODEL_A_PED, model).Bool)
        {
            _menu.Toast("Invalid or unshipped ped model: " + label);
            return;
        }
        (_label, _source, _copy) = (label, source, copyOutfit);
        _menu.Toast($"Loading ped model {label}...");
        _spawn.Start(model,
            () => _menu.Ahead(_menu.Entities.Vehicle(_menu.Player()).IsValid ? 3 : 1.5f, out var at, out float heading)
                ? new(EntityKind.Ped, model, at, heading) : null,
            Spawned,
            state => _menu.Toast(ModelSpawn.Failure(_menu, "Ped", label, state)));
    }

    private void Spawned(NativeHandle ped)
    {
        var old = _menu.Player();
        if (ped == old)
        {
            _menu.Toast("Ped spawn returned active player ped: " + _label);
            return;
        }
        if (!old.IsValid)
        {
            DeletePed(ped);
            _menu.Toast("Ped spawn failed: local player not ready");
            return;
        }
        // Immobilise it for the handover, so that a hostile animal cannot bite the player.
        C.Call(FREEZE_ENTITY_POSITION, ped, true);
        C.Call(SET_ENTITY_COLLISION, ped, false, false, false);
        C.Call(CLEAR_PED_TASKS_IMMEDIATELY, ped, false, false);
        _menu.Calls.SetVisible(ped, true);
        C.Call(SET_ENTITY_AS_MISSION_ENTITY, ped, true, true);
        if (_copy) Outfits.Of(_menu).Copy(_source, ped);
        if (BlockedBySave)
        {
            DeletePed(ped);
            _menu.Toast("Save Protection: wait for the current save to finish");
            return;
        }

        _old = old;
        _vehicle = _menu.Entities.Vehicle(old);
        _seat = Seat(old, _vehicle);
        // The story protagonist is preserved, never deleted.
        if (!_temps.Contains(old) && !_original.IsValid)
        {
            _original = old;
            _originalModel = C.Call(GET_ENTITY_MODEL, old).Low;
            _originalCharacter = CurrentCharacter() is var c && c is Jason or Lucia ? c : CharacterFor(_originalModel);
        }
        if (_personality == 0 && _menu.Exists(_original))
            _personality = C.Call(GET_PED_PERSONALITY, _original).UInt32;
        _human = C.Call(IS_PED_HUMAN, ped).Bool;
        // Others keep treating this body as what it was.
        _relationship = _menu.Exists(_source) ? C.Call(GET_PED_RELATIONSHIP_GROUP_HASH, _source).UInt32 : 0;
        if (_relationship == 0) _relationship = C.Call(GET_PED_RELATIONSHIP_GROUP_HASH, ped).UInt32;
        if (_relationship == 0) _relationship = C.Call(GET_PED_RELATIONSHIP_GROUP_DEFAULT, ped).UInt32;
        KeepPlayerMoves(ped);
        // The NPC's own tasks are dropped so that the player's combat controls take over.
        if (!C.Call(CHANGE_PLAYER_TO_PED, 0, ped, false, false, false).Bool)
        {
            DeletePed(ped);
            if (_temps.Count == 0 && _original == old) Forget();
            _menu.Toast("Model morph rejected by engine: " + _label);
            return;
        }
        _new = ped;
        _switching = true;
        _elapsed = 0;
    }

    private void Settle(double seconds)
    {
        _elapsed += seconds;
        if (_menu.Player() != _new)
        {
            if (_elapsed <= 4) return;
            _switching = false;
            DeletePed(_new);
            _new = default;
            _menu.Toast("Player switch did not settle for: " + _label);
            return;
        }
        _switching = false;
        Vector3 position = default;
        float heading = 0;
        bool placed = _menu.Entities.Position(_old, out position);
        if (placed) heading = _menu.Entities.Heading(_old);
        if (_old != _new && _menu.Exists(_old))
        {
            if (_old == _original)
            {
                Park(_old);
                _hidden = true;
            }
            else
            {
                _temps.Remove(_old);
                DeletePed(_old);
            }
        }
        if (_new != _original) _temps.Add(_new);
        if (_seat >= -1 && _menu.Exists(_vehicle)) C.Call(TASK_WARP_PED_INTO_VEHICLE, _new, _vehicle, _seat);
        else if (placed) C.Call(SET_ENTITY_COORDS_HEADING_NO_OFF, _new, position, heading, false, false, 0f);
        Unlock(_new);
        C.Call(FREEZE_ENTITY_POSITION, _new, false);
        C.Call(SET_ENTITY_COLLISION, _new, true, true, false);
        C.Call(SET_ENTITY_DYNAMIC, _new, true);
        C.Call(SET_ENTITY_HAS_GRAVITY, _new, true);
        _menu.Calls.SetVisible(_new, true);
        if (_new != _original) AfterMorph(_new);
        _new = default;
        _warnedSave = false;
        _writes = null;
        _menu.Toast($"Morphed into {_label}" + (_protect ? ". Restore your protagonist before saving." : ""));
        _menu.Refresh();
    }

    // A human body gets the protagonist's personality, so that holding guns and fighting look as before.
    private void KeepPlayerMoves(NativeHandle ped)
    {
        if (_human && _personality != 0 && _menu.Calls.OverridePersonality(ped, _personality) != TaskResult.Complete)
            C.Call(SET_PED_PERSONALITY, ped, _personality);
    }

    private void AfterMorph(NativeHandle ped)
    {
        const uint PlayerGroup = 0x6F0783F5;
        const int DisableMelee = 25, KeepGroup = 31, BlockWeaponSwitching = 197;
        if (_human)
        {
            KeepPlayerMoves(ped);
            C.Call(SET_PED_CONFIG_FLAG, ped, DisableMelee, false);
            C.Call(SET_PED_CONFIG_FLAG, ped, BlockWeaponSwitching, false);
            C.Call(CLEAR_PED_MELEE_ACTION_DISABLE_FLAGS, ped, ulong.MaxValue);
            C.Call(SET_PED_FLEE_ATTRIBUTES, ped, 0, false);
        }
        if (_relationship == 0 || _relationship == PlayerGroup) return;
        C.Call(SET_PED_RELATIONSHIP_GROUP_HASH, ped, _relationship);
        C.Call(SET_PED_RELATIONSHIP_GROUP_DEFAULT, ped, _relationship);
        C.Call(SET_PED_CONFIG_FLAG, ped, KeepGroup, true);
    }

    // Drops freeze and collision locks left by script threads.
    private void Unlock(NativeHandle ped)
    {
        int thread = C.Call(GET_ID_OF_THIS_THREAD).Int32;
        _menu.Calls.ClearPedLock(ped, PedLockKind.Freeze, false, 0, thread);
        _menu.Calls.ClearPedLock(ped, PedLockKind.Collision, false, 0, thread);
    }

    private void Park(NativeHandle ped)
    {
        C.Call(CLEAR_PED_TASKS_IMMEDIATELY, ped, false, false);
        C.Call(SET_BLOCKING_OF_NON_TEMPORARY_EVENTS, ped, true);
        C.Call(FREEZE_ENTITY_POSITION, ped, true);
        C.Call(SET_ENTITY_INVINCIBLE, ped, true);
        C.Call(SET_ENTITY_COLLISION, ped, false, false, false);
        _menu.Calls.SetVisible(ped, false);
        C.Call(SET_ENTITY_VISIBLE, ped, false);
    }

    internal void Unpark(NativeHandle ped)
    {
        Unlock(ped);
        C.Call(SET_BLOCKING_OF_NON_TEMPORARY_EVENTS, ped, false);
        C.Call(FREEZE_ENTITY_POSITION, ped, false);
        C.Call(SET_ENTITY_INVINCIBLE, ped, false);
        C.Call(SET_ENTITY_COLLISION, ped, true, true, false);
        C.Call(SET_ENTITY_DYNAMIC, ped, true);
        C.Call(SET_ENTITY_HAS_GRAVITY, ped, true);
        C.Call(RESET_ENTITY_ALPHA, ped);
        _menu.Calls.SetVisible(ped, true);
        C.Call(SET_ENTITY_VISIBLE, ped, true);
        C.Call(SET_ENTITY_VISIBLE_REAL, ped, true, true);
        C.Call(SET_PLAYER_CONTROL, 0, true, 0);
    }

    private void DeletePed(NativeHandle ped)
    {
        if (!_menu.Exists(ped)) return;
        C.Call(CLEAR_PED_TASKS_IMMEDIATELY, ped, false, false);
        C.Call(SET_BLOCKING_OF_NON_TEMPORARY_EVENTS, ped, true);
        C.Call(FREEZE_ENTITY_POSITION, ped, true);
        C.Call(SET_ENTITY_INVINCIBLE, ped, true);
        if (!_menu.Entities.DeleteNow(ped, DELETE_PED)) C.Call(DELETE_ENTITY_DEFERRED, ped);
    }

    private void Forget()
    {
        _original = default;
        _originalModel = 0;
        _originalCharacter = 0;
        _personality = 0;
        _hidden = false;
    }

    private NativeHandle CharacterPed(uint hash)
    {
        var index = C.Call(QUERY_PERSCHAR_INDEX_FROM_HASH, hash).Handle;
        if (!index.IsValid || !C.Call(PERSCHAR_IS_PERSISTENT_CHAR_VALID, index).Bool) return default;
        var ped = C.Call(GET_PERSCHAR_PED_INDEX, index).Handle;
        if (_menu.Exists(ped)) return ped;
        C.Call(PERSCHAR_FORCE_SPAWN, index);
        return C.Call(GET_PERSCHAR_PED_INDEX, index).Handle;
    }

    // Back to the story protagonist, from a morph or from any other non-story model.
    internal bool Restore(bool quiet)
    {
        bool Say(string text, bool result)
        {
            if (!quiet) _menu.Toast(text);
            return result;
        }
        var current = _menu.Player();
        if (!_menu.Entities.Position(current, out var position)) return Say("Player unavailable. Wait before saving.", false);
        bool morph = _temps.Contains(current) || _new == current;
        bool story = _menu.StoryModel(C.Call(GET_ENTITY_MODEL, current).Low);
        if (_original.IsValid && current != _original && !morph)
        {
            if (!story) return Say("Current player model changed outside Model Changer", false);
            // The story switched protagonists itself: only the disguise is cleaned up.
            foreach (var temp in _temps) DeletePed(temp);
            _temps.Clear();
            Forget();
            return Say("Already playing as a story protagonist", true);
        }
        if (!_menu.Exists(_original))
        {
            NativeHandle recovered = default;
            uint character = 0;
            if (morph || !story)
                foreach (uint hash in new[] { _originalCharacter, CurrentCharacter(), Jason, Lucia })
                {
                    if (hash is not (Jason or Lucia)) continue;
                    var ped = CharacterPed(hash);
                    if (ped != current && _menu.Exists(ped))
                    {
                        (recovered, character) = (ped, hash);
                        break;
                    }
                }
            if (!recovered.IsValid)
            {
                Forget();
                if (morph) return Say("Original protagonist is unavailable. Restore a story character before saving.", false);
                return story ? Say("Already on story protagonist ped", true) : Say("Original protagonist ped unavailable", false);
            }
            (_original, _originalCharacter, _originalModel) = (recovered, character, C.Call(GET_ENTITY_MODEL, recovered).Low);
        }
        if (current == _original)
        {
            if (_hidden) Unpark(_original);
            _hidden = false;
            return Say("Already on original protagonist ped", true);
        }

        float heading = _menu.Entities.Heading(current);
        var vehicle = _menu.Entities.Vehicle(current);
        int seat = Seat(current, vehicle);
        var original = _original;
        Unpark(original);
        _hidden = false;
        C.Call(SET_ENTITY_COORDS_HEADING_NO_OFF, original, position, float.IsFinite(heading) ? heading : 0, false, false, 0f);
        if (!C.Call(CHANGE_PLAYER_TO_PED, 0, original, true, false, false).Bool)
        {
            Park(original);
            _hidden = true;
            return Say("Failed to switch back to original protagonist ped", false);
        }
        if (seat >= -1 && _menu.Exists(vehicle)) C.Call(TASK_WARP_PED_INTO_VEHICLE, original, vehicle, seat);
        if (morph && _menu.Player() != current)
        {
            _temps.Remove(current);
            DeletePed(current);
        }
        Forget();
        return Say("Restored original protagonist ped", true);
    }

    internal void RestoreCommand()
    {
        if (_spawn.Busy || _switching) _menu.Toast("Wait for the current model change to finish");
        else Restore(false);
    }

    public void Tick(double seconds)
    {
        _spawn.Tick(seconds);
        if (_switching) Settle(seconds);
        if (_temps.Count == 0 || !_protect) return;
        // A story save written while disguised keeps the wrong body.
        var writes = C.Call(SaveWriteCount);
        if (!writes.Ok || writes.Count < 1) return;
        ulong count = writes.Low;
        if (_writes is { } before && before != count && !_warnedSave && _temps.Contains(_menu.Player()))
        {
            _warnedSave = true;
            _menu.Toast("Saved while disguised: restore your protagonist and save again");
        }
        _writes = count;
    }

    public void Restore()
    {
        _spawn.Cancel();
        if (_switching && (!C.CanInvokeNatives || _menu.Player() == _new)) _temps.Add(_new);
        else if (_switching) DeletePed(_new);
        _switching = false;
        // Without a tick, or when the switch back fails, everything is kept for the next instance.
        if (C.CanInvokeNatives && (!_original.IsValid || Restore(true))) Discard();
        Instances.Remove(_menu);
    }

    // Deletes the bodies worn before and forgets the protagonist, which is the player again.
    private void Discard()
    {
        var player = _menu.Player();
        foreach (var temp in _temps)
            if (temp != player && temp != _original) DeletePed(temp);
        _temps.Clear();
        Forget();
    }

    private void HandOver(Dictionary<string, ulong[]> state)
    {
        if (!_original.IsValid && _temps.Count == 0) return;
        Menu.Record(state, "morph.original", _original);
        state["morph.worn"] = [_originalModel, _originalCharacter, _personality, _hidden ? 1UL : 0];
        state["morph.temps"] = _temps.SelectMany(t => new[] { t.Low, t.High }).ToArray();
    }

    private void Recover(IReadOnlyDictionary<string, ulong[]> state)
    {
        if (!state.TryGetValue("morph.worn", out var worn) || !state.TryGetValue("morph.temps", out var temps)) return;
        _original = Menu.Recorded(state, "morph.original");
        (_originalModel, _originalCharacter, _personality, _hidden) =
            (worn[0], (uint)worn[1], (uint)worn[2], worn[3] != 0);
        for (int i = 0; i + 1 < temps.Length; i += 2) _temps.Add(new(temps[i], temps[i + 1]));
        if (!_original.IsValid || Restore(true)) Discard();
    }
}
