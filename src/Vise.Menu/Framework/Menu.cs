using Vise;
using static ViseMenu.Data.Natives;

using ViseMenu.Previews;

namespace ViseMenu.Framework;

internal sealed partial class Menu
{
    private readonly Dictionary<string, Page> _pages = [];
    private readonly List<Action<double>> _ticks = [];
    private readonly List<Action> _restore = [];
    private readonly List<Action<HudFrame>> _draw = [];
    private readonly Stack<(string Id, int Index, string Filter)> _history = [];
    private readonly SortedDictionary<int, Row> _roots = [];
    private Page _page = new("main", "MAIN MENU");
    private int _index;
    private string _filter = "";
    private string? _edit;
    private Action<string>? _commit;
    private Row? _confirm;
    private double _confirmUntil;
    private double _time;
    private string _toast = "";
    private double _until;
    private bool _visible;
    internal ViseContext Context { get; }
    internal Preferences Settings { get; }
    internal GameMemory Memory { get; }
    internal GameCalls Calls { get; }
    internal Streaming Assets { get; }
    internal EntityTasks Tasks { get; }
    internal Entities Entities { get; }
    internal Nearby Nearby { get; }
    internal Waypoint Waypoint { get; }
    internal Blips Blips { get; }
    internal JsonStore Store { get; }
    internal Favorites Favorites { get; }
    internal Translator Translator { get; }
    internal StartStates Starts { get; }
    private readonly PreviewPanel _previews;
    internal bool Open => _visible && Context.HasInputCapture;

    internal Menu(ViseContext context, Preferences preferences, GameCalls? calls = null, IProcessMemory? memory = null)
    {
        Context = context;
        Settings = preferences;
        Memory = new(context, context.GetTargetImage(), memory);
        _playerLocked = LockedEarlier();
        OnTick(_ => Calls!.Tick());
        Assets = new(context);
        Tasks = new(this);
        Entities = new(this);
        Nearby = new(this);
        Waypoint = new(this);
        Blips = new(this);
        Store = new(context);
        Favorites = new(Store);
        Translator = new(context);
        Starts = new(this);
        _previews = new(context);
        _handoff = AppDomain.CurrentDomain.GetData(HandoffKey) as Dictionary<string, ulong[]>;
        OnRestore(Assets.Restore);
        OnRestore(Tasks.Restore);
        OnRestore(Blips.Restore);
        OnRestore(Waypoint.Stop);
        // Last, so that nothing can throw once the helper is loaded: nobody would shut it down.
        Calls = calls ?? NativeGameCalls.Create(context);
        // Restores run in reverse order, so the game calls outlive every feature that uses them.
        _restore.Insert(0, Calls.Shutdown);
    }

    internal void OnTick(Action<double> tick) => _ticks.Add(tick);
    internal void OnRestore(Action restore) => _restore.Add(restore);
    internal void OnDraw(Action<HudFrame> draw) => _draw.Add(draw);

    internal void RegisterAreas()
    {
        _pages.Add(_page.Id, _page);
        foreach (var type in typeof(Menu).Assembly.GetTypes()
                     .Where(t => !t.IsAbstract && typeof(IMenuArea).IsAssignableFrom(t)))
        {
            var area = (IMenuArea)Activator.CreateInstance(type)!;
            OnTick(area.Tick);
            OnRestore(area.Restore);
            area.Register(this);
        }
        foreach (var action in _registered) action();
        _registered.Clear();
        _page.Rows.AddRange(_roots.Values);
        foreach (var page in _pages.Values) HideMissingLinks(page);
    }

    internal Page Root(int order, string id, string title, string label, string help)
    {
        _roots.Add(order, new(label, help, RowKind.Submenu, Target: id));
        return Add(id, title);
    }

    internal Page Add(string id, string title)
    {
        if (Match(id) is { Wildcard: false }) throw new ArgumentException($"Duplicate page {id}.");
        var page = new Page(id, title);
        _pages.Add(id, page);
        return page;
    }

    internal void Toast(string message)
    {
        _toast = message;
        _until = _time + 2.7;
    }

    internal bool Exists(NativeHandle entity) => Entities.Settled(entity) && !Entities.Gone(entity) &&
        Context.Call(DOES_ENTITY_EXIST, entity).Bool;

    internal bool GameplayReady() =>
        (!Memory.ReadRva(0x0A9515A0, out byte switching) || switching == 0) &&
        Context.Call(_IS_CUTSCENE_PLAYING) is { Ok: true, Count: > 0, Bool: false } &&
        Context.Call(IS_PLAYER_SWITCH_IN_PROGRESS) is { Ok: true, Count: > 0, Bool: false };

    internal void ClearToast() => _until = 0;

    // A noclip, freecam or animal flight key, named by its US letter.
    internal bool FlightDown(int key) => Context.IsKeyDown(KeyLayout.Map(Settings.FlightKeysIndex, key));

    private (string Row, StartState State, string? Target)? _confirmStart;
    private double _confirmStartUntil;

    // The row's id on the page that is shown.
    private string? IdOf(Row row) => Identified(_page).FirstOrDefault(r => ReferenceEquals(r.Row, row)).Id;

    // The toggle whose start state secondary would change.
    private string? StartRow(Row row) => row.Kind == RowKind.Toggle && row.Secondary == null && row.Favorite == null &&
        IdOf(row) is { } id && StartStates.Allowed(id) ? id : null;

    private void CycleStart(Row row)
    {
        if (StartRow(row) is not { } id) return;
        string shared = StartStates.SharedRow(id);
        ChooseStart(shared, row.Label, StartStates.Next(shared, Starts.StateOf(shared)), row.Identity);
    }

    // True while a held key or button is repeating. It confirms nothing.
    private bool _repeating;

    // Every way of choosing a start state goes through here: the risky ones take two presses.
    internal void ChooseStart(string row, string label, StartState state, string? target = null)
    {
        row = StartStates.SharedRow(row);
        if (StartStates.NeedsConfirmation(row, state) &&
            (_repeating || _confirmStart != (row, state, target) || _time > _confirmStartUntil))
        {
            if (_repeating) return;
            (_confirmStart, _confirmStartUntil) = ((row, state, target), _time + 5);
            Toast($"Runs at every game start and may interfere with the game. Press again for {StartStates.Name(state)}.");
            return;
        }
        _confirmStart = null;
        Starts.Set(row, label, state, target);
    }

    internal NativeHandle Player()
    {
        var ped = Context.Call(GET_PLAYER_PED, 0).Handle;
        if (!ped.IsValid)
            ped = Context.Call(PLAYER_PED_ID).Handle;
        return Exists(ped) ? ped : default;
    }

    private List<Row> Rows => _filter.Length == 0 ? _page.Rows :
        _page.Rows.FindAll(row => row.Selectable && (row.Label.Contains(_filter, StringComparison.OrdinalIgnoreCase) ||
            Translator.Text(row.Label).Contains(_filter, StringComparison.CurrentCultureIgnoreCase) || row.Aliases.Contains(_filter, StringComparison.OrdinalIgnoreCase)));

    private void Select(int start, int direction)
    {
        _confirm = null;
        var rows = Rows;
        _index = 0;
        for (int i = 0; i < rows.Count; ++i)
        {
            int index = ((start + i * direction) % rows.Count + rows.Count) % rows.Count;
            if (rows[index].Selectable)
            {
                _index = index;
                break;
            }
        }
    }

    // SET_PLAYER_CONTROL is the game's own pad lock: it drops gameplay input after the device read,
    // so a controller cannot drive the player while the menu is open.
    private bool _playerLocked;
    private string LockMarker => Path.Combine(Context.ConfigDirectory, "player.locked");
    private static string Session()
    {
        using var game = System.Diagnostics.Process.GetCurrentProcess();
        return FormattableString.Invariant($"{game.Id} {game.StartTime.ToUniversalTime().Ticks}");
    }

    // A bridge hot reload stops this mod without a tick to unlock on. The marker tells the next
    // instance in the same game process to give control back.
    private bool LockedEarlier()
    {
        try
        {
            if (!File.Exists(LockMarker)) return false;
            if (File.ReadAllText(LockMarker) == Session()) return true;
            File.Delete(LockMarker);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Context.Log($"Cannot read the player lock marker. {ex.Message}", LogLevel.Warn);
        }
        return false;
    }

    private bool _markerFailed;

    // False when the marker could not be updated.
    private bool MarkLock(bool locked)
    {
        try
        {
            if (!locked) File.Delete(LockMarker);
            else
            {
                Directory.CreateDirectory(Context.ConfigDirectory);
                File.WriteAllText(LockMarker, Session());
            }
            _markerFailed = false;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!_markerFailed) Context.Log($"Cannot update the player lock marker. {ex.Message}", LogLevel.Warn);
            _markerFailed = true;
            return false;
        }
    }

    private void LockPlayer(bool locked)
    {
        if (!locked && !_playerLocked || !Context.CanInvokeNatives) return;
        // Without the marker a bridge reload could leave the lock behind, so only the per-frame
        // control suppression applies.
        if (locked && !_playerLocked && !MarkLock(true)) return;
        if (!Context.Call(Data.Natives.SET_PLAYER_CONTROL, 0, !locked, 0).Ok) return;
        if (!locked) MarkLock(false);
        _playerLocked = locked;
    }

    // Upstream's lock also covers these. The manager's capture disables the rest for every mod.
    private const ulong DisableControlAction = 0xF863094301664992;
    private static readonly uint[] MoreControls = Array.ConvertAll(new[]
    {
        "INPUT_DIVE", "INPUT_LOOK_LR", "INPUT_LOOK_UD", "INPUT_VEH_MOVE_LEFT_ONLY",
        "INPUT_VEH_MOVE_RIGHT_ONLY", "INPUT_VEH_ATTACK2", "INPUT_VEH_PASSENGER_ATTACK",
        "INPUT_VEH_PASSENGER_AIM", "INPUT_VEH_HEADLIGHT", "INPUT_VEH_NEXT_RADIO", "INPUT_VEH_PREV_RADIO",
        "INPUT_WEAPON_WHEEL_UD", "INPUT_WEAPON_WHEEL_LR", "INPUT_WEAPON_WHEEL_NEXT",
        "INPUT_WEAPON_WHEEL_PREV", "INPUT_SELECT_NEXT_WEAPON", "INPUT_SELECT_PREV_WEAPON",
        "INPUT_DRAW_WEAPON", "INPUT_ATTACK2", "INPUT_MELEE_ATTACK", "INPUT_FRONTEND_LB", "INPUT_FRONTEND_RB",
        "INPUT_OPEN_PHONE", "INPUT_PHONE_CAMERA", "INPUT_PHONE_UP", "INPUT_PHONE_DOWN", "INPUT_PHONE_LEFT",
        "INPUT_PHONE_RIGHT", "INPUT_PHONE_SELECT", "INPUT_PHONE_CANCEL", "INPUT_PHONE_OPTION",
        "INPUT_PHONE_EXTRA_OPTION", "INPUT_CELLPHONE_UP", "INPUT_CELLPHONE_DOWN", "INPUT_CELLPHONE_LEFT",
        "INPUT_CELLPHONE_RIGHT", "INPUT_CELLPHONE_SELECT", "INPUT_CELLPHONE_OPTION",
        "INPUT_CELLPHONE_EXTRA_OPTION", "INPUT_CELLPHONE_CAMERA_FOCUS_LOCK", "INPUT_CELLPHONE_CAMERA_GRID",
        "INPUT_CELLPHONE_CAMERA_SELFIE", "INPUT_CELLPHONE_CAMERA_DOF", "INPUT_CELLPHONE_CAMERA_EXPRESSION",
        "INPUT_DPAD_UP", "INPUT_DPAD_DOWN", "INPUT_DPAD_LEFT", "INPUT_DPAD_RIGHT", "INPUT_SCRIPT_PAD_UP",
        "INPUT_SCRIPT_PAD_DOWN", "INPUT_SCRIPT_PAD_LEFT", "INPUT_SCRIPT_PAD_RIGHT", "INPUT_REVEAL_HUD",
        "INPUT_SELECT_RADAR_MODE", "INPUT_SHOW_SWITCH_CHARACTER", "INPUT_TOGGLE_HOLSTER",
        "INPUT_INTERACT_LOCKON", "INPUT_MELEE_BLOCK", "INPUT_MELEE_ATTACK_ALTERNATE",
        "INPUT_VEH_SELECT_NEXT_WEAPON", "INPUT_VEH_SELECT_PREV_WEAPON", "INPUT_CONTEXT_SECONDARY",
    }, ViseContext.Joaat);

    private void DisableMoreControls()
    {
        foreach (uint group in (ReadOnlySpan<uint>)[0, 2])
            foreach (uint control in MoreControls)
                Context.Call(DisableControlAction, group, control, true);
    }

    private void Close()
    {
        LockPlayer(false);
        Context.ReleaseInput();
        _visible = false;
        _edit = null;
        _commit = null;
        _confirm = null;
    }

    private bool Capture() => Context.TryCaptureInput(new(Settings.ToggleVk), Settings.LockGameInput);

    internal void Show()
    {
        if (!Open)
        {
            _visible = Capture();
            if (_visible) Refresh();
        }
    }

    internal void Key(KeyBind key, bool repeat)
    {
        _repeating = repeat;
        try { Press(key, repeat); }
        finally { _repeating = false; }
    }

    private void Press(KeyBind key, bool repeat)
    {
        int vk = key.VirtualKey;
        // Alt Gr is Ctrl+Alt, and types characters on many layouts.
        bool altGr = _edit != null && (key.Modifiers & (KeyModifiers.Alt | KeyModifiers.Ctrl)) ==
            (KeyModifiers.Alt | KeyModifiers.Ctrl);
        if ((key.Modifiers & KeyModifiers.Alt) != 0 && !altGr || CapturingKey && vk != 27)
            return;
        if (vk == Settings.ToggleVk || (Settings.ToggleVk == 115 && vk == 45) ||
            (Settings.ToggleVk == 45 && vk == 115 && !Settings.Kerosene))
        {
            if (!repeat)
            {
                if (Open) Close();
                else Show();
            }
            return;
        }

        if (_edit == null && vk == Settings.WaypointVk && !repeat && key.Modifiers == KeyModifiers.None &&
            (!Open || (vk is < 96 or > 105) && vk != 118))
        {
            Waypoint.FromMap();
            return;
        }
        if (!Open)
            return;
        if (_edit != null)
        {
            if (vk == 27 || (vk == 13 && !repeat))
            {
                var commit = _commit;
                string value = _edit;
                if (vk == 27 && commit == null)
                {
                    _filter = "";
                    Select(0, 1);
                }
                _commit = null;
                _edit = null;
                if (vk == 13 && commit != null)
                {
                    commit(value);
                    Refresh();
                }
                return;
            }
            if (vk == 8 && _edit.Length > 0)
                _edit = _edit[..(char.IsSurrogatePair(_edit, Math.Max(0, _edit.Length - 2)) ? ^2 : ^1)];
            else if (KeyLayout.Text(key) is { Length: > 0 } typed && _edit.Length + typed.Length <= 128)
                _edit += typed;
            if (_commit == null)
            {
                _filter = _edit;
                Select(0, 1);
            }
            return;
        }
        if (!repeat && (vk is 191 or 111 || (vk == 'F' && key.Modifiers.HasFlag(KeyModifiers.Ctrl))))
        {
            Search();
            return;
        }
        if (vk is 8 or 27 or 96)
        {
            if (repeat)
                return;
            if (_filter.Length > 0)
            {
                _filter = "";
                Select(0, 1);
            }
            else if (_history.TryPop(out var previous))
            {
                _page = Resolve(previous.Id)!;
                _filter = previous.Filter;
                Select(Math.Min(previous.Index, Rows.Count - 1), 1);
            }
            else Close();
            return;
        }

        var rows = Rows;
        if (rows.Count == 0)
            return;
        if (vk is 38 or 104 or 40 or 98)
        {
            int d = vk is 38 or 104 ? -1 : 1;
            Select(_index + d, d);
            return;
        }
        if (vk is 36 or 35)
        {
            Select(vk == 36 ? 0 : rows.Count - 1, vk == 36 ? 1 : -1);
            return;
        }
        var row = rows[Math.Min(_index, rows.Count - 1)];
        bool enter = vk is 13 or 101;
        if (vk is 118 or 'X' && StartRow(row) != null)
        {
            if (!repeat) CycleStart(row);
            return;
        }
        int direction = vk switch { 37 or 100 => -1, 39 or 102 => 1, _ => 0 };
        if (row.Selectable && (row.Secondary != null || row.Favorite != null) &&
            (vk is 118 or 'X' || direction == 1 && row.Kind is RowKind.Action or RowKind.Submenu))
        {
            if (!repeat) Secondary(row);
            return;
        }
        if (!row.Selectable || (!enter && (direction == 0 || row.Kind is RowKind.Action or RowKind.Submenu or RowKind.Text))
            || (repeat && (enter || row.Kind == RowKind.Toggle)))
            return;
        if (row.Target != null)
        {
            Navigate(row.Target);
        }
        else if (row.Commit != null)
        {
            _edit = row.Value!();
            _commit = row.Commit;
        }
        else if (row.Confirm && repeat)
            return;
        else if (row.Confirm && (_confirm != row || _time > _confirmUntil))
        {
            _confirm = row;
            _confirmUntil = _time + 3;
            Toast("Press Enter again to confirm");
        }
        else
        {
            _confirm = null;
            var previous = _page;
            row.Change!(direction);
            if (previous == _page) Refresh();
            Starts.RowUsed();
        }
    }

    internal void Tick(double dt)
    {
        _time += dt;
        if (_visible && !Context.HasInputCapture)
            Close();
        TakeOver();
        Assets.Tick(dt);
        Tasks.Tick(dt);
        Waypoint.Tick(dt);
        Starts.Tick(_time, Starts.Waiting && Player().IsValid && GameplayReady(),
            !Starts.Started && Player().IsValid);
        for (int i = 0, count = _ticks.Count; i < count; ++i) _ticks[i](dt);
        // Every tick: the game gives control back on its own after deaths, switches and cutscenes.
        // Applies a changed Lock Game Input or toggle key while the menu stays open.
        if (Open) Capture();
        bool locked = Open && Settings.LockGameInput;
        LockPlayer(locked);
        if (locked) DisableMoreControls();
        if (!Open && _time >= _until)
            return;
        Translator.Use(Settings.Language);
        var frame = new HudFrame();
        if (Open)
        {
            var rows = Rows;
            if (_index >= rows.Count)
                Select(0, 1);
            string prompt = _edit != null ? (_commit == null ? "Search   " : "Edit   ") + _edit + "|"
                : _filter.Length > 0 ? "Filter   " + _filter : "";
            // Only pages with toggles need ids: catalog pages can have thousands of rows.
            var ids = (rows.Any(r => r.Kind == RowKind.Toggle) ? Identified(_page) : [])
                .ToDictionary(r => (object)r.Row, r => r.Id, ReferenceEqualityComparer.Instance);
            StartState? StateOf(Row r) => r.Kind == RowKind.Toggle && r.Secondary == null && r.Favorite == null &&
                ids.TryGetValue(r, out var id) && StartStates.Allowed(id) ? Starts.StateOf(id) : null;
            // No mark where nothing is done at start, so that most rows stay clean.
            StartState? Mark(Row r) => StateOf(r) is { } state && (state is StartState.On or StartState.Save ||
                state == StartState.Off && StartStates.Default(StartStates.SharedRow(ids[r])) != StartState.Off)
                ? state : null;
            string? hint = rows.Count > 0 && StateOf(rows[_index]) is { } now
                ? "F7 / X: " + Translator.Text("Change start mode | Now:") + " " + StartStates.Name(now) : null;
            Renderer.Draw(frame, Settings, Translator, Settings.PicturePreviews ? _previews : null,
                _page.Title, rows, _index, prompt, Favorites, Mark, hint);
            foreach (var draw in _draw) draw(frame);
        }
        if (_time < _until)
            Renderer.Toast(frame, Settings, Translator.Text(_toast));
        Context.SubmitHud(frame);
    }

    internal void Restore()
    {
        try { Starts.Flush(); }
        catch (Exception ex) { Context.Log($"Could not store start settings: {ex.Message}", LogLevel.Warn); }
        Close();
        Restoring = true;
        for (int i = _restore.Count - 1; i >= 0; --i)
        {
            try { _restore[i](); }
            catch (Exception ex) { Context.Log($"Restore failed for {_restore[i].Method.Name}: {ex.Message}", LogLevel.Error); }
        }
        _restore.Clear();
        SaveHandoff();
        _previews.Close();
    }
}
