using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;

internal static unsafe partial class Program
{
    private const string Defaults = "True|8|3000000000|0.5|1.5|Classic|North||75+2|25,140,230,240|1.25";

    private static void CheckManager(string output)
    {
        Directory.CreateDirectory(output);
        CheckInvalidConfig();
        CheckDegradedHost();
        CheckKeysAndHud();
        CheckGameControls();
        CheckExpiredInput();
        CheckSettings(output);
        CheckSaveDebounce();
        CheckToggleAndReload(output);
        CheckAutoReload(output);
        CheckWatchFilters();
        CheckRename();
    }

    private static void CheckInvalidConfig()
    {
        using var install = new Install();
        install.Add("SettingsMod");
        string path = Path.Combine(install.Config, "SettingsMod.json");
        File.WriteAllText(path, """{"Markers": 12,"Trails":""");
        File.WriteAllText(Path.Combine(install.Config, "manager.json"), "[]");
        install.Run(() =>
        {
            ExpectLog("probe A load " + Defaults);
            ExpectLog("SettingsMod.json: using defaults");
            ExpectLog("manager.json: using defaults");
        });

        File.WriteAllText(Path.Combine(install.Config, "manager.json"),
            """{"Disabled":[],"AutoReload":false,"MenuKey":{"VirtualKey":13,"Modifiers":0}}""");
        File.WriteAllText(path, """
            {
              "Trails": false, "Markers": 1000, "Distance": -42, "Opacity": 1.5, "Zoom": -1,
              "Layout": "Sideways", "Region": "East", "Label": "Café", "Extra": 0,
              "Shortcut": { "VirtualKey": 256, "Modifiers": 0 }
            }
            """);
        install.Run(() =>
        {
            ExpectLog("probe A load False|20|0|1|1|Classic|North|Café|75+2|25,140,230,240|1.25");
            foreach (string field in new[] { "Markers", "Distance", "Opacity", "Zoom" })
                ExpectLog("Clamped " + field);
            foreach (string field in new[] { "Layout", "Region", "Shortcut" })
                ExpectLog($"invalid '{field}'");
            ExpectLog("missing 'Tint'");
            ExpectLog("unknown setting 'Extra'");
            ExpectLog("invalid 'MenuKey'");
            Navigate(F3, Enter);
            ExpectText(Frame(), "Enabled", "Reload", "Settings");
        });
        Console.WriteLine("PASS corrupt, unknown, missing, invalid and out-of-range settings before OnLoad");
    }

    private static void CheckDegradedHost()
    {
        using var install = new Install();
        install.Add("SettingsMod");
        install.Run(Check, nullSlots: true);
        install.Run(Check, capabilities: false);
        Console.WriteLine("PASS degraded hosts without menu slots or capabilities");

        static void Check()
        {
            ExpectLog("probe A load " + Defaults);
            Require(MockHost.HudCount == 0 && MockHost.KeyCount == 0, "Registered unavailable menu callbacks");
            MockHost.Tick(0.125);
            MockHost.Send("qa.probe", "");
            ExpectLog("probe A event");
            ExpectLog("Menu unavailable");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CurrentLoader()
    {
        var loader = AssemblyLoadContext.All.Single(c => c.Name == "SettingsMod" && c.IsCollectible);
        var assembly = loader.Assemblies.Single(a => a.GetName().Name == "SettingsMod");
        Require(assembly.Location == "", "Mod assembly was loaded from disk");
        return new WeakReference(loader);
    }

    private static void ExpectCollected(WeakReference loader)
    {
        for (int i = 0; i < 10 && loader.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Require(!loader.IsAlive, "Previous SettingsMod load context is still rooted");
    }

    private static void CheckReplacement(WeakReference old)
    {
        ExpectLog("probe A unload");
        ExpectLog("probe B load");
        MockHost.Send("qa.probe", "");
        ExpectLog("probe A event", 0);
        ExpectLog("probe B event");
        ExpectCollected(old);
    }

    private static void PumpUntil(Func<bool> done, string operation)
    {
        long deadline = Environment.TickCount64 + 5000;
        while (!done())
        {
            Require(Environment.TickCount64 < deadline, $"Timed out waiting for {operation}");
            Thread.Sleep(20);
            MockHost.Tick(0.125);
        }
    }

    private static void CheckSaveDebounce()
    {
        using var install = new Install();
        install.Add("SettingsMod");
        const long initialDistance = 3_000_000_000;
        long Saved()
        {
            using var file = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(install.Config, "SettingsMod.json")));
            return file.RootElement.GetProperty("Distance").GetInt64() - initialDistance;
        }

        install.Run(() =>
        {
            MockHost.Send("qa.count", "true");
            MockHost.Tick(0.125);
            Require(Saved() == 1, "First setting change was not saved immediately");
            for (int i = 2; i <= 40; ++i)
                MockHost.Tick(0.125);
            MockHost.Send("qa.count", "false");
            ExpectLog("probe A change Distance", 40);
            Require(Saved() == 1, "Burst of per-tick edits rewrote the settings file");
            PumpUntil(() => Saved() == 40, "trailing save after edits stopped");

            MockHost.Send("qa.count", "true");
            MockHost.Tick(0.125);
            Require(Saved() == 41, "Isolated edit after quiet was not saved");
            PumpUntil(() => Saved() > 41, "checkpoint during continuous edits");
            MockHost.Send("qa.count", "false");
            long checkpoint = Saved();
            ExpectLog("probe A change Distance", checked((int)checkpoint));
        });

        // Make a pending edit immediately before each kind of teardown.
        long before = Saved();
        install.Run(() =>
        {
            Navigate(F3, Enter, Down);
            Burst();
            Press(Enter); // reload
            ExpectLog($"probe A load True|8|{initialDistance + before + 2}|");
            Burst();
        });
        Require(Saved() == before + 4, "Shutdown lost pending edits");
        Console.WriteLine("PASS per-tick notifications, batched saves, periodic checkpoint and flush on reload and shutdown");

        void Burst()
        {
            long start = Saved();
            MockHost.Send("qa.count", "true");
            MockHost.Tick(0.125);
            MockHost.Tick(0.125);
            MockHost.Send("qa.count", "false");
            Require(Saved() == start + 1, "Expected one pending edit before teardown");
        }
    }

    private static void CheckToggleAndReload(string output)
    {
        using var install = new Install();
        install.Add("SettingsMod");
        install.Run(() =>
        {
            Navigate(F3, Down, Enter, Down, Down, Right, F3); // isolate manual reload from the default watcher
            Navigate(F3, Enter, Enter); // disable
            ExpectLog("probe A unload");
            Require(MockHost.EventCount == 0, "Disabled mod kept its subscription");
            Press(F3);
            Press('K', Ctrl);
            ExpectLog("probe A pressed", 0);
        });

        install.Run(() =>
        {
            ExpectLog("probe A load", 0);
            Navigate(F3, Enter);
            ExpectText(Frame(), "Trail Guide", "QA Studio", "2.3.1", "Disabled");
            Press(Enter); // enable
            ExpectLog("probe A load");
            var old = CurrentLoader();
            // Exercise the mod-defined enum and persistence before testing collection.
            Navigate(Down, Down, Enter, Down, Down, Down, Down, Down, Right, Esc, Up);
            ExpectLog("probe A change Layout");
            install.Add("SettingsMod", updated: true);
            Thread.Sleep(400);
            MockHost.Tick(0.125);
            ExpectLog("probe B load", 0);
            Press(Enter); // reload
            CheckReplacement(old);
            ExpectLog("probe B load True|8|3000000000|0.5|1.5|Compact|");
            Press(F3);
            Press('K', Ctrl);
            ExpectLog("probe A pressed", 0);
            ExpectLog("probe B pressed");
        });
        install.Run(() =>
        {
            ExpectLog("probe B load");
            var old = CurrentLoader();
            File.WriteAllText(Path.Combine(install.Mods, "SettingsMod", "SettingsMod.dll"), "invalid image");
            Navigate(F3, Enter, Down, Enter, Esc);
            ExpectLog("probe B unload");
            ExpectLog("Failed to load");
            ExpectText(Frame(), "SettingsMod", "Failed", "Bad IL");
            Require(MockHost.EventCount == 0, "Failed reload retained an event handler");
            ExpectCollected(old);
            install.Add("SettingsMod");
            Navigate(Enter, Down, Enter);
            ExpectLog("probe A load");
            ExpectText(Frame(), "Trail Guide", "Loaded");
        });
        Console.WriteLine("PASS persisted disable/enable, manual DLL replacement, registration cleanup and collection");

        var broken = Directory.CreateDirectory(Path.Combine(install.Mods, "ZBroken"));
        File.WriteAllText(Path.Combine(broken.FullName, "ZBroken.dll"), "invalid image");
        install.Add("FixtureMod");
        install.Run(() =>
        {
            ExpectLog("Failed to load");
            Navigate(F3, Enter, Enter, Esc, Down, Down); // disable first mod, select failed mod
            Dump(output, "mods", "Disabled", "Loaded", "Failed", "ZBroken", "Trail Guide", "Manager", "Bad IL");
        });
    }

    private static void CheckAutoReload(string output)
    {
        using var install = new Install();
        install.Add("SettingsMod");
        install.Run(() =>
        {
            Navigate(F3, Down, Enter);
            Dump(output, "manager", "Reload all", "Rescan", "Auto-reload", "Menu key");
            Navigate(Down, Down, Right, Up, Up); // disable watching while exercising rescan
            ExpectText(Frame(), "Off");
            var old = CurrentLoader();
            Press(Enter); // reload all
            ExpectLog("probe A unload");
            ExpectLog("probe A load", 2);
            ExpectCollected(old);

            install.Add("FixtureMod");
            Navigate(Down, Enter); // rescan
            ExpectLog("fixture loaded");
            Directory.Delete(Path.Combine(install.Mods, "FixtureMod"), recursive: true);
            Press(Enter);
            ExpectLog("fixture unloaded");
            ExpectLog("probe A load", 2);
            Navigate(Down, Right, Down, Enter); // re-enable watching and capture the new menu key
            Press(Enter); // binding plain Enter would prevent selection
            ExpectText(Frame(), "Press a key", "F3");
            Navigate(F4, F4); // rebind and close
            Require(Frame().Length == 0, "Rebound key did not close the menu");
        });
        install.Run(() =>
        {
            Press(F3);
            Require(Frame().Length == 0, "Old menu key still active after restart");
            Press(F4);
            ExpectText(Frame(), "Trail Guide");
            Navigate(Enter, Down, Down, Enter, Up, Up, Up, Up, Up, Enter);
            ExpectText(Frame(), "Press a key"); // replacement must cancel the old mod's key capture
            CheckWatcher(install);
        });
        Console.WriteLine("PASS reload all, rescan, persisted menu key and watcher, auto replacement, collection and folder changes");
    }

    private static void CheckWatcher(Install install)
    {
        var old = CurrentLoader();
        install.Add("SettingsMod", updated: true);
        // Allow watcher events and debounce to finish without giving the host a tick.
        Thread.Sleep(400);
        ExpectLog("probe A unload", 0);
        ExpectLog("probe B load", 0);
        PumpUntil(() => CountLogs("probe B load") > 0, "automatic DLL reload");
        CheckReplacement(old);
        ExpectText(Frame(), "Show trails", "Draw trails on the map.");
        Press(F4);
        Require(Frame().Length == 0, "Replacement inherited the previous key capture");

        install.Add("FixtureMod");
        PumpUntil(() => CountLogs("fixture loaded") > 0, "automatic folder discovery");
        Directory.Delete(Path.Combine(install.Mods, "FixtureMod"), recursive: true);
        PumpUntil(() => CountLogs("fixture unloaded") > 0, "automatic folder removal");
        ExpectLog("fixture loaded");
        ExpectLog("fixture unloaded");
        ExpectLog("probe B load");
        ExpectLog("probe B unload", 0);
    }

    private static void CheckWatchFilters()
    {
        using var install = new Install();
        install.Add("SettingsMod");
        install.Run(() =>
        {
            // No manager.json or menu interaction: watching must be on by default.
            string dir = Path.Combine(install.Mods, "SettingsMod");
            string log = Path.Combine(dir, "notes.log");
            File.WriteAllText(log, "first");
            File.AppendAllText(log, "second");
            File.Delete(log);
            Directory.SetLastWriteTimeUtc(dir, DateTime.UtcNow.AddMinutes(-1));
            // A restart warning confirms that the watcher processed the preceding batch.
            File.Copy(typeof(Vise.ViseMod).Assembly.Location, Path.Combine(dir, "Vise.dll"));
            PumpUntil(() => CountLogs("Vise.dll requires restarting") > 0, "shared library restart warning");
            ExpectLog("probe A load");
            ExpectLog("probe A unload", 0);

            var old = CurrentLoader();
            File.WriteAllText(Path.Combine(dir, "helper.deps.json"), "{}");
            PumpUntil(() => CountLogs("probe A load") == 2, "dependency manifest reload");
            ExpectLog("probe A unload");
            ExpectCollected(old);
        });
        Console.WriteLine("PASS default watcher ignores logs and directory timestamps, warns on Vise.dll and reloads manifests");
    }

    private static void CheckRename()
    {
        using var install = new Install();
        install.Add("SettingsMod");
        install.Run(() =>
        {
            var old = CurrentLoader();
            string dir = Path.Combine(install.Mods, "SettingsMod");
            string renamed = Path.Combine(install.Mods, "Renamed");
            Directory.Move(dir, renamed);
            File.Move(Path.Combine(renamed, "SettingsMod.dll"), Path.Combine(renamed, "Renamed.dll"));
            PumpUntil(() => CountLogs("probe A load") >= 2, "renamed mod discovery");
            var callbacks = MockHost.Logs.Where(line => line.Contains("] probe A ")).ToArray();
            Require(callbacks.Length == 3 && callbacks[0].Contains("probe A load ") &&
                    callbacks[1].Contains("probe A unload") && callbacks[2].Contains("probe A load "),
                "Renamed mod must unload before its replacement loads");
            ExpectCollected(old);
            MockHost.Send("qa.probe", "");
            ExpectLog("probe A event");
        });
        Console.WriteLine("PASS folder rename unloads the old instance before replacement and leaves one handler");
    }
}
