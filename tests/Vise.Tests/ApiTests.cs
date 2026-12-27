using System.Runtime.Loader;
using Vise;

internal static unsafe partial class Program
{
    private const uint F8 = 119;

    private static void CheckModApi()
    {
        CheckHudAndCanvas();
        CheckHeldKeysAndCapture();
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
