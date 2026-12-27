using System.Globalization;
using Vise;
using ViseMenu.Data;
using ViseMenu.Framework;
using ViseMenu.Pages.Self;

namespace ViseMenu.Pages.Missions;

// Story Flow pages. They use the story natives that the VISE host registers.
internal sealed class StoryFlow(Menu menu, Func<bool> missionBusy)
{
    private const ulong FlowRun = 0x5649534553544F01, MissionActive = 0x5649534553544F02, FlowState = 0x5649534553544F03,
        FlowIsRunning = 0x5649534553544F05, ActiveCount = 0x5649534553544F06, ActiveNode = 0x5649534553544F07,
        FlowRefresh = 0x5649534553544F08, PassNode = 0x5649534553544F09;
    private const string ActivePrefix = "story_flow_active_node_", NodePrefix = "story_flow_node_";
    private const uint MeetTheHeders = 0x2AEA11A4;
    private static readonly string[] Categories = ["Story", "Contact", "Character", "Task"];
    private static readonly string[] StatusNames =
        ["idle", "queued", "running", "completed", "blocked", "unavailable", "faulted"];

    private ViseContext Context => menu.Context;
    private bool _available, _running, _watchedPass;
    private uint[] _nodes = [];
    private uint _watched, _confirmNode;
    private double _clock, _confirmUntil, _nextPoll;

    internal void Register()
    {
        menu.Dynamic("story_flow_active", "STORY FLOW / ACTIVE NODES", (page, _) => Active(page));
        menu.Dynamic(ActivePrefix + "*", "ACTIVE STORY NODE", ActiveDetail);
        menu.Dynamic("story_flow_all", "STORY FLOW / ALL CHAPTERS", (page, _) => Chapters(page, 0));
        for (int i = 1; i <= 5; i++)
        {
            int chapter = i;
            menu.Dynamic("story_flow_chapter_" + chapter, "STORY FLOW / CHAPTER " + chapter, (page, _) => Chapters(page, chapter));
        }
        menu.Dynamic(NodePrefix + "*", "FLOW NODE", Detail);
    }

    private static string Hex(uint value) => $"0x{value:X8}";
    private static StoryMission? Find(uint node) => Catalogs.StoryMissions.FirstOrDefault(m => m.Node == node);
    private static string Label(uint node) =>
        Find(node) is { Title.Length: > 0 } mission ? $"{mission.Title} ({Hex(node)})" : "Flow node " + Hex(node);

    private static string SkipWarning(uint node) => node == MeetTheHeders
        ? "Skipping Meet the Heders can leave Lorena's BuckMe payee missing and block the Halifax quest. " +
          "If the car is stuck in the moving truck, try pumping LT to reverse out."
        : "Skipping missions can skip side-task setup. Skipping Meet the Heders can break Send money to Lorena and the Halifax quest.";

    private bool TryStatus(out uint node, out int status)
    {
        var result = Context.Call(FlowState);
        bool ok = result.Ok && result.Count >= 2;
        node = ok ? result.UInt32 : 0;
        status = ok ? unchecked((int)result.High) : 0;
        return ok;
    }

    internal bool Pending() => TryStatus(out _, out int status) && status is 1 or 2;

    private void Snapshot(bool refresh)
    {
        if (refresh) Context.Call(FlowRefresh);
        var running = Context.Call(FlowIsRunning);
        var count = Context.Call(ActiveCount);
        _available = running.Ok && count.Ok;
        _running = _available && running.Bool;
        var nodes = new List<uint>();
        if (_available)
            for (uint i = 0; i < Math.Min(count.UInt32, 4096); i++)
            {
                var node = Context.Call(ActiveNode, i);
                if (!node.Ok) break;
                if (node.UInt32 != 0) nodes.Add(node.UInt32);
            }
        bool changed = !nodes.SequenceEqual(_nodes);
        _nodes = [.. nodes];
        if (changed && menu.CurrentPage is { } page && (page == "story_flow_active" || page.StartsWith(ActivePrefix, StringComparison.Ordinal)))
            menu.Refresh();
    }

    private void RefreshNow()
    {
        Snapshot(refresh: true);
        menu.Toast(_available ? $"Story Flow refreshed ({_nodes.Length} active)" : "Story Flow inspection is unavailable in this session");
    }

    internal void Tick(double seconds)
    {
        _clock += seconds;
        if (menu.Open && menu.CurrentPage is { } page &&
            (page is "story_flow_active" or "world_missions" || page.StartsWith(ActivePrefix, StringComparison.Ordinal)) &&
            _clock >= _nextPoll)
        {
            _nextPoll = _clock + 1;
            Snapshot(refresh: false);
        }
        if (_watched == 0 || !TryStatus(out uint node, out int status)) return;
        if (node == _watched)
        {
            if (status is 1 or 2) return;
            string name = status >= 0 && status < StatusNames.Length ? StatusNames[status] : "unknown";
            menu.Toast($"{(_watchedPass ? "Story Flow pass " : "Story Flow ")}{name} for {Hex(_watched)}");
            Snapshot(refresh: false);
        }
        _watched = 0;
        _watchedPass = false;
    }

    internal void CatalogRows(Page page)
    {
        page.Section("STORY FLOW (1.0.2.1)");
        page.Link("Active Story Nodes", "Inspect or pass active story nodes. Skipping missions can skip side-task setup.",
            "story_flow_active", () => !_available ? "INSPECT" : $"{_nodes.Length} | {(_running ? "RUN" : "PAUSED")}");
        page.Link("Search All Flow Nodes",
            "Search by title, chapter, category, ID or hash. Story jumps can skip side-task setup.",
            "story_flow_all", () => Catalogs.StoryMissions.Count.ToString());
        for (int chapter = 1; chapter <= 5; chapter++)
            page.Submenu("Chapter " + chapter, "Browse story nodes by category. Story jumps can skip side-task setup.",
                "story_flow_chapter_" + chapter);
    }

    private void RefreshRow(Page page, string help, Func<string> badge) =>
        page.Live("Refresh Active Story Nodes", help, badge, RefreshNow);

    private void Active(Page page)
    {
        Snapshot(refresh: false);
        page.Section("ACTIVE STORY FLOW (1.0.2.1)");
        RefreshRow(page, "Samples FlowContext active nodes and runner state on the 1.0.2.1 story thread via VISE::_FLOW_REFRESH.",
            () => !_available ? "UNAVAILABLE" : $"{(_running ? "RUNNING" : "PAUSED")} ({_nodes.Length})");
        page.Section($"ACTIVE STORY NODES ({_nodes.Length})");
        if (_nodes.Length == 0)
        {
            page.Action(_available ? "No Active Story Nodes" : "Story Flow Snapshot Pending",
                _available ? "No active nodes are currently present in FlowContext. Press Refresh above to re-sample."
                    : "Enter gameplay on 1.0.2.1 and press Refresh Active Story Nodes above.",
                RefreshNow, badge: _available ? "0" : "WAIT");
            return;
        }
        // Named nodes first, otherwise in runner order.
        foreach (uint node in _nodes.OrderBy(n => Find(n) is { Title.Length: > 0 } ? 0 : 1))
        {
            var mission = Find(node);
            string title = mission is { Title.Length: > 0 } ? mission.Title : "Flow node " + Hex(node);
            string help = mission == null ? $"Active story graph node {Hex(node)} (unnamed in catalog)."
                : $"Chapter {mission.Chapter} / {mission.Category} | {Hex(node)}{(mission.Id.Length > 0 ? " | " + mission.Id : "")}";
            string badge = mission == null ? "ACTIVE" : "CH " + mission.Chapter;
            page.Link(title, help, $"{ActivePrefix}{node:X8}", () => badge);
        }
    }

    private void PassRow(Page page, uint node, string help, Func<string> badge) =>
        page.Live("Skip / Pass Active Node", help,
            () => _confirmNode == node && _clock <= _confirmUntil ? "CONFIRM (3S)" : badge(), () => Pass(node));

    private void ActiveDetail(Page page, string suffix)
    {
        if (suffix.Length is 0 or > 8 || !uint.TryParse(suffix, NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture, out uint node) || node == 0)
            return;
        var mission = Find(node);
        page.Section(mission == null ? "ACTIVE STORY NODE / " + Hex(node) : $"CHAPTER {mission.Chapter} / {mission.Category}");
        if (mission is { Title.Length: > 0 }) page.Status(() => mission.Title);
        string help = SkipWarning(node) +
            " Marks this node complete. Press twice within 3 seconds to confirm. Requires free roam. Use a separate save slot.";
        if (mission is { Id.Length: > 0 }) help += $" Content ID: {mission.Id}.";
        PassRow(page, node, help, () => _nodes.Contains(node) ? "PASS (0)" : "STALE");
        RefreshRow(page, "Re-samples active nodes on the story thread to verify whether this node completed.",
            () => _nodes.Contains(node) ? "ACTIVE" : "NOT ACTIVE");
    }

    private void Chapters(Page page, int chapter)
    {
        for (int current = 1; current <= 5; current++)
        {
            if (chapter != 0 && current != chapter) continue;
            foreach (string category in Categories)
            {
                string group = $"Chapter {current} / {category}";
                bool started = false;
                for (int i = 0; i < Catalogs.StoryMissions.Count; i++)
                {
                    var mission = Catalogs.StoryMissions[i];
                    if (mission.Chapter != current || mission.Category != category) continue;
                    if (!started) page.Section(group);
                    started = true;
                    string title = mission.Title.Length > 0 ? mission.Title : "Flow node " + Hex(mission.Node);
                    string help = $"{group} | {Hex(mission.Node)}{(mission.Id.Length > 0 ? " | " + mission.Id : "")}";
                    if (mission.SelfStart) page.Link(title, help, NodePrefix + i, () => "AUTO-START");
                    else page.Submenu(title, help, NodePrefix + i);
                }
            }
        }
    }

    private void Detail(Page page, string suffix)
    {
        if (!int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out int index) ||
            index >= Catalogs.StoryMissions.Count)
            return;
        var mission = Catalogs.StoryMissions[index];
        page.Section($"CHAPTER {mission.Chapter} / {mission.Category}");
        page.Action("Run Story Flow",
            SkipWarning(mission.Node) + " Advances the story to this node. Use a separate save slot. " +
            (mission.SelfStart ? "This node can start on its own." : "Follow the game's mission prompt."),
            () => Run(mission.Node), badge: Hex(mission.Node));
        if (_nodes.Contains(mission.Node))
            PassRow(page, mission.Node, SkipWarning(mission.Node) +
                " Marks this node complete. Press twice within 3 seconds to confirm. Use a separate save slot.",
                () => "ACTIVE | PASS");
    }

    private void Run(uint node)
    {
        if (menu.Disguised())
        {
            menu.Toast("Restore your story protagonist before using Story Flow");
            return;
        }
        var active = Context.Call(MissionActive);
        if (!active.Ok)
        {
            menu.Toast("Story Flow is unavailable in this session");
            return;
        }
        if (active.Bool || missionBusy())
        {
            menu.Toast("Story Flow requires free roam and a settled mission teardown");
            return;
        }
        var result = Context.Call(FlowRun, node);
        if (!result.Ok) menu.Toast("Story Flow is unavailable in this session");
        else if (!result.Bool) menu.Toast("Story Flow blocked by an active mission, flow request or teardown");
        else
        {
            (_watched, _watchedPass) = (node, false);
            menu.Toast("Story Flow queued for " + Hex(node));
        }
    }

    private void Pass(uint node)
    {
        if (_confirmNode != node || _clock > _confirmUntil)
        {
            (_confirmNode, _confirmUntil) = (node, _clock + 3);
            menu.Toast($"Press again within 3s to skip/pass {Label(node)} (code 0)");
            return;
        }
        _confirmNode = 0;
        if (menu.Disguised())
        {
            menu.Toast("Restore your story protagonist before using Story Flow");
            return;
        }
        if (!_nodes.Contains(node))
        {
            menu.Toast("Story node is no longer active. Refresh Active Story Nodes and try again.");
            return;
        }
        var active = Context.Call(MissionActive);
        if (!active.Ok)
        {
            menu.Toast("Story Flow pass is unavailable in this session");
            return;
        }
        if (active.Bool)
        {
            menu.Toast("Story Flow pass requires a ticking runner (not mid-mission)");
            return;
        }
        var result = Context.Call(PassNode, node, 0);
        if (!result.Ok) menu.Toast("Story Flow pass is unavailable in this session");
        else if (!result.Bool) menu.Toast("Story Flow pass blocked by an active mission or pending flow request");
        else
        {
            (_watched, _watchedPass) = (node, true);
            menu.Toast("Story Flow pass queued for " + Label(node));
        }
    }
}
