using System.Globalization;
using System.Numerics;
using Vise;
using ViseMenu.Data;
using ViseMenu.Framework;
using ViseMenu.Pages.Self;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Missions;

internal sealed class Missions : IMenuArea
{
    private const string DetailPrefix = "mission_detail_";
    private const double TeardownCooldown = 30, StreamTimeout = 10;
    private const ulong FlagSetterRva = 0x03E95DE0, ProgramTableRva = 0x0AB76980, ProgramCountRva = 0x0AB76988;
    private static readonly string[] StageModes = ["Stage 1", "Stage 0 (Opening)", "Custom Stage Hash"];

    private sealed record ActiveThread(int Id, MissionEntry Mission);
    private readonly record struct Program(bool Loaded, uint Script, uint Entries, bool HasEntry, uint EntryHash, uint EntryArgs);

    private Menu _menu = null!;
    private ViseContext Context => _menu.Context;
    private StoryFlow _story = null!;
    private Dictionary<uint, MissionEntry>? _byScript;

    private int _stageMode;
    private uint _customStage;
    private bool _allowRisky, _flag, _flagReadable;
    private double _cooldown, _pollTimer;
    private ActiveThread[] _threads = [];
    private Program _inspected;

    private bool _streaming, _launchWhenReady;
    private uint _requested, _streamHash, _stageHash;
    private int _streamIndex;
    private double _streamElapsed;

    public void Register(Menu menu)
    {
        _menu = menu;
        _story = new StoryFlow(menu, () => _cooldown > 0 || _streaming || ScanThreads().Length > 0);
        menu.Dynamic("world_missions", "MISSION REPLAY / STAGE LAUNCHER", (page, _) => Root(page));
        menu.Dynamic("world_missions_verified", "VERIFIED MISSIONS (1.0.2.1)", (page, _) => List(page, verified: true));
        menu.Dynamic("world_missions_all", "SCRIPT STAGES", (page, _) => List(page, verified: false));
        menu.Dynamic(DetailPrefix + "*", "MISSION", Detail);
        _story.Register();
    }

    private static string Badge(MissionEntry mission) => mission.Tier.Split(':')[^1] switch
    {
        "VerifiedWorking" => "VERIFIED",
        "Untested" => "UNTESTED",
        "NeedsLauncher" => "LAUNCHER",
        "NoThread" => "NO THREAD",
        "KnownCrash" => "CRASH RISK",
        _ => "UNKNOWN",
    };

    private static uint ScriptHash(MissionEntry mission) => ViseContext.Joaat(mission.ScriptName);
    private static string Hex(uint value) => $"0x{value:X8}";

    private uint Stage(MissionEntry mission) => _stageMode switch
    {
        0 => mission.HasStage1 ? mission.Stage1Hash : 0,
        2 => _customStage,
        _ => 0,
    };

    private bool ReadMissionFlag(out bool active)
    {
        active = false;
        var memory = _menu.Memory;
        Span<byte> code = stackalloc byte[15];
        if (!memory.Available || !memory.Resolve(FlagSetterRva, 15, out ulong setter) || !memory.ReadBytes(setter, code))
            return false;
        // cmp [flag], cl; je +6; mov [flag], cl; ret
        if (code[0] != 0x38 || code[1] != 0x0D || code[6] != 0x74 || code[7] != 0x06 || code[8] != 0x88 ||
            code[9] != 0x0D || code[14] != 0xC3)
            return false;
        ulong flag = unchecked(setter + 6 + (ulong)(long)BitConverter.ToInt32(code[2..]));
        ulong again = unchecked(setter + 14 + (ulong)(long)BitConverter.ToInt32(code[10..]));
        if (flag != again || !memory.Read(flag, out byte value)) return false;
        active = value != 0;
        return true;
    }

    private Program Inspect(uint script)
    {
        var memory = _menu.Memory;
        if (script == 0 || !memory.Available || !memory.ReadRva(ProgramTableRva, out ulong table) ||
            !memory.ReadRva(ProgramCountRva, out ushort count) || table == 0 || count is 0 or > 4096)
            return default;
        for (int low = 0, high = count - 1; low <= high;)
        {
            int middle = (low + high) / 2;
            ulong slot = table + (ulong)middle * 16;
            if (!memory.Read(slot, out uint hash)) return default;
            if (hash < script) low = middle + 1;
            else if (hash > script) high = middle - 1;
            else
            {
                if (!memory.Read(slot + 8, out ulong program) || program == 0 ||
                    !memory.Read(program + 0x10, out uint own) || own != script ||
                    !memory.Read(program + 0xC8, out uint entries))
                    return default;
                if (entries == 0 || !memory.Read(program + 0x100, out ulong list) || list == 0 ||
                    !memory.Read(list, out uint entry) || !memory.Read(list + 8, out uint args))
                    return new(true, script, entries, false, 0, 0);
                return new(true, script, entries, true, entry, args);
            }
        }
        return default;
    }

    private ActiveThread[] ScanThreads()
    {
        _byScript ??= Catalogs.MissionCatalog.GroupBy(ScriptHash).ToDictionary(g => g.Key, g => g.First());
        var found = new List<ActiveThread>();
        if (!Context.Call(SCRIPT_THREAD_ITERATOR_RESET).Ok) return [];
        for (int i = 0; i < 256; i++)
        {
            int id = Context.Call(SCRIPT_THREAD_ITERATOR_GET_NEXT_THREAD_ID).Int32;
            if (id == 0) break;
            uint script = Context.Call(GET_NAME_OF_SCRIPT_WITH_THIS_ID, id).UInt32;
            if (_byScript.TryGetValue(script, out var mission)) found.Add(new(id, mission));
        }
        return [.. found];
    }

    // The guard messages and their order follow upstream evaluate_mission_launch_guard.
    private string? Refusal(MissionEntry mission, bool flag, bool threads, bool inStore, uint entryArgs)
    {
        if (flag)
            return "Blocked: Active mission flag detected. Finish or exit the active mission first to protect your save.";
        if (threads)
            return "Blocked: A story mission thread is already running. Exit it cleanly before launching another.";
        if (_cooldown > .01)
            return $"Blocked: Wait {Math.Ceiling(_cooldown)}s for streaming teardown cooldown (prevents back-to-back mission restart crash).";
        if (Badge(mission) == "CRASH RISK" && !_allowRisky)
            return "Blocked: This mission is marked Known Crash on 1.0.2.1. Enable 'Allow Known-Risk Missions' to override.";
        if (!inStore) return "Mission script hash was not found in the 1.0.2.1 streaming script store.";
        if (entryArgs >= 1)
            return "Safe Guard: Script entry requires a same-session RAGE GC launch descriptor (0xD1BA5181F20C7C5C). " +
                "Refusing null/unmanaged call to prevent crash; use 'Warp to Mission Start' to trigger it naturally.";
        return null;
    }

    private bool FreeRoam(out bool flag)
    {
        if (ReadMissionFlag(out flag) && !_story.Pending() && !_menu.Disguised()) return true;
        _menu.Toast("Mission launch requires free roam as a story protagonist");
        return false;
    }

    private void Release()
    {
        if (_requested != 0) Context.Call(SET_SCRIPT_WITH_NAME_HASH_AS_NO_LONGER_NEEDED, _requested);
        _requested = 0;
        _streaming = false;
    }

    private void Request(int index, bool launch)
    {
        var mission = Catalogs.MissionCatalog[index];
        uint script = ScriptHash(mission), stage = Stage(mission);
        if (launch)
        {
            if (!FreeRoam(out bool flag)) return;
            bool exists = Context.Call(DOES_SCRIPT_WITH_NAME_HASH_EXIST, script).Bool ||
                Context.Call(HAS_SCRIPT_WITH_NAME_HASH_LOADED, script).Bool;
            // The entry arguments are checked again once the script is loaded.
            if (Refusal(mission, flag, (_threads = ScanThreads()).Length > 0, exists, 0) is { } refusal)
            {
                _menu.Toast(refusal);
                return;
            }
        }
        if (_requested != script) Release();
        (_streamIndex, _streamHash, _stageHash, _launchWhenReady, _streamElapsed) = (index, script, stage, launch, 0);
        _streaming = false;
        if (Context.Call(HAS_SCRIPT_WITH_NAME_HASH_LOADED, script).Bool) Loaded();
        else if (!Context.Call(DOES_SCRIPT_WITH_NAME_HASH_EXIST, script).Bool)
            _menu.Toast($"Script not in 1.0.2.1 store: {mission.ScriptName} ({Hex(script)})");
        else
        {
            Context.Call(REQUEST_SCRIPT_WITH_NAME_HASH_ASYNC, script, 0ul, 0);
            _requested = script;
            _streaming = true;
            _menu.Toast($"Streaming script {mission.ScriptName} ({Hex(script)})...");
        }
    }

    private void Loaded()
    {
        var mission = Catalogs.MissionCatalog[_streamIndex];
        var program = _inspected = Inspect(_streamHash);
        if (!_launchWhenReady)
        {
            _menu.Toast(program.Loaded
                ? $"Loaded {mission.MissionName} ({mission.ScriptName}): {program.Entries} entries, argCount={program.EntryArgs}"
                : $"Loaded {mission.MissionName} ({mission.ScriptName})");
            return;
        }
        if (!FreeRoam(out bool flag)) return;
        uint args = program is { Loaded: true, HasEntry: true } ? program.EntryArgs : 1;
        if (_stageHash != 0) args = Math.Max(args, 1);
        if (Refusal(mission, flag, ScanThreads().Length > 0, true, args) is { } refusal)
        {
            _menu.Toast(refusal);
            return;
        }
        int thread = Context.Call(START_NEW_SCRIPT_WITH_NAME_HASH, _streamHash, 0ul, program.EntryHash).Int32;
        if (thread == 0)
        {
            _menu.Toast("Script start returned no thread for " + mission.MissionName);
            return;
        }
        Context.Call(SET_PROGRAM_GUID_FOR_THREAD, thread, new NativeHandle(_streamHash, 0), _streamHash);
        Context.Call(SETUP_SCRIPT_THREAD_PAUSED, thread, false);
        _pollTimer = 0;
        _menu.Toast($"Started {mission.MissionName} (TID {thread}, stage {(_stageHash != 0 ? Hex(_stageHash) : "Stage 0")})");
    }

    private bool OnPage() => _menu.Open && _menu.CurrentPage is { } page &&
        (page.StartsWith("world_missions", StringComparison.Ordinal) || page.StartsWith(DetailPrefix, StringComparison.Ordinal));

    public void Tick(double seconds)
    {
        _cooldown = Math.Max(0, _cooldown - seconds);
        if (OnPage() || _streaming)
        {
            if ((_pollTimer -= seconds) <= 0) Poll();
        }
        else _pollTimer = 0;

        if (_streaming)
        {
            _streamElapsed += seconds;
            if (Context.Call(HAS_SCRIPT_WITH_NAME_HASH_LOADED, _streamHash).Bool)
            {
                _streaming = false;
                Loaded();
            }
            else if (_streamElapsed >= StreamTimeout)
            {
                Release();
                _menu.Toast("Timed out streaming mission script " + Hex(_streamHash));
            }
        }
        _story.Tick(seconds);
    }

    private void Poll()
    {
        _pollTimer = 1;
        bool readable = ReadMissionFlag(out bool flag);
        var threads = ScanThreads();
        bool changed = !threads.SequenceEqual(_threads) || readable && flag != _flag;
        _flagReadable = readable;
        if (readable) _flag = flag;
        _threads = threads;
        if (changed && _menu.CurrentPage == "world_missions") _menu.Refresh();
    }

    private void Root(Page page)
    {
        Poll();
        page.Section("SAVE SAFETY & ACTIVE MISSION STATUS");
        page.Live("Mission Guard Status",
            "Active missions block new launches to protect story saves. A 30s teardown cooldown runs after stopping a mission.",
            () => _cooldown > .01 ? $"WAIT {Math.Ceiling(_cooldown)}s" : !_flagReadable ? "OFFLINE" : _flag ? "MISSION ON" : "FREE ROAM",
            () =>
            {
                Poll();
                _menu.Toast("Refreshed live mission flag & active script threads");
            });
        foreach (var thread in _threads)
        {
            string name = thread.Mission.MissionName;
            page.Action($"Active: {name} (TID {thread.Id})",
                "Press Enter to request graceful thread exit (_REQUEST_THREAD_EXIT) + clear mission flag (starts 30s teardown cooldown).",
                () =>
                {
                    Context.Call(REQUEST_THREAD_EXIT, thread.Id);
                    Context.Call(SET_MISSION_FLAG, false);
                    (_cooldown, _pollTimer) = (TeardownCooldown, 0);
                    _menu.Toast($"Requested graceful exit for {name} (30s cooldown started)");
                }, badge: "EXIT");
        }
        if (_threads.Length == 0 && _flag)
            page.Action("Clear Stuck Mission Flag (SET_MISSION_FLAG=false)",
                "Manually clears g_missionFlag only if a mission ended abnormally with no active mission thread.", () =>
                {
                    Context.Call(SET_MISSION_FLAG, false);
                    (_cooldown, _pollTimer) = (TeardownCooldown, 0);
                    _menu.Toast("Cleared mission flag (30s teardown cooldown started)");
                }, badge: "CLEAR");

        page.Section("STAGE PICKER & LAUNCH OPTIONS");
        page.Choice("Default Launch Stage",
            "Stage jumps require a managed launch descriptor. Use Story Flow for a story-controlled start.",
            StageModes, () => _stageMode, v => _stageMode = v);
        page.Text("Custom Stage Hash (0xHEX or Name)",
            "Used when Default Launch Stage is set to 'Custom Stage Hash'. Accepts 0xHEX or stage string (joaat32).",
            () => _customStage != 0 ? Hex(_customStage) : "", text =>
            {
                if (!Animations.Animations.TryHash(text, out uint hash))
                {
                    _menu.Toast("Invalid stage hash input");
                    return;
                }
                (_customStage, _stageMode) = (hash, 2);
                _menu.Toast("Custom stage hash set: " + Hex(hash));
            });
        page.Toggle("Allow Known-Risk Missions",
            "OFF (recommended) blocks Pipework, Coming Home, Clear Skies, and Just Moved In (known 1.0.2.1 crashes).",
            () => _allowRisky, v =>
            {
                _allowRisky = v;
                _menu.Toast(v ? "Warning: Known-risk missions unlocked" : "Known-risk missions protected");
            });

        _story.CatalogRows(page);
        page.Section("SCRIPT STAGE TABLES (1.0.2.1)");
        page.Link("Verified Working Missions (Tested on 1.0.2.1)",
            "17 story missions verified in-game on 1.0.2.1 with Stage 1 hashes and trigger warps.",
            "world_missions_verified", () => Catalogs.MissionCatalog.Count(m => Badge(m) == "VERIFIED").ToString());
        page.Link("Script Stage Catalog (Search with /)",
            "Browse the 105 documented mission scripts, Stage 1 hashes and available start warps.",
            "world_missions_all", () => Catalogs.MissionCatalog.Count.ToString());
    }

    private void List(Page page, bool verified)
    {
        for (int i = 0; i < Catalogs.MissionCatalog.Count; i++)
        {
            var mission = Catalogs.MissionCatalog[i];
            string badge = Badge(mission);
            if (verified && badge != "VERIFIED") continue;
            page.Link(mission.MissionName,
                $"Script: {mission.ScriptName} ({Hex(ScriptHash(mission))}) | Stage 1: " +
                $"{(mission.HasStage1 ? Hex(mission.Stage1Hash) : "none")}{(mission.HasWarpCoords ? " | Start Warp Available" : "")}",
                DetailPrefix + i, () => badge);
        }
    }

    private void Detail(Page page, string suffix)
    {
        if (!int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out int index) ||
            index >= Catalogs.MissionCatalog.Count)
        {
            page.Status(() => "MISSION NOT FOUND");
            return;
        }
        var mission = Catalogs.MissionCatalog[index];
        uint script = ScriptHash(mission);
        string stage1 = mission.HasStage1 ? Hex(mission.Stage1Hash) : "none (stage 0 only)";
        page.Section(mission.MissionName);
        page.Live("Script Metadata",
            $"Bare script: {mission.ScriptName} ({Hex(script)}) | Tier: {Badge(mission)} | Stage 1 hash: {stage1}",
            () => _inspected.Loaded && _inspected.Script == script ? $"LOADED ({_inspected.EntryArgs} arg)" : Badge(mission),
            () => { });
        page.Choice("Stage To Launch",
            "Pick the opening or inspect a stage hash. Non-opening starts require a managed launch descriptor.",
            [
                mission.HasStage1 ? $"Stage 1 ({Hex(mission.Stage1Hash)})" : "Stage 1 (N/A)",
                "Stage 0 (Opening)",
                _customStage != 0 ? $"Custom ({Hex(_customStage)})" : "Custom (unset)",
            ], () => _stageMode, v => _stageMode = v);
        page.Live("Launch Mission at Selected Stage",
            "Checks mission state and inspects the script. Only an argument-free opening can launch directly.",
            () => Stage(mission) is var stage and not 0 ? Hex(stage) : "STAGE 0", () => Request(index, launch: true));
        page.Action("Preload & Inspect Script Program (Single Async)",
            "Streams only this script via _REQUEST_SCRIPT_WITH_NAME_HASH_ASYNC and reads its live 1.0.2.1 entry table.",
            () => Request(index, launch: false), badge: "STREAM");
        if (mission.HasWarpCoords)
            page.Action("Warp to Mission Start Area",
                string.Create(CultureInfo.InvariantCulture,
                    $"Teleports near {mission.MissionName} start trigger ({mission.WarpX:0.0}, {mission.WarpY:0.0}, {mission.WarpZ:0.0}) so open-world intro scenes & launchers stream in cleanly."),
                () => _menu.WithPlayer(_ => _menu.Waypoint.Start(
                    new Vector3(mission.WarpX, mission.WarpY, mission.WarpZ + 1.5f), mission.MissionName, ground: true)),
                badge: "WARP");
    }

    public void Restore()
    {
        if (Context.CanInvokeNatives) Release();
    }
}
