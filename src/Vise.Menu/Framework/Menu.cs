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
    private readonly PreviewPanel _previews;
    internal bool Open => _visible && Context.HasInputCapture;

    internal Menu(ViseContext context, Preferences preferences, GameCalls? calls = null)
    {
        Context = context;
        Settings = preferences;
        Memory = new(context, context.GetTargetImage());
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
        _previews = new(context);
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

    private void Close()
    {
        Context.ReleaseInput();
        _visible = false;
        _edit = null;
        _commit = null;
        _confirm = null;
    }

    internal void Show()
    {
        if (!Open)
        {
            _visible = Context.TryCaptureInput(new(Settings.ToggleVk));
            if (_visible) Refresh();
        }
    }

    internal void Key(KeyBind key, bool repeat)
    {
        int vk = key.VirtualKey;
        if ((key.Modifiers & KeyModifiers.Alt) != 0 || CapturingKey && vk != 27)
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
            else if (key.ToCharacter() is > '\0' and var c && _edit.Length < 128)
                _edit += c;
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
        }
    }

    internal void Tick(double dt)
    {
        _time += dt;
        if (_visible && !Context.HasInputCapture)
            Close();
        Assets.Tick(dt);
        Tasks.Tick(dt);
        Waypoint.Tick(dt);
        for (int i = 0, count = _ticks.Count; i < count; ++i) _ticks[i](dt);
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
            Renderer.Draw(frame, Settings, Translator, Settings.PicturePreviews ? _previews : null,
                _page.Title, rows, _index, prompt, Favorites);
            foreach (var draw in _draw) draw(frame);
        }
        if (_time < _until)
            Renderer.Toast(frame, Settings, Translator.Text(_toast));
        Context.SubmitHud(frame);
    }

    internal void Restore()
    {
        Close();
        Restoring = true;
        for (int i = _restore.Count - 1; i >= 0; --i)
        {
            try { _restore[i](); }
            catch (Exception ex) { Context.Log($"Restore failed for {_restore[i].Method.Name}: {ex.Message}", LogLevel.Error); }
        }
        _restore.Clear();
        _previews.Close();
    }
}
