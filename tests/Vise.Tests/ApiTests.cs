using System.Runtime.Loader;
using Vise;

internal static unsafe partial class Program
{
    private const uint F8 = 119;

    private static void CheckModApi()
    {
        CheckHudAndCanvas();
        CheckGameBackdrop();
        CheckHeldKeysAndCapture();
        CheckCaptureWithoutControlLock();
        CheckTypedNatives();
    }

    private static void CheckHudAndCanvas()
    {
        using var install = new Install();
        install.Add("HudMod");
        install.Run(() =>
        {
            ExpectLog("hudmod loaded");
            MockHost.Tick(0.125);
            ExpectLog("hudmod snapshot submitted");
            var frame = Frame();
            ExpectText(frame, "Canvas HUD");
            Require(frame.All(c => c.Text != "Mutated"), "HUD snapshot included later mutations");
            Require(frame.Any(c => c.Op == "rect") && frame.Any(c => c.Op == "gradient") &&
                    frame.Any(c => c.Op == "line") && frame.Any(c => c.Op == "text"),
                "Mod HUD primitives were not rendered");
            var canvas = frame.Single(c => c.Op == "canvas");
            Require(canvas.CanvasWidth == 2 && canvas.CanvasHeight == 2, "Canvas dimensions were not preserved");
            Require(Recorder.Created == 1 && Recorder.Updated == 1 && Recorder.Drawn == 1,
                $"First canvas frame created={Recorder.Created} updated={Recorder.Updated} drawn={Recorder.Drawn}");
            int firstHash = canvas.PixelHash;

            MockHost.Tick(0.125);
            var reuse = Frame().Single(c => c.Op == "canvas");
            Require(Recorder.Created == 1 && Recorder.Updated == 1 && reuse.PixelHash == firstHash,
                "Unchanged canvas was uploaded again");

            Press('U');
            ExpectLog("hudmod updated");
            var updated = Frame().Single(c => c.Op == "canvas");
            Require(Recorder.Created == 1 && Recorder.Updated == 2 && updated.PixelHash != firstHash,
                "Canvas update did not replace the uploaded pixels");

            var small = Task.Run(() => MockHost.Render(1280, 720)).GetAwaiter().GetResult();
            var scaled = small.Single(c => c.Op == "canvas");
            Require(scaled.W < canvas.W && scaled.H < canvas.H, "Canvas drawing did not scale with the viewport");

            var legacy = Task.Run(() => MockHost.Render(legacy: true)).GetAwaiter().GetResult();
            Require(legacy.All(c => c.Op != "canvas"), "Legacy draw table still received canvas calls");

            Press('H');
            MockHost.Tick(0.125);
            Require(Frame().Length == 0, "Skipping SubmitHud did not clear the previous frame");
            Require(Recorder.Destroyed == 1 && Recorder.LiveCanvases == 0, "Unused canvas was not destroyed");

            Press('H');
            Press('D');
            ExpectLog("hudmod disposed");
            ExpectLog("hudmod canvas gone");
        }, natives: NativeSupport.Available, gameNatives: true);

        install.Run(() =>
        {
            MockHost.Tick(0.125);
            var frame = Frame();
            ExpectText(frame, "Canvas HUD");
            Require(frame.All(c => c.Op != "canvas"), "Host without canvas slots still drew images");
            Require(Recorder.Created == 0, "Canvas was created without ABI slots");
        }, natives: NativeSupport.Available, gameNatives: true, canvasSlots: false);
        Console.WriteLine("PASS mod HUD snapshot, canvas upload, stride, update, scale, legacy and missing slots");
    }

    private static void CheckGameBackdrop()
    {
        using var install = new Install();
        install.Add("HudMod");
        void RunOnHost(ushort minor, Action replay) => install.Run(() =>
        {
            MockHost.Tick(0.125);
            replay();
            // Release the live canvas before the mock resets its IDs between hosts.
            Press('H');
            Require(Frame().Length == 0 && Recorder.LiveCanvases == 0, "Backdrop fixture left a canvas live");
        }, abiMinor: minor);

        RunOnHost(11, () =>
        {
            // Replay the same snapshot with different overlay capabilities. Both
            // attempts are recorded even when the host returns zero.
            var drawn = Replay(BackdropSupport.Available, "backdrop", "backdrop");
            Require(drawn[0] is { Preset: 4, X: 125, Y: 10, W: 15, H: 20 } &&
                    drawn[0].Rgba.SequenceEqual([5 / 255f, 6 / 255f, 7 / 255f, 8 / 255f]),
                "Backdrop preset, scaled bounds or tint changed");
            Require(drawn[1] is { Preset: 0, X: 150, Y: 35, W: 40, H: 45, Rgba: [1, 1, 1, 1] },
                "Default backdrop did not use Settings and white tint");

            CheckFill(Replay(BackdropSupport.Unavailable, "backdrop", "rect", "backdrop")[1]);
            CheckFill(Replay(BackdropSupport.MissingSlot, "rect")[0]);
            CheckFill(Replay(BackdropSupport.PartialSlot, "rect")[0]);
        });
        Console.WriteLine("PASS ABI 1.11 backdrop replay, defaults, zero return, null and partial slots");

        RunOnHost(10, () => CheckFill(Replay(BackdropSupport.Available, "rect")[0]));
        Console.WriteLine("PASS ABI 1.10 backdrop fallback with gradient and canvas");

        static DrawCommand[] Replay(BackdropSupport support, params string[] prefix)
        {
            // 1200x540 fits the design surface at half scale with a 120px left margin.
            var frame = Task.Run(() => MockHost.Render(1200, 540, backdrop: support)).GetAwaiter().GetResult();
            string[] expected = [.. prefix, "rect", "gradient", "line", "text", "canvas"];
            var ops = frame.Select(c => c.Op);
            Require(ops.SequenceEqual(expected),
                $"Unexpected ABI 1.{MockHost.AbiMinor} replay ({support}): {string.Join(", ", ops)}");
            return frame;
        }

        static void CheckFill(DrawCommand fill) =>
            Require(fill is { Op: "rect", X: 125, Y: 10, W: 15, H: 20, Rounding: 0 } &&
                    fill.Rgba.SequenceEqual([80 / 255f, 90 / 255f, 100 / 255f, 110 / 255f]),
                "Backdrop fallback changed bounds or applied the artwork tint");
    }

    private static void CheckHeldKeysAndCapture()
    {
        using var install = new Install();
        install.Add("HudMod");
        install.Add("SettingsMod");
        install.Run(() =>
        {
            MockHost.Tick(0.125);
            Task.Run(() => MockHost.Key('K', 1)).GetAwaiter().GetResult();
            ExpectLog("hudmod held K=True", 0);
            MockHost.Tick(0.125);
            ExpectLatest("hudmod held K=True capture=False");
            ExpectText(Frame(), "K held");
            Task.Run(() => MockHost.Key('K', 0)).GetAwaiter().GetResult();
            MockHost.Tick(0.125);
            ExpectLatest("hudmod held K=False capture=False");

            Press('K', Ctrl);
            ExpectLog("probe A pressed");
            Press(F8);
            ExpectLog("hudmod captured");
            MockHost.Tick(0.125);
            ExpectLatest("hudmod held K=False capture=True");
            Press('K', Ctrl);
            ExpectLog("probe A pressed");

            Press(F3);
            ExpectLog("hudmod lost capture");
            ExpectText(Frame(), "Canvas HUD", "Manager");
            Press(F3);
            Press(F8);
            ExpectLog("hudmod captured", 2);
            Press(F8);
            ExpectLog("hudmod released");
            Press('K', Ctrl);
            ExpectLog("probe A pressed", 2);

            var loader = HudLoader();
            Press(F8);
            ExpectLog("hudmod captured", 3);
            Navigate(F3, Enter, Enter); // disable HudMod
            ExpectLog("hudmod unloaded");
            ExpectLog("hudmod lost capture", 2);
            Press(F3);
            Press('K', Ctrl);
            ExpectLog("probe A pressed", 3);
            ExpectCollectedNamed(loader, "HudMod");
        }, natives: NativeSupport.Available, gameNatives: true);
        Console.WriteLine("PASS held keys, exclusive capture, manager preemption and unload release");
    }

    private static void CheckCaptureWithoutControlLock()
    {
        // Mods built against 0.4.0 bind the one-argument method.
        Require(typeof(ViseContext).GetMethod("TryCaptureInput", [typeof(KeyBind)]) != null &&
                typeof(ViseContext).GetMethod("TryCaptureInput", [typeof(KeyBind), typeof(bool)]) != null,
            "TryCaptureInput lost a signature");
        using var install = new Install();
        install.Add("HudMod");
        install.Add("SettingsMod");
        install.Run(() =>
        {
            void Expect(bool suppressed, string when)
            {
                MockHost.DisabledControls.Clear();
                MockHost.Tick(0.125);
                Require(MockHost.DisabledControls.Count == (suppressed ? 110 : 0),
                    $"{when}: {MockHost.DisabledControls.Count} controls disabled");
            }

            Press('N');
            MockHost.Tick(0.125);
            ExpectLog("hudmod lock=False");
            Expect(false, "Capture without the control lock");
            ExpectLatest("hudmod held K=False capture=True");
            Press('K', Ctrl); // still exclusive: the other mod gets nothing
            ExpectLog("probe A pressed", 0);

            Press('L');
            MockHost.Tick(0.125);
            Expect(true, "Turning the lock on while captured");
            Press('N');
            MockHost.Tick(0.125);
            Expect(false, "Turning the lock off while captured");

            Press(F3);
            ExpectLog("hudmod lost capture");
            Expect(true, "Manager menu");
            Press(F3);
            Expect(false, "After closing the manager");

            Press(F8); // the one-argument overload locks
            ExpectLog("hudmod captured");
            Expect(true, "One-argument capture");
        }, natives: NativeSupport.Available, gameNatives: true);
        Console.WriteLine("PASS capture with and without the game control lock");
    }

    private static void CheckTypedNatives()
    {
        using var install = new Install();
        install.Add("NativeMod");
        install.Run(() =>
        {
            ExpectLog("nativemod loaded");
            MockHost.Tick(0.125);
            ExpectLog("nativemod typed ok");
            Require(MockHost.NativeCounts.GetValueOrDefault(MockHost.TypedProbe) == 1, "Typed probe native was not invoked once");
            Require(MockHost.NativeCounts.GetValueOrDefault(MockHost.GetPlayerPed) == 1, "Handle native was not invoked");
        }, natives: NativeSupport.Available, gameNatives: true);

        install.Run(() =>
        {
            ExpectLog("nativemod loaded", 0);
            ExpectLog("Failed to load");
        }, natives: NativeSupport.Unavailable);
        Console.WriteLine("PASS typed natives, joaat, handles, slot cap and tick-only invocation");
    }

    private static void ExpectLatest(string text)
    {
        string? last = MockHost.Logs.LastOrDefault(line => line.Contains("hudmod held"));
        Require(last != null && last.Contains(text), $"Expected latest held-key log to contain '{text}', got '{last}'");
    }

    private static WeakReference HudLoader()
    {
        var loader = AssemblyLoadContext.All.Single(c => c.Name == "HudMod" && c.IsCollectible);
        return new WeakReference(loader);
    }

    private static void ExpectCollectedNamed(WeakReference loader, string name)
    {
        for (int i = 0; i < 10 && loader.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Require(!loader.IsAlive, $"Previous {name} load context is still rooted");
    }
}
