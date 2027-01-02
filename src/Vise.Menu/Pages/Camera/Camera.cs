using System.Numerics;
using Vise;
using ViseMenu.Framework;
using ViseMenu.Pages.Self;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Camera;

internal sealed class Camera : IMenuArea
{
    private const uint ScriptedCameraHash = 0x019286A9, AnimatedCameraHash = 0x397ED48C;
    private const float Degrees = MathF.PI / 180, PitchLimit = 1.52f;
    private const ulong ClockPausedRva = 0x092E0031;
    private static readonly string[] PresetNames = ["Slow (0.35x)", "Normal (1.0x)", "Fast (2.25x)", "Turbo (4.5x)"];
    private static readonly float[] PresetSpeeds = [.35f, 1, 2.25f, 4.5f];

    private Menu _menu = null!;
    private Motion _motion = null!;
    private ViseContext Context => _menu.Context;

    private bool _freezePlayer = true, _inVehicles, _timeFrozen, _hudHidden;
    private float _speed = 30, _speedMultiplier = 1, _lookSpeed = 90, _fov = 60, _roll, _blur, _shake = 1,
        _personFov = 75, _headForward = .24f, _headHeight = .06f;

    private int _freecam = -1;
    private Vector3 _position, _rotation, _velocity;
    private float _appliedFov, _appliedBlur, _appliedRoll;
    private NativeHandle _frozen;

    private int _eyes = -1;
    // 0 is the game's own first-person camera, 1 the scripted eye camera.
    private int _personMode;
    private double _personClock;
    private bool _nativePerson;
    private float _appliedPersonFov;

    public void Register(Menu menu)
    {
        _menu = menu;
        _motion = Motion.Of(menu);
        _motion.StopFreecam = StopFreecam;
        _motion.StopFirstPerson = StopFirstPerson;
        menu.OnHandoff(HandOver, Recover);
        var page = menu.Root(90, "camera", "CAMERA & FREECAM", "Camera & Freecam", "First-person view, freecam and photo mode.");

        page.Section("FIRST-PERSON VIEW");
        page.Toggle("First-Person View", "First-person camera on foot, or in vehicles with the option below.",
            () => _motion.FirstPerson, SetFirstPerson);
        if (menu.Calls.FirstPersonSupported)
        {
            page.Choice("First-Person Mode", "Native uses the game's own first-person camera. Scripted follows your ped's head.",
                ["Native (1.0.2.1)", "Scripted Eye Cam"], () => _personMode, v =>
                {
                    _personMode = v;
                    menu.Toast(v == 0 ? "First-Person Mode: Native (1.0.2.1)" : "First-Person Mode: Scripted Eye Cam");
                });
            page.Status(() => menu.Calls.FirstPersonStatus(_motion.FirstPerson, _motion.Freecam, VehiclePaused()));
        }
        page.Toggle("First-Person in Vehicles", "Keeps the first-person camera while you are in a vehicle.",
            () => _inVehicles, v => _inVehicles = v);
        page.Slider("First-Person FOV", "Field of view of the first-person camera.", () => _personFov,
            v => _personFov = v, 50, 110, 2);
        page.Slider("Head Forward Offset", "Moves the first-person camera forward from the head.", () => _headForward,
            v => _headForward = v, -.20f, .40f, .02f, "0.00");
        page.Slider("Head Height Offset", "Moves the first-person camera up from the head.", () => _headHeight,
            v => _headHeight = v, -.25f, .25f, .02f, "0.00");

        page.Section("FREECAM & PHOTO MODE");
        page.Submenu("Freecam / Photo Mode", "Speed presets, roll, and photo mode environment.", "camera_freecam");
        page.Toggle("Freecam", "Detached camera: WASD move, arrows or IJKL look, Space/E up, Ctrl/Q down, Shift fast, Alt slow.",
            () => _motion.Freecam, SetFreecam);
        page.Choice("Flight Keys",
            "Keyboard layout of the noclip and freecam movement keys. Auto follows your Windows keyboard.",
            KeyLayout.Names, () => _menu.Settings.FlightKeysIndex, i => _menu.Settings.FlightKeys = KeyLayout.Names[i]);
        page.Slider("Freecam Speed Scale", "Multiplies the freecam flight speed.", () => _speedMultiplier,
            v => _speedMultiplier = v, .25f, 5, .25f, "0.00x");
        page.Choice("Flight Keys",
            "Keyboard layout of the noclip and freecam movement keys. Auto follows your Windows keyboard.",
            KeyLayout.Names, () => _menu.Settings.FlightKeysIndex, i => _menu.Settings.FlightKeys = KeyLayout.Names[i]);
        page.Slider("Freecam Speed", "Base freecam flight speed in meters per second.", () => _speed, v => _speed = v, 5, 150, 5);
        page.Slider("Freecam FOV", "Freecam field of view.", () => _fov, v => _fov = v, 20, 120, 2);
        page.Slider("Look Sensitivity", "Keyboard look speed in degrees per second.", () => _lookSpeed,
            v => _lookSpeed = v, 30, 180, 15);
        page.Slider("Freecam Motion Blur", "Motion blur strength of the freecam.", () => _blur, v => _blur = v, 0, 1, .1f, "0.0");
        page.Toggle("Freeze Player in Freecam", "Keeps your ped or vehicle still while the camera flies.",
            () => _freezePlayer, v => _freezePlayer = v);
        page.Toggle("Freeze World Time", "Pauses the in-game clock for photo mode shots (CLOCK::PAUSE_CLOCK).",
            () => _timeFrozen, SetTimeFrozen);
        page.Toggle("Hide Game HUD", "Hides the in-game HUD cleanly for screenshots (restored on unload).",
            () => _hudHidden, SetHudHidden);

        page.Section("CAMERA ACTIONS");
        page.Action("Teleport Player to Freecam",
            "Streams ground collision and safely teleports your ped or vehicle to the freecam position.", TeleportToCamera);
        page.Slider("Gameplay Shake Amplitude", "Scales the gameplay camera shake.", () => _shake, v =>
        {
            _shake = v;
            Context.Call(SET_GAMEPLAY_CAM_SHAKE_AMPLITUDE, v);
        }, 0, 2, .1f, "0.0");
        page.Action("Reset Gameplay Camera",
            "Instantly disables freecam and first-person view, destroys scripted cameras, and restores normal view.", ResetCamera);

        var free = menu.Add("camera_freecam", "FREECAM / PHOTO MODE");
        free.Toggle("Free-Cam / Photo Mode", "Detached camera for flying and screenshots.", () => _motion.Freecam, SetFreecam);
        free.Choice("Speed Preset", "Quick flight speed presets: Slow (0.35x), Normal (1.0x), Fast (2.25x), Turbo (4.5x).",
            PresetNames, () => Array.IndexOf(PresetSpeeds, PresetSpeeds.MinBy(s => MathF.Abs(s - _speedMultiplier))), v =>
            {
                _speedMultiplier = PresetSpeeds[v];
                menu.Toast("Free-Cam Speed: " + PresetNames[v]);
            });
        free.Slider("Freecam Speed", "Flight speed multiplier.", () => _speedMultiplier,
            v => _speedMultiplier = v, .25f, 5, .25f, "0.00x");
        free.Slider("Freecam FOV", "Freecam field of view.", () => _fov, v => _fov = v, 20, 120, 2);
        free.Slider("Camera Roll", "Tilts the freecam (also X / Z while the menu is closed).", () => _roll,
            v => _roll = v, -80, 80, 2);
        free.Action("Reset Roll", "Levels the freecam.", () => _roll = 0);
        free.Section("PHOTO MODE ENVIRONMENT");
        free.Toggle("Freeze World / Pause Clock", "Pauses the in-game clock.", () => _timeFrozen, SetTimeFrozen);
        free.Toggle("Hide HUD", "Hides the in-game HUD.", () => _hudHidden, SetHudHidden);
        free.Toggle("Freeze Player in Freecam", "Keeps your ped or vehicle still while the camera flies.",
            () => _freezePlayer, v => _freezePlayer = v);
        free.Slider("Motion Blur", "Motion blur strength of the freecam.", () => _blur, v => _blur = v, 0, 1, .1f, "0.0");
        free.Section("ACTIONS");
        free.Action("Teleport Player to Camera", "Moves your ped or vehicle to the camera position.", TeleportToCamera);
        free.Action("Reset Gameplay Camera", "Disables scripted cameras and restores the normal view.", ResetCamera);
    }

    private void SetFreecam(bool enabled)
    {
        bool noclip = enabled && _motion.Noclip, person = enabled && _motion.FirstPerson;
        if (noclip) _motion.StopNoclip();
        if (person) StopFirstPerson();
        _motion.Freecam = enabled;
        if (!enabled) StopFreecam();
        _menu.Toast(!enabled ? "Freecam / Photo Mode OFF"
            : noclip ? "Freecam / Photo Mode ON (Noclip disabled)"
            : person ? "Freecam / Photo Mode ON (First-Person disabled)"
            : "Freecam ON (WASD / Arrows or IJKL / QE or Space-Ctrl / Shift)");
    }

    private void SetFirstPerson(bool enabled)
    {
        bool free = enabled && _motion.Freecam;
        if (free) StopFreecam();
        _motion.FirstPerson = enabled;
        if (!enabled) StopFirstPerson();
        _menu.Toast(!enabled ? "First-Person View OFF" : free ? "First-Person View ON (Freecam disabled)" : "First-Person View ON");
    }

    private void SetTimeFrozen(bool frozen)
    {
        bool ok = _menu.Memory.Available && _menu.Memory.Resolve(ClockPausedRva, 1, out ulong address)
            ? _menu.Memory.Write(address, (byte)(frozen ? 1 : 0))
            : Context.Call(PAUSE_CLOCK, frozen).Ok;
        if (ok) _timeFrozen = frozen;
        _menu.Toast(!ok ? "Freeze time failed (clock global not writable)" : frozen ? "World time frozen" : "World time resumed");
    }

    private void SetHudHidden(bool hidden)
    {
        _hudHidden = hidden;
        Context.Call(SET_HUD_ENABLED, !hidden);
    }

    private void TeleportToCamera()
    {
        var position = _position;
        float yaw = _rotation.Z;
        if (_freecam < 0)
        {
            position = Context.Call(GET_GAMEPLAY_CAM_COORD).Vector;
            yaw = Context.Call(GET_GAMEPLAY_CAM_ROT, 2).Vector.Z;
        }
        if (!Entities.Finite(position)) _menu.Toast("Camera position unavailable");
        else _menu.Waypoint.Start(position, "freecam location", ground: true, heading: yaw / Degrees);
    }

    private void ResetCamera()
    {
        StopFreecam();
        StopFirstPerson();
        (_speedMultiplier, _fov, _blur, _shake) = (1, 60, 0, 1);
        Context.Call(SET_GAMEPLAY_CAM_SHAKE_AMPLITUDE, 1f);
        _menu.Toast("Gameplay camera restored");
    }

    private bool CameraExists(int camera) => camera >= 0 && Context.Call(DOES_CAM_EXIST, camera).Bool;

    private int CreateCamera(Vector3 position, Vector3 rotation, float fov)
    {
        var made = Context.Call(CREATE_CAMERA_WITH_PARAMS, ScriptedCameraHash, position, rotation, fov, true, 2);
        int camera = made.Ok && made.Count > 0 ? made.Int32 : -1;
        if (CameraExists(camera)) return camera;
        made = Context.Call(CREATE_CAMERA, AnimatedCameraHash, true);
        camera = made.Ok && made.Count > 0 ? made.Int32 : -1;
        if (!CameraExists(camera)) return -1;
        Context.Call(SET_CAM_COORD, camera, position, false);
        Context.Call(SET_CAM_ROT, camera, rotation, 2, false);
        Context.Call(SET_CAM_FOV, camera, fov);
        return camera;
    }

    private void Activate(int camera)
    {
        Context.Call(SET_CAM_ACTIVE, camera, true);
        Context.Call(RENDER_SCRIPT_CAMS, true, false, 0, true, false, 0);
    }

    private void Unfreeze()
    {
        if (!_frozen.IsValid || _motion.Noclip || _menu.Waypoint.Active) return;
        if (_menu.Exists(_frozen)) Context.Call(FREEZE_ENTITY_POSITION, _frozen, false);
        _frozen = default;
    }

    private void StopFreecam()
    {
        _motion.Freecam = false;
        bool used = _freecam >= 0;
        if (used)
        {
            Context.Call(RENDER_SCRIPT_CAMS, false, false, 0, true, false, 0);
            if (CameraExists(_freecam))
            {
                Context.Call(SET_CAM_ACTIVE, _freecam, false);
                Context.Call(DESTROY_CAM, _freecam, false);
            }
            _freecam = -1;
            if (_hudHidden) SetHudHidden(false);
            if (_timeFrozen) SetTimeFrozen(false);
            Context.Call(CLEAR_FOCUS);
        }
        Unfreeze();
    }

    private void StopFirstPerson()
    {
        _motion.FirstPerson = false;
        DestroyEyes();
    }

    private bool VehiclePaused() => !_inVehicles && _menu.Entities.Vehicle(_menu.Player()).IsValid;

    // True when the game's camera shows the view. It is ticked after being turned off, until it has let go.
    private bool TickNativePerson(double seconds)
    {
        _personClock += seconds;
        bool on = _motion.FirstPerson && !_motion.Freecam;
        bool use = on && _personMode == 0 && _menu.Calls.FirstPersonSupported;
        if (use)
        {
            var ped = _menu.Player();
            DestroyEyes();
            _menu.Calls.FirstPersonTick(true, !ped.IsValid || Context.Call(IS_ENTITY_DEAD, ped).Bool || VehiclePaused(),
                _personClock);
            _nativePerson = true;
        }
        else if (_nativePerson)
        {
            _menu.Calls.FirstPersonTick(false, false, _personClock);
            _nativePerson = _menu.Calls.FirstPersonBusy;
        }
        return use;
    }

    private void DestroyEyes()
    {
        if (_eyes < 0) return;
        if (CameraExists(_eyes))
        {
            Context.Call(SET_CAM_ACTIVE, _eyes, false);
            if (_freecam < 0) Context.Call(RENDER_SCRIPT_CAMS, false, false, 0, true, false, 0);
            Context.Call(DESTROY_CAM, _eyes, false);
        }
        _eyes = -1;
    }

    public void Tick(double seconds)
    {
        bool native = TickNativePerson(seconds);
        if (_motion.Freecam) TickFreecam((float)Math.Clamp(seconds, 0, .1));
        else if (native) { if (_frozen.IsValid) Unfreeze(); }
        else if (_motion.FirstPerson) TickFirstPerson();
        else if (_frozen.IsValid) Unfreeze();
    }

    private void TickFreecam(float dt)
    {
        if (_freecam >= 0 && !CameraExists(_freecam)) _freecam = -1;
        float fov = Math.Clamp(_fov, 20, 120), blur = Math.Clamp(_blur, 0, 1);
        if (_freecam < 0)
        {
            var position = Context.Call(GET_GAMEPLAY_CAM_COORD).Vector;
            var rotation = Context.Call(GET_GAMEPLAY_CAM_ROT, 2).Vector;
            if (!Entities.Finite(position) || !Entities.Finite(rotation)) return;
            rotation.X = Math.Clamp(rotation.X, -PitchLimit, PitchLimit);
            rotation.Y = _roll * Degrees;
            _freecam = CreateCamera(position, rotation, fov);
            if (_freecam < 0)
            {
                _motion.Freecam = false;
                _menu.Toast("Failed to create scripted freecam");
                return;
            }
            (_position, _rotation, _velocity) = (position, rotation, default);
            (_appliedFov, _appliedBlur, _appliedRoll) = (fov, blur, _roll);
            Activate(_freecam);
            Context.Call(SET_CAM_MOTION_BLUR_STRENGTH, _freecam, blur);
        }

        var ped = _menu.Player();
        if (_freezePlayer && !_motion.Noclip && !_menu.Waypoint.Active && ped.IsValid)
        {
            var target = _menu.Entities.MoveTarget(ped);
            if (_frozen.IsValid && _frozen != target) Unfreeze();
            if (target.IsValid && _frozen != target)
            {
                Context.Call(FREEZE_ENTITY_POSITION, target, true);
                _frozen = target;
            }
        }
        else Unfreeze();

        Batch3.DisableFlightControls(Context);
        if (MathF.Abs(_roll - _appliedRoll) > .05f)
        {
            _rotation.Y = _roll * Degrees;
            _appliedRoll = _roll;
        }
        Step(dt);

        Context.Call(SET_CAM_COORD, _freecam, _position, false);
        Context.Call(SET_CAM_ROT, _freecam, _rotation, 2, false);
        if (MathF.Abs(fov - _appliedFov) > .01f) Context.Call(SET_CAM_FOV, _freecam, _appliedFov = fov);
        if (MathF.Abs(blur - _appliedBlur) > .005f)
            Context.Call(SET_CAM_MOTION_BLUR_STRENGTH, _freecam, _appliedBlur = blur);
        if (!_menu.Waypoint.Active && !Context.Call(IS_PLAYER_SWITCH_IN_PROGRESS).Bool)
            Context.Call(SET_FOCUS_POS_AND_VEL, _position, Vector3.Zero);
    }

    private float Control(uint control)
    {
        float value = Context.Call(GET_CONTROL_UNBOUND_NORMAL, 0, control).Float;
        if (!float.IsFinite(value) || MathF.Abs(value) < 1e-4f) value = Context.Call(GET_CONTROL_NORMAL, 0, control).Float;
        return float.IsFinite(value) && MathF.Abs(value) > .01f ? Math.Clamp(value * 1.4f, -1, 1) : 0;
    }

    // Port of upstream step_freecam_pose, without the mouse drag and gamepad inputs.
    private void Step(float dt)
    {
        float lookYaw = 0, lookPitch = 0, roll = 0, forwardInput = 0, rightInput = 0, up = 0;
        bool sprint = false, slow = false;
        if (!_menu.Typing())
        {
            bool closed = !_menu.Open;
            int Key(int vk, bool allowed = true) => allowed && Context.IsKeyDown(vk) ? 1 : 0;
            lookPitch = Math.Min(1, Key('I') + Key(38, closed)) - Math.Min(1, Key('K') + Key(40, closed));
            lookYaw = Math.Min(1, Key('J') + Key(37, closed)) - Math.Min(1, Key('L') + Key(39, closed));
            int Flight(int letter, bool allowed = true) => allowed && _menu.FlightDown(letter) ? 1 : 0;
            forwardInput = Flight('W') - Flight('S');
            rightInput = Flight('D') - Flight('A');
            up = Math.Min(1, Key(32) + Flight('E')) - Math.Min(1, Key(17) + Flight('Q'));
            roll = Flight('X', closed) - Flight('Z', closed);
            if (Key('R') == 1) _roll = _appliedRoll = _rotation.Y = 0;
            sprint = Context.IsKeyDown(16);
            slow = Context.IsKeyDown(18);
            if (closed)
            {
                lookYaw -= Control(ViseContext.Joaat("INPUT_LOOK_LR"));
                lookPitch -= Control(ViseContext.Joaat("INPUT_LOOK_UD"));
            }
        }

        float rate = Math.Clamp(_lookSpeed, 30, 180) * Degrees * dt;
        _rotation.Z = MathF.IEEERemainder(_rotation.Z + lookYaw * rate, MathF.Tau);
        _rotation.X = Math.Clamp(_rotation.X + lookPitch * rate, -PitchLimit, PitchLimit);
        if (roll != 0)
        {
            _rotation.Y = Math.Clamp(_rotation.Y + roll * 55 * Degrees * dt, -80 * Degrees, 80 * Degrees);
            _roll = _appliedRoll = _rotation.Y / Degrees;
        }

        var (sin, cos) = MathF.SinCos(_rotation.Z);
        var forward = new Vector3(-sin * MathF.Cos(_rotation.X), cos * MathF.Cos(_rotation.X), MathF.Sin(_rotation.X));
        var wish = forward * forwardInput + new Vector3(cos, sin, 0) * rightInput + new Vector3(0, 0, up);
        if (wish.LengthSquared() > 1) wish = Vector3.Normalize(wish);
        float speed = Math.Clamp(_speed, 5, 150) * Math.Clamp(_speedMultiplier, .25f, 5) * (sprint ? 2.5f : 1) *
            (slow ? .35f : 1);
        _velocity = Vector3.Lerp(_velocity, wish * speed, 1 - MathF.Exp(-12 * dt));
        if (wish == Vector3.Zero && _velocity.Length() < .02f) _velocity = Vector3.Zero;
        _position += _velocity * dt;
    }

    private void TickFirstPerson()
    {
        var ped = _menu.Player();
        if (!ped.IsValid || Context.Call(IS_ENTITY_DEAD, ped).Bool ||
            !_inVehicles && _menu.Entities.Vehicle(ped).IsValid)
        {
            DestroyEyes();
            return;
        }
        var origin = Context.Coords(ped);
        var head = Context.Call(GET_PED_BONE_COORDS, ped, 31086, Vector3.Zero).Vector;
        if (!Entities.Finite(head) || Vector3.Distance(head, origin) > 5) head = origin + new Vector3(0, 0, .65f);
        var rotation = Context.Call(GET_GAMEPLAY_CAM_ROT, 2).Vector;
        if (!Entities.Finite(head) || !Entities.Finite(rotation)) return;
        rotation = new(Math.Clamp(rotation.X, -1.48f, 1.48f), 0, rotation.Z);
        var (sin, cos) = MathF.SinCos(rotation.Z);
        var eye = head + new Vector3(-sin, cos, 0) * _headForward + new Vector3(0, 0, _headHeight);
        float fov = Math.Clamp(_personFov, 50, 110);

        if (_eyes >= 0 && !CameraExists(_eyes)) _eyes = -1;
        if (_eyes < 0)
        {
            _eyes = CreateCamera(eye, rotation, fov);
            if (_eyes < 0)
            {
                _motion.FirstPerson = false;
                _menu.Toast("Failed to create First-Person camera");
                return;
            }
            _appliedPersonFov = fov;
            Context.Call(SET_CAM_NEAR_CLIP, _eyes, .12f);
            Activate(_eyes);
        }
        Context.Call(SET_CAM_COORD, _eyes, eye, false);
        Context.Call(SET_CAM_ROT, _eyes, rotation, 2, false);
        if (MathF.Abs(fov - _appliedPersonFov) > .01f) Context.Call(SET_CAM_FOV, _eyes, _appliedPersonFov = fov);
    }

    private void HandOver(Dictionary<string, ulong[]> state)
    {
        if (_freecam >= 0) state["camera.freecam"] = [(ulong)_freecam];
        if (_eyes >= 0) state["camera.eyes"] = [(ulong)_eyes];
        Menu.Record(state, "camera.frozen", _frozen);
        if (_hudHidden) state["camera.hud"] = [1];
        if (_timeFrozen) state["camera.time"] = [1];
        if (_shake != 1) state["camera.shake"] = [1];
    }

    private void Recover(IReadOnlyDictionary<string, ulong[]> state)
    {
        _freecam = state.TryGetValue("camera.freecam", out var free) ? (int)free[0] : -1;
        _eyes = state.TryGetValue("camera.eyes", out var eyes) ? (int)eyes[0] : -1;
        _frozen = Menu.Recorded(state, "camera.frozen");
        _hudHidden = state.ContainsKey("camera.hud");
        _timeFrozen = state.ContainsKey("camera.time");
        DestroyEyes();
        StopFreecam();
        if (_hudHidden) SetHudHidden(false);
        if (_timeFrozen) SetTimeFrozen(false);
        if (state.ContainsKey("camera.shake")) Context.Call(SET_GAMEPLAY_CAM_SHAKE_AMPLITUDE, 1f);
    }

    public void Restore()
    {
        if (!Context.CanInvokeNatives) return;
        StopFreecam();
        StopFirstPerson();
        if (_nativePerson) _menu.Calls.FirstPersonTick(false, false, _personClock);
        _nativePerson = false;
        if (_hudHidden) SetHudHidden(false);
        if (_timeFrozen) SetTimeFrozen(false);
        if (_shake != 1) Context.Call(SET_GAMEPLAY_CAM_SHAKE_AMPLITUDE, 1f);
    }
}
