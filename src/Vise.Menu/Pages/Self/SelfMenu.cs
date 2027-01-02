using System.Numerics;
using Vise;
using ViseMenu.Data;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Self;

internal sealed partial class SelfArea : IMenuArea
{
    private const int NoCriticalHits = 209, DrownsInWater = 211, InfiniteStaminaFlag = 540;
    private const uint ProofBullet = 1, ProofFire = 2, ProofExplosion = 4, ProofMelee = 0x10;

    private Menu _menu = null!;
    private Motion _motion = null!;
    private ViseContext Context => _menu.Context;

    private bool _infiniteHealth, _bulletproof, _fireproof, _explosionproof, _meleeproof,
        _noCritical, _noRagdoll, _invisible, _noGravity, _infiniteStamina, _sprintIndoors,
        _noRestricted, _neverDrown, _infiniteBreath;

    // Kept in Preferences: saved across launches, or shared with loadouts.
    private bool GodMode => !_menu.Restoring && _menu.Settings.GodMode;
    private bool InfiniteFocus => !_menu.Restoring && _menu.Settings.InfiniteFocus;
    private bool SuperJump => !_menu.Restoring && _menu.Settings.SuperJump;
    private float FastRun => _menu.Restoring ? 1 : _menu.Settings.FastRun;

    // The ped each applied effect is on, so that it can be undone after a ped swap.
    private NativeHandle _godPed, _proofPed, _critPed, _ragdollPed, _invisiblePed, _staminaPed, _drownPed,
        _gravityPed, _fastPed, _sprintPed;
    private bool _falling, _ragdolled, _actionBeforeFall;
    // Fast Run: whether the game calls were told it is on, and whether the scripted fallback is applied.
    private bool _fastCalls, _fastScripted;
    private double _focusAge, _breathAge, _blockingAge = 1, _jumpCooldown;
    private float _previousVelocityZ;
    private bool _previousSpace = true;

    public void Register(Menu menu)
    {
        _menu = menu;
        _motion = Motion.Of(menu);
        _motion.StopNoclip = () => SetNoclip(false, quiet: true);
        menu.OnHandoff(HandOver, Recover);
        var page = menu.Root(10, "self", "SELF MENU", "Self Menu", "Protagonist, protection, movement and recovery.");

        page.Action("Full Player Reset (Heal + Armor + Clear Wanted + Clean)",
            "One-click full recovery: restores max health, refills all 6 armor zones, clears wanted stars, and cleans blood/wetness.",
            () => menu.WithPlayer(ped =>
            {
                Batch3.HealFull(Context, ped);
                Batch3.RefillArmour(Context, ped);
                Context.Call(CLEAR_PLAYER_WANTED_LEVEL, ped);
                Clean(ped);
                menu.Toast("Full Player Reset complete (Healed, Armored, Wanted Cleared, Cleaned)");
            }), badge: "RESET");
        page.Submenu("Protagonist (Jason <-> Lucia)",
            "Safe 1.0.2.1 Path A protagonist switcher (_CHANGE_PLAYER_TO_PED) and PersChar status.", "self_protagonist");
        page.Submenu("Criminal Profile",
            "Read and set Jason's or Lucia's story Criminal Profile (Professional .. Irredeemable), with an optional Lock.",
            "self_criminal_profile");
        page.Submenu("Jason & Lucia Relationship",
            "Read and set the Jason & Lucia relationship value (0-100), tier, and level lock. Changes your story save. (unconfirmed on 1.0.2.1)",
            "self_relationship");
        page.Submenu("Bodyguards & Companions",
            "Verified 1.0.2.1 16B CPedGroup bodyguards: recruit partner, spawn, teleport, heal, formation, dismiss.",
            "self_bodyguards");
        page.Link("Scenarios & Emotes",
            "Play any of 742 live-registry-verified 1.0.2.1 NPC scenarios (TASK_START_SCENARIO_IN_PLACE_HASH) with '/' search.",
            "self_scenarios", () => Catalogs.ScenarioCatalog.Count.ToString());
        page.Link("Animation Player",
            "Curated 1.0.2.1 ped animations, favorites, '/' search, and custom REQUEST_ANIM_DICT + PLAY_ENTITY_SCRIPTED_ANIM player.",
            "self_animations", () =>
            {
                int favorites = menu.Favorites.Items("animations").Count;
                return Catalogs.CuratedAnimPresets.Count + (favorites > 0 ? $" | {favorites} fav" : "");
            });
        page.Submenu("Protagonist Core Stats",
            "Verified 1.0.2.1 health, stamina, focus, 6-zone armor, breath, core boosts, and ATTRIBUTE base ranks.",
            "self_core_stats");
        page.Submenu("Training & Fitness",
            "Jason & Lucia Strength/Cardio/Focus levels, workouts, points, locks, Max Out, and Max Health/Stamina/Muscle/Weight.",
            "self_training");

        page.Toggle("God Mode", "Protects the player and lets them recover from falls normally.", () => GodMode, v =>
        {
            menu.Settings.GodMode = v;
            menu.Toast(v ? "God Mode ON" : "God Mode OFF");
        });
        page.Toggle("Infinite Health", "Automatically restores health to maximum every tick.",
            () => _infiniteHealth, v => _infiniteHealth = v);
        page.Toggle("Bulletproof", "Immunity to bullet damage via SET_ENTITY_PROOFS.", () => _bulletproof, v => _bulletproof = v);
        page.Toggle("Fireproof", "Immunity to fire damage via SET_ENTITY_PROOFS.", () => _fireproof, v => _fireproof = v);
        page.Toggle("Explosionproof", "Immunity to explosions via SET_ENTITY_PROOFS.",
            () => _explosionproof, v => _explosionproof = v);
        page.Toggle("Meleeproof", "Immunity to melee attacks via SET_ENTITY_PROOFS.", () => _meleeproof, v => _meleeproof = v);
        page.Toggle("No Critical Hits", "Immunity to headshots and critical hits (PCF_NoCriticalHits=209).",
            () => _noCritical, v => _noCritical = v);
        page.Toggle("No Ragdoll",
            "Prevents ragdoll and player-impact knockdown (SET_PED_CAN_RAGDOLL + SET_PED_CAN_RAGDOLL_FROM_PLAYER_IMPACT).",
            () => _noRagdoll, v => _noRagdoll = v);
        page.Toggle("Invisible", "Hides ped cleanly via Scarlett's visibility native.", () => _invisible, v =>
        {
            _invisible = v;
            menu.Toast(v ? "Invisibility ON" : "Invisibility OFF");
        });
        page.Toggle("No Gravity", "Disables ped gravity; hold Space on foot to float upward.", () => _noGravity, v =>
        {
            _noGravity = v;
            menu.Toast(v ? "No Gravity ON" : "Gravity restored");
        });
        page.Toggle("Super Jump", "Press Space on foot for a high upward jump impulse.", () => SuperJump, v => menu.Settings.SuperJump = v);
        page.Slider("Fast Run Speed", "Raises movement speed (1.0x to 3.0x).", () => FastRun,
            v => menu.Settings.FastRun = v, 1, 3, .25f, "0.00x");
        page.Toggle("Infinite Stamina",
            "Keeps sprint and swim stamina permanently full (PCF_InfiniteStamina=540 + stamina multipliers).",
            () => _infiniteStamina, v => _infiniteStamina = v);
        page.Toggle("Sprint Indoors",
            "While on foot inside a valid interior, raises the move-blend cap to sprint (SET_PED_MAX_MOVE_BLEND_RATIO 3).",
            () => _sprintIndoors, v => _sprintIndoors = v);
        page.Toggle("No Restricted Areas",
            "Clears ambient blocking spheres once a second (PLAYER::_REMOVE_ALL_AMBIENT_BLOCKING_SPHERES).",
            () => _noRestricted, v => _noRestricted = v);
        page.Toggle("Infinite Focus", "Refills Focus while the current character's special ability is unlocked.",
            () => InfiniteFocus, v => menu.Settings.InfiniteFocus = v);
        page.Toggle("Never Drown", "Disables underwater drowning via PCF_DrownsInWater=211 (false).",
            () => _neverDrown, v => _neverDrown = v);
        page.Toggle("Infinite Breath", "Resets underwater drowning timer continuously.",
            () => _infiniteBreath, v => _infiniteBreath = v);
        page.Toggle("Noclip", "Fly freely with WASD, Space/Ctrl, Shift turbo, Alt slow.",
            () => _motion.Noclip, v => SetNoclip(v));
        RegisterAnimalRows(page);
        menu.AfterRegister(() =>
        {
            if (menu.Build("model_changer") is { } changer) RegisterAnimalRows(changer);
        });
        page.Choice("Flight Keys",
            "Keyboard layout of the noclip and freecam movement keys. Auto follows your Windows keyboard.",
            KeyLayout.Names, () => menu.Settings.FlightKeysIndex, i => menu.Settings.FlightKeys = KeyLayout.Names[i]);
        page.Slider("Noclip Speed", "Base flight speed in meters per second.", () => _noclipSpeed,
            v => _noclipSpeed = v, 5, 150, 5, "0 'm/s'");
        RegisterCashRows(page);
        page.Action("Unstick / Rescue Self", "Unfreezes ped/vehicle, restores collision and clears tasks.", Unstick);
    }

    private void Clean(NativeHandle ped)
    {
        Context.Call(CLEAR_PED_BLOOD_DAMAGE, ped);
        Context.Call(CLEAR_PED_WETNESS, ped);
    }

    private void Unstick()
    {
        _noGravity = false;
        SetNoclip(false, quiet: true);
        var ped = _menu.Player();
        if (ped.IsValid)
        {
            var vehicle = _menu.Entities.Vehicle(ped);
            ReleaseEntity(vehicle.IsValid ? vehicle : ped, ped);
            _gravityPed = default;
            Context.Call(SET_ENTITY_HAS_GRAVITY, ped, true);
            if (vehicle.IsValid)
            {
                Context.Call(SET_VEHICLE_GRAVITY, vehicle, true);
                Context.Call(ACTIVATE_PHYSICS, vehicle);
            }
            Context.Call(CLEAR_PED_TASKS_IMMEDIATELY, ped, false, true);
        }
        _menu.Toast("Player unstuck & restored");
    }

    public void Tick(double seconds)
    {
        _jumpCooldown = Math.Max(0, _jumpCooldown - seconds);
        bool self = GodMode || _infiniteHealth || _bulletproof || _fireproof || _explosionproof || _meleeproof ||
            _noCritical || _noRagdoll || _invisible || _noGravity || SuperJump || FastRun > 1 ||
            _infiniteStamina || _sprintIndoors || _noRestricted || InfiniteFocus || _neverDrown || _infiniteBreath;
        bool cleanup = _godPed.IsValid || _proofPed.IsValid || _critPed.IsValid || _ragdollPed.IsValid ||
            _invisiblePed.IsValid || _staminaPed.IsValid || _drownPed.IsValid || _gravityPed.IsValid ||
            _fastPed.IsValid || _sprintPed.IsValid || _jumpPed.IsValid;
        NativeHandle ped = default;
        if (self || cleanup || NoclipBusy || AnimalsBusy)
            ped = _menu.Player();
        if (ped.IsValid && (self || cleanup))
            ApplyEffects(ped, seconds);
        if (!self)
        {
            _previousSpace = true;
            _previousVelocityZ = 0;
        }
        TickNoclip(ped, seconds);
        TickAnimals(ped, seconds);
    }

    // Switches an effect off on the ped that has it, then on for the current one.
    private void Flag(bool enabled, ref NativeHandle applied, NativeHandle ped, Action<NativeHandle> on,
        Action<NativeHandle> off)
    {
        if (applied.IsValid && (!enabled || applied != ped))
        {
            if (_menu.Exists(applied)) off(applied);
            applied = default;
        }
        if (enabled && ped.IsValid)
        {
            on(ped);
            applied = ped;
        }
    }

    private void ApplyEffects(NativeHandle ped, double seconds)
    {
        ApplyGodMode(ped);
        if (_infiniteHealth)
        {
            int max = Math.Max(200, Context.Call(GET_PED_MAX_HEALTH, ped).Int32);
            if (Context.Call(GET_ENTITY_HEALTH, ped).Int32 < max)
                Context.Call(SET_ENTITY_HEALTH, ped, max, default(NativeHandle), false, false);
        }
        uint proofs = (_bulletproof ? ProofBullet : 0) | (_fireproof ? ProofFire : 0) |
            (_explosionproof ? ProofExplosion : 0) | (_meleeproof ? ProofMelee : 0);
        Flag(proofs != 0, ref _proofPed, ped, p => Context.Call(SET_ENTITY_PROOFS, p, proofs, false),
            p => Context.Call(SET_ENTITY_PROOFS, p, 0u, false));
        Flag(_noCritical, ref _critPed, ped, p => Context.Call(SET_PED_CONFIG_FLAG, p, NoCriticalHits, true),
            p => Context.Call(SET_PED_CONFIG_FLAG, p, NoCriticalHits, false));
        Flag(_noRagdoll, ref _ragdollPed, ped, p => Ragdoll(p, false), p => Ragdoll(p, true));
        Flag(_invisible, ref _invisiblePed, ped, p => Context.Call(SET_ENTITY_ALPHA, p, 0, false), Show);
        bool onFoot = !_menu.Entities.Vehicle(ped).IsValid && !_motion.Noclip && !_motion.Freecam;
        ApplyFastRun(ped, FastRun > 1 && onFoot);

        if (InfiniteFocus && (_focusAge += seconds) >= .25)
        {
            _focusAge = 0;
            if (Context.Call(IS_SPECIAL_ABILITY_ENABLED, ped, 0).Bool &&
                Context.Call(GET_PLAYER_SPECIAL_ABILITY_METER, ped, 0).Float < 99.9f)
                Context.Call(CHANGE_PED_SPECIAL_ABILITY_METER, ped, 0, 100f, true, false);
        }
        Flag(_infiniteStamina, ref _staminaPed, ped, p =>
        {
            Context.Call(SET_PED_CONFIG_FLAG, p, InfiniteStaminaFlag, true);
            Context.Call(RESTORE_PED_STAMINA, p, 1f);
            Stamina(p, 0, 10);
        }, p =>
        {
            Context.Call(SET_PED_CONFIG_FLAG, p, InfiniteStaminaFlag, false);
            Stamina(p, 1, 1);
        });
        Flag(_neverDrown, ref _drownPed, ped, p => Context.Call(SET_PED_CONFIG_FLAG, p, DrownsInWater, false),
            p => Context.Call(SET_PED_CONFIG_FLAG, p, DrownsInWater, true));
        Flag(_sprintIndoors && onFoot && Indoors(ped), ref _sprintPed, ped,
            p => Context.Call(SET_PED_MAX_MOVE_BLEND_RATIO, p, 3f),
            p => Context.Call(CLEAR_PED_MAX_MOVE_BLEND_RATIO, p));
        if (!_noRestricted)
            _blockingAge = 1;
        else if ((_blockingAge += seconds) >= 1)
        {
            _blockingAge = 0;
            Context.Call(REMOVE_ALL_AMBIENT_BLOCKING_SPHERES);
        }
        if (_infiniteBreath && (_breathAge += seconds) >= .25)
        {
            _breathAge = 0;
            Context.Call(REFILL_BREATH, false, 100f);
        }
        ApplyJumping(ped, onFoot, (float)seconds);
    }

    private void ApplyFastRun(NativeHandle ped, bool on)
    {
        if (_fastPed.IsValid && (!on || _fastPed != ped))
        {
            ClearMoveRate(_fastPed);
            _fastPed = default;
            if (!on)
            {
                if (_fastCalls) _menu.Calls.FastRun(false, false, 1);
                _fastCalls = false;
                ResetScripted();
            }
        }
        if (!on || !ped.IsValid) return;
        _fastPed = ped;
        float multiplier = FastRun;
        if (_menu.Calls.Available)
        {
            _fastCalls = true;
            if (_menu.Calls.FastRun(Grounded(ped, out bool moving), moving, multiplier))
            {
                ResetScripted();
                return;
            }
        }
        _fastScripted = true;
        Context.Call(SET_SCRIPTED_PLAYER_MOVE_SPEED_MULTIPLIER, multiplier, false);
        if (_menu.Calls.SetMoveRate(ped, MathF.Min(multiplier, 2), true) != TaskResult.Complete)
            Context.Call(SET_PED_MOVE_RATE_OVERRIDE, ped, MathF.Min(multiplier, 1.15f));
    }

    private bool Grounded(NativeHandle ped, out bool moving)
    {
        var velocity = Context.Call(GET_ENTITY_VELOCITY, ped, -1).Vector;
        bool finite = Entities.Finite(velocity);
        moving = Context.Call(IS_PED_SPRINTING, ped).Bool || Context.Call(IS_PED_RUNNING, ped).Bool ||
            finite && float.Hypot(velocity.X, velocity.Y) > .35f;
        return !Context.Call(IS_PED_FALLING, ped).Bool && !(finite && MathF.Abs(velocity.Z) > 2.2f) &&
            !Context.Call(IS_PED_RAGDOLL, ped).Bool && !Context.Call(IS_PED_SWIMMING, ped).Bool &&
            !Context.Call(IS_ENTITY_DEAD, ped).Bool;
    }

    private void ResetScripted()
    {
        if (!_fastScripted) return;
        _fastScripted = false;
        Context.Call(RESET_SCRIPTED_PLAYER_MOVE_SPEED_MULTIPLIER);
    }

    private void ClearMoveRate(NativeHandle ped)
    {
        if (!_menu.Exists(ped)) return;
        _menu.Calls.SetMoveRate(ped, 1, false);
        Context.Call(CLEAR_PED_MOVE_RATE_OVERRIDE, ped);
    }

    private void Ragdoll(NativeHandle ped, bool allowed)
    {
        Context.Call(SET_PED_CAN_RAGDOLL, ped, allowed);
        Context.Call(SET_PED_CAN_RAGDOLL_FROM_PLAYER_IMPACT, ped, allowed);
    }

    private void Stamina(NativeHandle ped, float depletion, float recharge)
    {
        Context.Call(SET_STAMINA_DEPLETION_MULT, ped, depletion);
        Context.Call(SET_STAMINA_RECHARGE_MULT, ped, recharge);
    }

    private void Show(NativeHandle ped)
    {
        Context.Call(RESET_ENTITY_ALPHA, ped);
        Context.Call(SET_ENTITY_VISIBLE, ped, true);
        Context.Call(RESET_ENTITY_ALPHA, ped);
    }

    private bool Indoors(NativeHandle ped)
    {
        int interior = Context.Call(GET_INTERIOR_FROM_ENTITY, ped).Int32;
        return interior != 0 && Context.Call(IS_VALID_INTERIOR, interior).Bool;
    }

    private void CalmActionMode(NativeHandle ped) =>
        Context.Call(SET_PED_USING_ACTION_MODE, ped, false, -1);

    private bool Aiming() => Context.Call(IS_PLAYER_FREE_AIMING, Context.Call(PLAYER_ID).Int32).Bool;

    private void ApplyGodMode(NativeHandle ped)
    {
        if (!GodMode)
        {
            if (!_godPed.IsValid) return;
            EndGodMode(ped);
            return;
        }
        bool changed = _godPed != ped;
        if (changed)
        {
            if (_menu.Exists(_godPed)) Context.Call(SET_ENTITY_INVINCIBLE, _godPed, false);
            bool before = Context.Call(IS_PED_USING_ACTION_MODE, ped).Bool;
            Context.Call(SET_ENTITY_INVINCIBLE, ped, true);
            if (!before && Context.Call(IS_PED_USING_ACTION_MODE, ped).Bool && !Aiming())
                CalmActionMode(ped);
            _godPed = ped;
            _falling = _ragdolled = false;
            _actionBeforeFall = before;
        }
        bool falling = Context.Call(IS_PED_FALLING, ped).Bool;
        bool ragdoll = Context.Call(IS_PED_RAGDOLL, ped).Bool;
        if (falling || ragdoll)
        {
            _falling |= falling;
            _ragdolled |= ragdoll;
        }
        else if (!changed)
        {
            bool action = Context.Call(IS_PED_USING_ACTION_MODE, ped).Bool;
            if (_falling && _ragdolled && !_actionBeforeFall && action && !Aiming())
            {
                CalmActionMode(ped);
                _actionBeforeFall = false;
            }
            else _actionBeforeFall = action;
            _falling = _ragdolled = false;
        }
    }

    private void EndGodMode(NativeHandle ped)
    {
        if (_godPed != ped && _menu.Exists(_godPed))
        {
            Context.Call(SET_ENTITY_INVINCIBLE, _godPed, false);
            CalmActionMode(_godPed);
        }
        Context.Call(SET_PLAYER_INVINCIBLE, Context.Call(PLAYER_ID).Int32, false);
        if (ped.IsValid)
        {
            Context.Call(SET_ENTITY_INVINCIBLE, ped, false);
            CalmActionMode(ped);
        }
        _godPed = default;
    }

    private NativeHandle _jumpPed;

    // The game can keep the flag, so it is cleared once when Super Jump goes off.
    private void ClearJump()
    {
        if (!_jumpPed.IsValid) return;
        if (_menu.Exists(_jumpPed)) _menu.Calls.ClearResetFlags(_jumpPed, PlayerResetFlags.SuperJump);
        _jumpPed = default;
    }

    private void ApplyJumping(NativeHandle ped, bool onFoot, float seconds)
    {
        Flag(_noGravity, ref _gravityPed, ped, p => Context.Call(SET_ENTITY_HAS_GRAVITY, p, false),
            p => Context.Call(SET_ENTITY_HAS_GRAVITY, p, true));
        // The flag leaves a ped that is no longer the one jumping: swapped, seated or flying.
        if (_jumpPed.IsValid && (_jumpPed != ped || !SuperJump || !onFoot)) ClearJump();
        if (SuperJump && onFoot)
        {
            _menu.Calls.SetResetFlags(ped, PlayerResetFlags.SuperJump);
            _jumpPed = ped;
        }
        if (!_noGravity && !SuperJump) return;
        bool space = !_menu.Typing() && Context.IsKeyDown(32);
        var velocity = Context.Call(GET_ENTITY_VELOCITY, ped, -1).Vector;
        if (!Entities.Finite(velocity)) return;
        if (_noGravity && onFoot && space)
        {
            velocity.Z = Math.Clamp(velocity.Z + 12 * seconds, 2.5f, 8.5f);
            Context.Call(SET_ENTITY_VELOCITY, ped, velocity);
        }
        bool jumped = _previousVelocityZ < 1.2f && velocity.Z >= 1.8f;
        bool pressed = space && !_previousSpace && velocity.Z is >= .35f and < 6;
        if (SuperJump && onFoot && _jumpCooldown <= 0 && (jumped || pressed))
        {
            _jumpCooldown = .65;
            velocity = new(Math.Clamp(velocity.X * 1.35f, -22, 22), Math.Clamp(velocity.Y * 1.35f, -22, 22), 14.5f);
            Context.Call(SET_ENTITY_VELOCITY, ped, velocity);
        }
        _previousVelocityZ = velocity.Z;
        _previousSpace = space;
    }

    private void HandOver(Dictionary<string, ulong[]> state)
    {
        foreach (var (key, ped) in ((string, NativeHandle)[])
        [
            ("self.god", _godPed), ("self.proofs", _proofPed), ("self.critical", _critPed), ("self.ragdoll", _ragdollPed),
            ("self.invisible", _invisiblePed), ("self.stamina", _staminaPed), ("self.drown", _drownPed),
            ("self.gravity", _gravityPed), ("self.fast", _fastPed), ("self.sprint", _sprintPed), ("self.jump", _jumpPed),
            ("noclip.target", _noclipTarget), ("noclip.ped", _noclipPed),
        ])
            Menu.Record(state, key, ped);
        if (_fastScripted) state["self.scripted"] = [1];
    }

    private void Recover(IReadOnlyDictionary<string, ulong[]> state)
    {
        NativeHandle Ped(string key) => Menu.Recorded(state, key);
        (_godPed, _proofPed, _critPed, _ragdollPed) =
            (Ped("self.god"), Ped("self.proofs"), Ped("self.critical"), Ped("self.ragdoll"));
        (_invisiblePed, _staminaPed, _drownPed, _gravityPed) =
            (Ped("self.invisible"), Ped("self.stamina"), Ped("self.drown"), Ped("self.gravity"));
        (_fastPed, _sprintPed, _jumpPed) = (Ped("self.fast"), Ped("self.sprint"), Ped("self.jump"));
        _fastScripted = state.ContainsKey("self.scripted");
        (_noclipTarget, _noclipPed) = (Ped("noclip.target"), Ped("noclip.ped"));
        StopNoclip();
    }

    public void Restore()
    {
        if (!Context.CanInvokeNatives) return;
        _infiniteHealth = _bulletproof = _fireproof = _explosionproof = _meleeproof = _noCritical =
            _noRagdoll = _invisible = _noGravity = _infiniteStamina = _sprintIndoors = _noRestricted =
            _neverDrown = _infiniteBreath = false;
        var ped = _menu.Player();
        // Every effect is off, so this only undoes what is still applied.
        ApplyEffects(ped, 0);
        RestoreNoclip();
        RestoreAnimals(ped);
    }
}
