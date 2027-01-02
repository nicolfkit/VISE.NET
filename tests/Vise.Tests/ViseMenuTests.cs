using System.Collections;
using System.Reflection;
using System.Runtime.Loader;
using Vise.Host;

internal static unsafe partial class Program
{
    private const uint Insert = 45;

    private static void CheckViseMenu()
    {
        CheckViseMenuGate();
        CheckViseMenuPagesAndRestore();
        CheckViseMenuInputLock();
        CheckViseMenuReloadLock();
        CheckViseMenuScenarios();
        CheckViseMenuCrashGuard();
        CheckViseMenuReloadEffects();
        CheckViseMenuDamagedSettings();
    }

    private static void CheckViseMenuGate()
    {
        using var install = new Install();
        install.Add("ViseMenu");
        install.Run(() =>
        {
            ExpectLog("VISE Menu needs natives and target build 1.0.2.1");
            Press(F4);
            Require(Frame().All(c => c.Text != "MAIN MENU"), "ViseMenu opened without natives");
        });
        install.Run(() =>
        {
            ExpectLog("VISE Menu needs natives and target build 1.0.2.1");
            Press(F4);
            Require(Frame().All(c => c.Text != "MAIN MENU"), "ViseMenu opened on the wrong build");
        }, natives: NativeSupport.Available, gameNatives: true, build: "1.0.2.2");
        Console.WriteLine("PASS ViseMenu stays inactive without natives or build 1.0.2.1");
    }

    private static void CheckViseMenuPagesAndRestore()
    {
        using var install = new Install();
        install.Add("ViseMenu");
        install.Run(() =>
        {
            MockHost.Watch.UnionWith([MockHost.SetMaxWantedLevel, MockHost.SetPoliceIgnorePlayer]);
            MockHost.Tick(0.125);
            Require(Frame().Length == 0, "ViseMenu started open");
            Press(F4);
            ExpectText(Frame(), "MAIN MENU", "Wanted Level", "Settings");
            Require(MockHost.DisabledControls.Count == UpstreamLock().Count() && MockHost.DisabledControls.ToHashSet().SetEquals(UpstreamLock()),
                "Open ViseMenu did not disable upstream's controls once each");

            int pages = WalkRegisteredPages();
            Require(pages >= 40, $"Expected the registered ViseMenu pages to build, saw {pages}");
            Console.WriteLine($"ViseMenu built {pages} registered pages");

            SelectMenuLabel("Wanted Level");
            Press(Enter);
            ExpectText(Frame(), "WANTED LEVEL", "Never Wanted", "Police Ignore Player");
            SelectMenuLabel("Never Wanted");
            Press(Enter);
            MockHost.Tick(0.125);
            Require(Watched(MockHost.SetMaxWantedLevel, 0), "Never Wanted did not cap the wanted level");
            SelectMenuLabel("Police Ignore Player");
            Press(Enter);
            MockHost.Tick(0.125);
            Require(Watched(MockHost.SetPoliceIgnorePlayer, 1), "Police Ignore Player was not applied");

            Press(Insert);
            Require(Frame().All(c => c.Text != "WANTED LEVEL"), "Insert did not close ViseMenu");
            Press(F4);
            ExpectText(Frame(), "WANTED LEVEL");

            var loader = NamedLoader("ViseMenu");
            MockHost.WatchedCalls.Clear();
            Navigate(F3, Enter, Enter); // disable ViseMenu on a tick so restore can run
            Require(Watched(MockHost.SetMaxWantedLevel, 5), "Disabling ViseMenu did not restore the wanted cap");
            Require(Watched(MockHost.SetPoliceIgnorePlayer, 0), "Disabling ViseMenu did not clear police ignore");
            Press(F4);
            Require(Frame().All(c => c.Text != "MAIN MENU"), "Disabled ViseMenu still opened");
            ExpectCollectedNamed(loader, "ViseMenu");
        }, natives: NativeSupport.Available, gameNatives: true);
        Console.WriteLine("PASS ViseMenu loads, F4 opens, every registered page builds, disable restores");

    }

    private static void CheckViseMenuInputLock()
    {
        const ulong SetPlayerControl = 0xD9EE36D7A7D55161;
        using var install = new Install();
        install.Add("ViseMenu");
        // config/ViseMenu -> three up is the runner folder that may hold vise.ini.
        string ini = Path.GetFullPath(Path.Combine(install.Config, "ViseMenu", "..", "..", "..", "vise.ini"));
        Require(Path.GetDirectoryName(ini) == install.Runner, "vise.ini is outside the test's runner folder: " + ini);
        Require(!File.Exists(ini), "A vise.ini is already there: " + ini);
        const string Before = "[luau]\nlock_game_input = true\n[vise]\r\n  Lock_Game_Input = 0 ; keep me\r\nother=1\r\n";
        try
        {
            File.WriteAllText(ini, Before);
            install.Run(() =>
            {
                MockHost.Watch.Add(SetPlayerControl);
                MockHost.Tick(0.125);
                MockHost.DisabledControls.Clear();
                MockHost.WatchedCalls.Clear();
                Press(F4);
                ExpectText(Frame(), "MAIN MENU");
                MockHost.Tick(0.125);
                Require(MockHost.DisabledControls.Count == 0 && MockHost.WatchedCalls.Count == 0,
                    "vise.ini did not turn the input lock off");
                Require(File.ReadAllText(ini) == Before, "Loading rewrote vise.ini");

                SelectMenuLabel("Settings");
                Press(Enter);
                SelectMenuLabel("Lock Game Input");
                Press(Enter);
                MockHost.Tick(0.125);
                Require(Watched(SetPlayerControl, 0) && MockHost.WatchedCalls[^1].Args[1] == 0, "Lock was not applied");
                MockHost.DisabledControls.Clear();
                MockHost.Tick(0.125);
                Require(MockHost.DisabledControls.Count == UpstreamLock().Count(), "Lock did not disable game controls");
                Require(File.ReadAllText(ini) == Before.Replace("= 0 ;", "= true ;"), "vise.ini was not updated in place");

                MockHost.WatchedCalls.Clear();
                Press(Enter); // ticks: the change applies with the menu still open
                Require(MockHost.WatchedCalls.Count == 1 && MockHost.WatchedCalls[0].Args[1] == 1,
                    "Turning the lock off while open did not restore control");
                MockHost.DisabledControls.Clear();
                MockHost.Tick(0.125);
                Require(MockHost.DisabledControls.Count == 0, "Controls stayed disabled with the lock off");
                Require(File.ReadAllText(ini).Contains("= false ;"), "vise.ini kept the old value");
            }, natives: NativeSupport.Available, gameNatives: true);

            File.Delete(ini);
            install.Run(() =>
            {
                MockHost.Tick(0.125);
                Press(F4);
                SelectMenuLabel("Settings");
                Press(Enter);
                SelectMenuLabel("Lock Game Input");
                MockHost.DisabledControls.Clear();
                MockHost.Tick(0.125);
                Require(MockHost.DisabledControls.Count == 0, "Lock Game Input was not persisted");
                Require(!File.Exists(ini), "Created a vise.ini");
            }, natives: NativeSupport.Available, gameNatives: true);
        }
        finally { File.Delete(ini); }
        Console.WriteLine("PASS ViseMenu Lock Game Input: vise.ini override, toggle while open, persistence");
    }

    // v1.3.0 trainer.cpp, groups 0 and 2.
    private static IEnumerable<(ulong, ulong)> UpstreamLock() =>
        from name in """
            GAME_MENU_UP GAME_MENU_DOWN GAME_MENU_LEFT GAME_MENU_RIGHT GAME_MENU_ACCEPT GAME_MENU_CANCEL
            GAME_MENU_OPTION GAME_MENU_TAB_LEFT GAME_MENU_TAB_RIGHT FRONTEND_UP FRONTEND_DOWN FRONTEND_LEFT
            FRONTEND_RIGHT FRONTEND_ACCEPT FRONTEND_CANCEL FRONTEND_X FRONTEND_Y PHONE CELLPHONE_CANCEL HUD_SPECIAL
            SPECIAL_ABILITY JUMP SPRINT ENTER VEH_EXIT ATTACK AIM MELEE_ATTACK_LIGHT MELEE_ATTACK_HEAVY RELOAD
            OPEN_WHEEL_MENU CONTEXT CONTEXT_Y COVER VEH_ATTACK VEH_AIM VEH_HORN VEH_HANDBRAKE MOVE_LR MOVE_UD
            MOVE_UP_ONLY MOVE_DOWN_ONLY MOVE_LEFT_ONLY MOVE_RIGHT_ONLY DUCK DIVE LOOK_LR LOOK_UD LOOK_BEHIND
            NEXT_CAMERA VEH_MOVE_LR VEH_MOVE_UD VEH_MOVE_LEFT_ONLY VEH_MOVE_RIGHT_ONLY VEH_ACCELERATE VEH_BRAKE
            VEH_ATTACK2 VEH_PASSENGER_ATTACK VEH_PASSENGER_AIM VEH_HEADLIGHT VEH_NEXT_RADIO VEH_PREV_RADIO
            SELECT_WEAPON WEAPON_WHEEL_UD WEAPON_WHEEL_LR WEAPON_WHEEL_NEXT WEAPON_WHEEL_PREV SELECT_NEXT_WEAPON
            SELECT_PREV_WEAPON DRAW_WEAPON ATTACK2 MELEE_ATTACK MELEE_BLOCK MELEE_ATTACK_ALTERNATE CHARACTER_WHEEL
            VEH_SELECT_NEXT_WEAPON VEH_SELECT_PREV_WEAPON CONTEXT_SECONDARY FRONTEND_PAUSE FRONTEND_PAUSE_ALTERNATE
            FRONTEND_LB FRONTEND_RB OPEN_PHONE PHONE_CAMERA PHONE_UP PHONE_DOWN PHONE_LEFT PHONE_RIGHT PHONE_SELECT
            PHONE_CANCEL PHONE_OPTION PHONE_EXTRA_OPTION CELLPHONE_UP CELLPHONE_DOWN CELLPHONE_LEFT CELLPHONE_RIGHT
            CELLPHONE_SELECT CELLPHONE_OPTION CELLPHONE_EXTRA_OPTION CELLPHONE_CAMERA_FOCUS_LOCK CELLPHONE_CAMERA_GRID
            CELLPHONE_CAMERA_SELFIE CELLPHONE_CAMERA_DOF CELLPHONE_CAMERA_EXPRESSION DPAD_UP DPAD_DOWN DPAD_LEFT
            DPAD_RIGHT SCRIPT_PAD_UP SCRIPT_PAD_DOWN SCRIPT_PAD_LEFT SCRIPT_PAD_RIGHT REVEAL_HUD SELECT_RADAR_MODE
            SHOW_SWITCH_CHARACTER TOGGLE_HOLSTER INTERACT_LOCKON
            """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
        from @group in new ulong[] { 0, 2 }
        select (@group, (ulong)Vise.ViseContext.Joaat("INPUT_" + name));

    // A bridge hot reload stops the mod without a tick, then starts a new one in the same process.
    private static void CheckViseMenuReloadLock()
    {
        const ulong SetPlayerControl = 0xD9EE36D7A7D55161;
        using var install = new Install();
        install.Add("ViseMenu");
        string marker = Path.Combine(install.Config, "ViseMenu", "player.locked");
        string Enabled() => string.Join(",", MockHost.WatchedCalls.Select(c => c.Args[1]));
        void Run(Action test) => install.Run(() =>
        {
            MockHost.Watch.Add(SetPlayerControl);
            test();
        }, natives: NativeSupport.Available, gameNatives: true);

        Run(() =>
        {
            MockHost.Tick(0.125);
            Press(F4);
            MockHost.Tick(0.125);
            Require(Watched(SetPlayerControl, 0) && MockHost.WatchedCalls[^1].Args[1] == 0, "The menu did not lock");
            MockHost.WatchedCalls.Clear();
        });
        Require(Enabled() == "" && File.Exists(marker), "Stopping the bridge called natives or lost the lock: " + Enabled());
        // A second reload before the first tick must leave the unlock pending.
        Run(() => { });
        Require(Enabled() == "" && File.Exists(marker), "A tickless restart consumed the pending unlock");
        Run(() =>
        {
            MockHost.Tick(0.125);
            Require(Enabled() == "1", "The lock was not released after the reload: " + Enabled());
            MockHost.Tick(0.125);
            Require(Enabled() == "1" && !File.Exists(marker), "The lock was released again: " + Enabled());
            MockHost.WatchedCalls.Clear();
            Press(F4);
            Press(F3);
            Require(Enabled() == "0,1" && !File.Exists(marker), "F3 preemption left the game locked: " + Enabled());
        });
        File.WriteAllText(marker, "1 1");
        Run(() =>
        {
            MockHost.Tick(0.125);
            Require(Enabled() == "" && !File.Exists(marker), "Another game's marker was acted on: " + Enabled());
        });
        // Nothing can record the lock, so the player is never locked: only the controls are disabled.
        Directory.CreateDirectory(marker);
        Run(() =>
        {
            MockHost.Tick(0.125);
            Press(F4);
            MockHost.Tick(0.125);
            MockHost.DisabledControls.Clear();
            MockHost.Tick(0.125);
            Require(Enabled() == "", "Locked the player without a recovery marker: " + Enabled());
            Require(MockHost.DisabledControls.Count == UpstreamLock().Count(), "Controls were not disabled without the marker");
            Require(CountLogs("Cannot update the player lock marker") == 1, "The marker failure was not logged once");
        });
        Directory.Delete(marker);
        Console.WriteLine("PASS ViseMenu releases the player lock after a bridge reload");
    }

    // Start settings applied late are still covered by the crash marker, as are saved settings that first
    // take effect when a player appears.
    private static void CheckViseMenuCrashGuard()
    {
        const ulong ammo = 0xFC2FB742A0E6A6F3, cutscene = 0x5729033625EDA6F2, exists = 0xD1F0E9882BD42914;
        using var install = new Install();
        install.Add("ViseMenu");
        string folder = Path.Combine(install.Config, "ViseMenu");
        Directory.CreateDirectory(folder);
        string start = Path.Combine(folder, "start_states.json"), guard = Path.Combine(folder, "config.applying");
        void Ticks(int count)
        {
            for (int i = 0; i < count; i++) MockHost.Tick(0.125);
        }
        File.WriteAllText(start,
            """{"version":1,"start_states":[{"row":"weapon/explosive_ammo","label":"Explosive Ammo","state":"ON"}]}""");
        install.Run(() =>
        {
            MockHost.Watch.Add(ammo);
            MockHost.returns[cutscene] = [1];
            Ticks(500);
            Require(!File.Exists(guard) && !Watched(ammo, 1), "The start setting did not wait for gameplay");
            MockHost.returns[cutscene] = [0];
            Ticks(50);
            Require(Watched(ammo, 1) && File.Exists(guard), "A delayed start setting ran without the crash marker");
            Ticks(500);
            Require(!File.Exists(guard), "The crash marker stayed");
        }, natives: NativeSupport.Available, gameNatives: true);
        File.Delete(start);
        File.WriteAllText(Path.Combine(install.Config, "ViseMenu.json"), """{"SavedInfiniteAmmo":true}""");
        install.Run(() =>
        {
            MockHost.returns[exists] = [0];
            Ticks(500);
            Require(!File.Exists(guard), "The crash marker stayed without a player");
            MockHost.returns[exists] = [1];
            Ticks(1);
            Require(File.Exists(guard), "Saved toggles were applied without the crash marker");
        }, natives: NativeSupport.Available, gameNatives: true);
        // A remembered toggle waits for the player too, and so does its marker.
        File.Delete(Path.Combine(install.Config, "ViseMenu.json"));
        const ulong proofs = 0x9076F4470511F663, vehicle = 0xE5D157829F6B52FE;
        File.WriteAllText(start,
            """{"version":1,"start_states":[{"row":"self/bulletproof","label":"Bulletproof","state":"ON"}]}""");
        install.Run(() =>
        {
            MockHost.Watch.Add(proofs);
            MockHost.returns[exists] = [0];
            Ticks(500);
            Require(MockHost.WatchedCalls.Count == 0 && !File.Exists(guard), "A start setting ran without a player");
            MockHost.returns[exists] = [1];
            Ticks(2);
            Require(MockHost.WatchedCalls.Count > 0 && File.Exists(guard),
                "A remembered toggle was applied without the crash marker");
        }, natives: NativeSupport.Available, gameNatives: true);
        // Vehicle toggles first act in a vehicle, however long that takes.
        File.Delete(start);
        File.WriteAllText(Path.Combine(install.Config, "ViseMenu.json"), """{"SavedVehicleGodMode":true}""");
        install.Run(() =>
        {
            MockHost.returns[exists] = [1];
            MockHost.returns[vehicle] = [0];
            Ticks(500);
            Require(!File.Exists(guard), "The crash marker stayed on foot");
            MockHost.returns[vehicle] = [77, 1];
            Ticks(1);
            Require(File.Exists(guard), "A saved vehicle toggle met its first vehicle without the crash marker");
        }, natives: NativeSupport.Available, gameNatives: true);
        Console.WriteLine("PASS ViseMenu crash marker covers delayed toggles");
    }

    // A bridge reload stops the menu without a tick: the next instance switches off what was left on.
    private static void CheckViseMenuReloadEffects()
    {
        const ulong ammo = 0xFC2FB742A0E6A6F3, fire = 0x080FFE81EDA3499E;
        using var install = new Install();
        install.Add("ViseMenu");
        string handoff = "ViseMenu.Handoff|" + Path.GetFullPath(Path.Combine(install.Config, "ViseMenu"));
        bool Recorded() => AppDomain.CurrentDomain.GetData(handoff) != null;
        // A file where the menu once kept the record: no disk problem may lose it.
        Directory.CreateDirectory(Path.Combine(install.Config, "ViseMenu", "reload.json"));
        void Run(Action test) => install.Run(() =>
        {
            MockHost.Watch.UnionWith([ammo, fire]);
            MockHost.Tick(0.125);
            test();
        }, natives: NativeSupport.Available, gameNatives: true);
        Run(() =>
        {
            Press(F4);
            SelectMenuLabel("Weapon");
            Press(Enter);
            SelectMenuLabel("Explosive Ammo");
            Press(Enter);
            SelectMenuLabel("Fire Ammo");
            Press(Enter);
            MockHost.Tick(0.125);
            MockHost.WatchedCalls.Clear();
        });
        Require(Recorded() && MockHost.WatchedCalls.Count == 0, "Nothing was recorded for the next instance");
        Run(() =>
        {
            MockHost.Tick(0.125);
            Require(Watched(ammo, 0) && Watched(fire, 0), "Ammo cheats stayed on after a bridge reload");
            Require(!Recorded(), "The record was not consumed");
        });

        const ulong collision = 0xF6BAC47309907DF6, destroy = 0x2802AEBAB1981F49, exists = 0x89B028FBEAC52BA8;
        // The same for noclip and freecam: the next instance releases the entity and destroys the camera.
        void Released(string menu, string row, ulong native, int enters = 1)
        {
            Run(() =>
            {
                // A camera that exists, and an entity with a position (count 2 makes it a vector).
                MockHost.returns[exists] = [1];
                MockHost.returns[0x6C660BB25792A0F9] = [0x3F8000003F800000, 0x3F800000];
                MockHost.returns[0x158C3F087DC97878] = [200];
                Press(F4);
                SelectMenuLabel(menu);
                Press(Enter);
                SelectMenuLabel(row);
                // The freecam row opens a page with its toggle selected.
                for (int i = 0; i < enters; i++) Press(Enter);
                MockHost.Tick(0.125);
            });
            Require(Recorded(), row + " was not recorded for the next instance");
            install.Run(() =>
            {
                MockHost.returns[exists] = [1];
                MockHost.Watch.Add(native);
                MockHost.Tick(0.125);
                Require(MockHost.WatchedCalls.Any(c => c.Hash == native), row + " stayed on after a bridge reload");
            }, natives: NativeSupport.Available, gameNatives: true);
        }
        Released("Self Menu", "Noclip", collision);
        Released("Camera", "Freecam", destroy, enters: 2);
        Console.WriteLine("PASS ViseMenu switches ammo cheats, noclip and freecam off after a bridge reload");
    }

    // A mod's damaged settings file is copied aside before the manager writes over it.
    private static void CheckViseMenuDamagedSettings()
    {
        using var install = new Install();
        install.Add("ViseMenu");
        Directory.CreateDirectory(install.Config);
        string config = Path.Combine(install.Config, "ViseMenu.json");
        File.WriteAllText(config, "{broken");
        install.Run(() =>
        {
            MockHost.Tick(0.125);
            Press(F4);
            SelectMenuLabel("Settings");
            Press(Enter);
            SelectMenuLabel("Lock Game Input");
            Press(Enter);
            MockHost.Tick(0.125);
        }, natives: NativeSupport.Available, gameNatives: true);
        Require(File.ReadAllText(config) != "{broken" && File.ReadAllText(config + ".damaged") == "{broken",
            "The damaged settings file was not kept");
        // A repeated property is damage: neither value is taken, and the file is copied before a write.
        const string twice = """{"SavedGodMode":false,"SavedGodMode":true}""";
        void Change()
        {
            MockHost.Tick(0.125);
            Press(F4);
            SelectMenuLabel("Settings");
            Press(Enter);
            SelectMenuLabel("Lock Game Input");
            Press(Enter);
            MockHost.Tick(0.125);
        }
        File.WriteAllText(config, twice);
        install.Run(Change, natives: NativeSupport.Available, gameNatives: true);
        Require(File.ReadAllText(config + ".damaged2") == twice &&
                !File.ReadAllText(config).Contains("\"SavedGodMode\": true"), "A repeated setting was accepted");
        File.WriteAllText(config, """{"LaterSetting":{"a":1}}""");
        install.Run(Change, natives: NativeSupport.Available, gameNatives: true);
        Require(File.ReadAllText(config).Contains("LaterSetting") && File.ReadAllText(config).Contains("LockGameInput"),
            "An unknown setting was dropped");
        Console.WriteLine("PASS a damaged mod settings file keeps a recovery copy");
    }

    private static void CheckViseMenuScenarios()
    {
        const ulong add = 0xF8D9720AB9633C40; // SET_VEHICLE_MOD_ADD
        using var install = new Install();
        install.Add("MenuProbeMod");
        install.Run(() =>
        {
            MockHost.Watch.Add(add);
            MockHost.Tick(0.125);
            var lines = MockHost.Logs.Where(l => l.Contains("gp ")).ToList();
            foreach (string line in lines) Console.WriteLine(line);
            Require(lines.Any(l => l.EndsWith("gp done")) && !lines.Any(l => l.Contains("gp FAIL")),
                "ViseMenu scenarios failed");
            var trackers = MockHost.WatchedCalls.Where(c => c.Hash == add && c.Args[2] == 0x8BC8BE8D).ToList();
            Require(trackers.Count > 0 && trackers.All(c => c.Args[0] == 1001),
                "Only the first spawn should try to add the saved BASIC_TRACKER");
        }, natives: NativeSupport.Available, gameNatives: true);
        Console.WriteLine("PASS ViseMenu garage integrity, identity, tracker policy, tuning and training guards");
    }

    private static bool Watched(ulong hash, ulong lastArg) =>
        MockHost.WatchedCalls.Any(call => call.Hash == hash && call.Args.Length > 0 && call.Args[^1] == lastArg);

    private static void SelectMenuLabel(string label)
    {
        for (int i = 0; i < 48; i++)
        {
            if (SelectedMenuLabel()?.Contains(label, StringComparison.OrdinalIgnoreCase) == true)
                return;
            Press(Down);
        }
        throw new Exception($"Could not select '{label}' in HUD: {string.Join(" / ", Frame().Select(c => c.Text))}");
    }

    private static string? SelectedMenuLabel()
    {
        foreach (var command in Frame())
            if (command.Op == "text" && command.Rgba.Length >= 3 &&
                command.Rgba[0] < 0.12f && command.Rgba[1] < 0.12f && command.Rgba[2] < 0.16f)
                return command.Text;
        return null;
    }

    private static int WalkRegisteredPages()
    {
        object menu = FindMenu();
        var pages = (IDictionary)Member(menu, "_pages")!;
        var resolve = menu.GetType().GetMethod("Resolve", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var queue = new Queue<string>(pages.Keys.Cast<string>());
        var seen = new HashSet<string>(queue, StringComparer.Ordinal);
        int built = 0;
        while (queue.TryDequeue(out string? id))
        {
            object? page;
            try { page = resolve.Invoke(menu, [id]); }
            catch (TargetInvocationException ex)
            {
                throw new Exception($"Page '{id}' failed to build", ex.InnerException ?? ex);
            }
            Require(page != null, $"Registered page '{id}' did not resolve");
            built++;
            foreach (var row in (IEnumerable)Member(page!, "Rows")!)
            {
                if (Member(row, "Value") is Delegate getter)
                {
                    try { getter.DynamicInvoke(); }
                    catch (Exception ex) { throw new Exception($"Page '{id}' row value failed", ex); }
                }
                string? target = Member(row, "Target") as string;
                if (!string.IsNullOrEmpty(target) && seen.Add(target))
                    queue.Enqueue(target);
            }
        }
        Require(built == seen.Count, "Page walk lost track of resolved ids");
        return built;
    }

    private static object FindMenu()
    {
        object session = typeof(Entry).GetField("s_session", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null)
            ?? throw new Exception("Host session is missing");
        object manager = Member(session, "Manager") ?? throw new Exception("Host manager is missing");
        object catalog = Member(manager, "_catalog") ?? throw new Exception("Mod catalog is missing");
        object mods = Member(catalog, "Mods") ?? throw new Exception("Catalog mods are missing");
        foreach (var mod in (IEnumerable)mods)
        {
            if ((string?)Member(mod, "Folder") != "ViseMenu")
                continue;
            object instance = Member(mod, "_instance") ?? throw new Exception("ViseMenu is not loaded");
            return Member(instance, "_menu") ?? throw new Exception("ViseMenu did not create its menu");
        }
        throw new Exception("ViseMenu mod was not installed");
    }

    private static object? Member(object target, string name)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        return target.GetType().GetField(name, flags)?.GetValue(target)
            ?? target.GetType().GetProperty(name, flags)?.GetValue(target);
    }

    private static WeakReference NamedLoader(string name)
    {
        var loader = AssemblyLoadContext.All.Single(c => c.Name == name && c.IsCollectible);
        return new WeakReference(loader);
    }
}
