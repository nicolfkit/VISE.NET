using System.Text.Json;

internal static unsafe partial class Program
{
    private const uint Back = 8, Enter = 13, Esc = 27, Left = 37, Up = 38, Right = 39, Down = 40,
        Delete = 46, F3 = 114, F4 = 115;
    private const uint Shift = 1, Ctrl = 2, Alt = 4, Repeat = 8;

    // Dispatch the native input and drawing callbacks off the script thread.
    private static void Input(uint vk, uint modifiers = 0) => Task.Run(() =>
    {
        MockHost.Key(vk, 1, modifiers);
        MockHost.Key(vk, 0, modifiers);
    }).GetAwaiter().GetResult();

    private static void Press(uint vk, uint modifiers = 0)
    {
        Input(vk, modifiers);
        MockHost.Tick(0.125);
    }

    private static void Navigate(params uint[] keys)
    {
        foreach (uint vk in keys)
            Press(vk);
    }

    private static DrawCommand[] Frame() => Task.Run(() => MockHost.Render()).GetAwaiter().GetResult();

    private static void ExpectText(DrawCommand[] commands, params string[] labels)
    {
        string text = string.Join(" / ", commands.Where(c => c.Op == "text").Select(c => c.Text));
        foreach (string label in labels)
            Require(text.Contains(label, StringComparison.OrdinalIgnoreCase), $"Missing '{label}' in HUD: {text}");
    }

    private static void Dump(string output, string name, params string[] labels)
    {
        var commands = Frame();
        ExpectText(commands, labels);
        Require(commands.Any(c => c.Op == "gradient") && commands.Any(c => c.Weight > 0),
            "Full draw table did not receive gradients and weighted pixel text");
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
        File.WriteAllText(Path.Combine(output, name + ".json"), JsonSerializer.Serialize(commands, options));
    }

    private static void CheckGameControls()
    {
        // Recorded from disableGameControlsWhileOpen, VISE 2b9fe256,
        // plugins/vise-console/src/plugin.cpp:236-281 (letilav0, MIT).
        uint[] controls =
        [
            0x4D8FB4C1, 0xFDA83190, 0x8FD015D8, 0xD27782E3, 0x7065027D, 0xB4E465B4,
            0x8FFC75D6, 0xD9D0E1C0, 0xDB096B85, 0xCEFD9220, 0xFEFAB9B4, 0x5B9FD4E2,
            0x6E1F639B, 0xF1E2852C, 0x8A81C00C, 0x65D24C98, 0x63A0D258, 0xF4330038,
            0xD7CAFCEF, 0x07CE1E61, 0xF84FA74F, 0xE30CD707, 0xDE794E3E, 0x215BD5F2,
            0x72C288E6, 0x4CF871D0, 0xDD833287, 0xAC4BD4F1, 0x972F8D1E, 0x080B8809,
            0x7F8D09B8, 0x9959A6F0, 0xB73BCA77, 0xD51B784F, 0x580C4473, 0xCEE12B50,
            0xD82E0BD2, 0x4A903C11, 0x6319DB71, 0x05CA7C52, 0xA65EBAB4, 0xDEB34313,
            0xC7B5340A, 0x156F7119, 0x6DB8C62F, 0x7C0162C0, 0x911CB09E, 0x4403F97F,
            0xAD7FCC5B, 0x65F9EC5B, 0x43DBF61F, 0x308588E6, 0xFBD7B3E6, 0xCBD5B26E,
            0x110AD1D2
        ];
        var expected = (from groupId in new ulong[] { 0, 2 }
                        from control in controls
                        select (groupId, (ulong)control)).ToArray();

        using var install = new Install();
        install.Run(() =>
        {
            MockHost.Tick(0.125);
            Require(MockHost.DisabledControls.Count == 0, "Closed menu disabled game controls");
            Input(F3);
            for (int tick = 1; tick <= 3; tick++)
            {
                MockHost.Tick(0.125);
                Require(MockHost.DisabledControls.SequenceEqual(expected),
                    $"Expected both groups of 55 controls on open tick {tick}, got {MockHost.DisabledControls.Count} calls");
                MockHost.DisabledControls.Clear();
            }
            ExpectText(Frame(), "Manager");
            Press(Esc);
            MockHost.Tick(0.125);
            Require(MockHost.DisabledControls.Count == 0, "Controls still disabled after closing the menu");
        }, natives: NativeSupport.Available);
        foreach (var support in new[] { NativeSupport.Unavailable, NativeSupport.MissingSlot })
            install.Run(() =>
            {
                Press(F3);
                ExpectText(Frame(), "Manager");
                Require(MockHost.DisabledControls.Count == 0, $"Unexpected control calls with {support}");
            }, natives: support);
        Console.WriteLine("PASS 110 control calls per open tick, none when closed or natives unavailable");
    }

    private static void CheckExpiredInput()
    {
        using var install = new Install();
        install.Add("SettingsMod");
        install.Run(() =>
        {
            MockHost.Tick(0.125);
            Input('K', Ctrl);
            Input(F3);
            Thread.Sleep(600);
            Press('K', Ctrl); // fresh input in the same queue as the expired keys
            ExpectLog("probe A pressed");
            Require(Frame().Length == 0, "Stale F3 opened the menu on resume");

            Press(F3);
            Input(Enter);
            Thread.Sleep(600);
            Press(Down);
            Press(Enter);
            ExpectText(Frame(), "Reload all", "Rescan"); // fresh Down selected Manager
            ExpectLog("probe A unload", 0);
        });
        Console.WriteLine("PASS stalled ticks discard old shortcuts, F3 and Enter while retaining fresh input");
    }

    private static void CheckKeysAndHud()
    {
        using var install = new Install();
        install.Add("SettingsMod");
        install.Run(() =>
        {
            Require(MockHost.HudCount > 0 && MockHost.KeyCount > 0, "Missing keyboard or HUD callback");
            Require(Frame().Length == 0, "Menu started open");
            Press('K');
            Press('K', Ctrl | Shift);
            Press('K', Ctrl | Repeat);
            ExpectLog("probe A pressed", 0);
            Input('K', Ctrl);
            ExpectLog("probe A pressed", 0);
            MockHost.Tick(0.125);
            ExpectLog("probe A pressed");
            Input(F3);
            Require(Frame().Length == 0, "Menu opened on window thread before tick");
            MockHost.Tick(0.125);
            Press('K', Ctrl);
            ExpectLog("probe A pressed");
            ExpectLog("probe A disposed", 0);
            var normal = Frame();
            ExpectText(normal, "Trail Guide", "Manager");
            var small = Task.Run(() => MockHost.Render(1280, 720)).GetAwaiter().GetResult();
            Require(small.Max(c => c.Size) < normal.Max(c => c.Size), "HUD did not scale with viewport");
            var legacy = Task.Run(() => MockHost.Render(legacy: true)).GetAwaiter().GetResult();
            ExpectText(legacy, "Trail Guide", "Manager");
            Require(legacy.All(c => c.Op != "gradient" && c.Weight == 0), "Expected ABI 1.4 draw fallback");

            // Repeatedly publish new selections while another thread renders the list.
            var render = Task.Run(() =>
            {
                for (int i = 0; i < 100; ++i)
                    ExpectText(MockHost.Render(), "Trail Guide", "Manager");
            });
            try
            {
                for (int i = 0; i < 20; ++i)
                    Navigate(Down, Up);
            }
            finally { render.GetAwaiter().GetResult(); }

            foreach (uint close in new[] { Esc, F3 })
            {
                if (close == F3)
                    Press(F3);
                Thread.Sleep(600);
                Input(close);
                Require(Frame().Length == 0, $"Key {close} failed to close the menu during a stalled tick");
                MockHost.Tick(0.125);
                Require(Frame().Length == 0, "Menu reopened when ticks resumed");
            }
            Press('K', Ctrl);
            ExpectLog("probe A pressed", 2);
        });
        Console.WriteLine("PASS cross-thread keyboard, tick dispatch, HUD snapshot, scaling, legacy table and paused Esc/F3");
    }

    private static void CheckSettings(string output)
    {
        const string edited = "False|10|3000000005|0.75|1.375|Compact|South|Hi|74+5|26,139,231,239|1.25";
        using var install = new Install();
        install.Add("SettingsMod");
        install.Run(() =>
        {
            ExpectLog("probe A load " + Defaults);
            Navigate(F3, Enter);
            Dump(output, "mod", "Trail Guide", "2.3.1", "QA Studio", "Enabled", "Reload", "Settings");
            Navigate(Down, Down, Enter);
            Dump(output, "settings", "Show trails", "Draw trails on the map.", "Display", "Markers");
            Input(Right);
            ExpectLog("probe A change", 0);
            MockHost.Tick(0.125);
            Navigate(Down, Right, Down, Right, Down, Right, Down, Left); // int, long, float, double
            Navigate(Down, Right, Down, Right); // enum and string options
            Navigate(Down, Enter, 'X', Esc); // cancel without committing
            ExpectLog("probe A change Label", 0);
            Press(Enter);
            Press('H', Shift);
            Navigate('X', Back, 'I');
            Dump(output, "text", "Hi|", "Type to edit");
            Navigate(Enter, Down, Enter);
            Dump(output, "key", "Shortcut", "Press a key");
            Press('J', Shift | Alt);
            Navigate(Down, Right, Enter, Left, Enter, Right, Enter, Left); // R, G, B, A
            Dump(output, "color", "Trail colour", "Channel", "Input", "Scale factor", "read only");
            Navigate(Down, Right, Enter, Down, Enter); // unsupported decimal, then action
            ExpectLog("probe A change Scale", 0);
            ExpectLog("probe A action");
            foreach (string name in new[] { "Trails", "Markers", "Distance", "Opacity", "Zoom", "Layout",
                                           "Region", "Label", "Shortcut" })
                ExpectLog("probe A change " + name);
            ExpectLog("probe A change Tint", 4);
            ExpectLog("probe A change Tint " + edited);
            Navigate(Back, Esc, Esc);
            Require(Frame().Length == 0, "Back navigation did not close the menu");
            Press('K', Ctrl);
            ExpectLog("probe A pressed", 0);
            Press('J', Shift | Alt);
            ExpectLog("probe A pressed");
        });

        string path = Path.Combine(install.Config, "SettingsMod.json");
        using var file = JsonDocument.Parse(File.ReadAllText(path));
        Require(file.RootElement.EnumerateObject().Count() == 10 && !file.RootElement.TryGetProperty("Scale", out _),
            "Expected only editable settings on disk");
        install.Run(() =>
        {
            ExpectLog("probe A load " + edited);
            Navigate(F3, Enter, Down, Down, Enter, Delete);
            ExpectLog("probe A change Trails True|10|");
            Navigate(Up, Up, Up, Up, Up, Enter, Delete); // clear binding during key capture
            ExpectText(Frame(), "Unbound");
            Press(F3);
            Press('J', Shift | Alt);
            ExpectLog("probe A pressed", 0);
            Navigate(F3, Enter, Down, Down, Enter);
            Navigate(Up, Enter); // wrap to Reset to defaults
            Navigate(Esc, Esc, Esc);
        });
        install.Run(() => ExpectLog("probe A load " + Defaults));
        Console.WriteLine("PASS every setting control, read-only value, action, dynamic binding, persistence and resets");
    }
}
