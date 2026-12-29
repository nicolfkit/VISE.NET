using System.Numerics;
using Vise;

[ViseModInfo("Canvas HUD", "1.0", "QA")]
public sealed class HudMod : ViseMod
{
    private HudCanvas? _canvas;
    private bool _draw = true;
    private bool _capture;
    private int _ticks;
    private bool? _lock;

    public override void OnLoad()
    {
        try { _ = new HudCanvas(0, 1, [1, 2, 3, 4]); Fail("zero width accepted"); }
        catch (ArgumentOutOfRangeException) { }
        try { _ = new HudCanvas(1, 1025, new byte[1025 * 4]); Fail("oversized canvas accepted"); }
        catch (ArgumentOutOfRangeException) { }
        try { _ = new HudCanvas(2, 2, new byte[8], 4); Fail("short stride accepted"); }
        catch (ArgumentException) { }

        // 2x2 image with a 12-byte stride. The unused padding must not appear in the upload.
        _canvas = new HudCanvas(2, 2, [1, 2, 3, 4, 5, 6, 7, 8, 99, 99, 99, 99, 9, 10, 11, 12, 13, 14, 15, 16], 12);
        try { Context.SubmitHud(new HudFrame()); Fail("HUD submitted during OnLoad"); }
        catch (InvalidOperationException) { }
        if (Context.TryCaptureInput(new(0x77)))
            Fail("capture succeeded during OnLoad");
        Context.Log("hudmod loaded");
    }

    public override void OnKeyPressed(KeyBind key, bool repeat)
    {
        if (repeat)
            return;
        if (key.VirtualKey == 0x77) // F8
        {
            if (_capture)
            {
                Context.ReleaseInput();
                _capture = false;
                Context.Log("hudmod released");
            }
            else if (Context.TryCaptureInput(new(0x77)))
            {
                _capture = true;
                Context.Log("hudmod captured");
            }
            else Context.Log("hudmod capture denied");
        }
        else if (key.VirtualKey == 'U' && _canvas != null)
        {
            _canvas.Update([21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36]);
            Context.Log("hudmod updated");
        }
        else if (key.VirtualKey == 'H')
        {
            _draw = !_draw;
            Context.Log(_draw ? "hudmod show" : "hudmod hide");
        }
        else if (key.VirtualKey == 'D' && _canvas != null)
        {
            _canvas.Dispose();
            Context.Log("hudmod disposed");
        }
        else if (key.VirtualKey is 'L' or 'N')
            _lock = key.VirtualKey == 'L';
        else if (key.VirtualKey == 'C')
            Context.Log(Context.TryCaptureInput(new(0x77)) ? "hudmod captured" : "hudmod capture denied");
    }

    public override void OnTick(double dtSeconds)
    {
        _ticks++;
        // Key callbacks only record the wish: capture is requested on the tick.
        if (_lock is { } wanted)
        {
            _lock = null;
            Context.Log(Context.TryCaptureInput(new(0x77), wanted) ? $"hudmod lock={wanted}" : "hudmod capture denied");
        }
        if (Context.HasInputCapture)
            _capture = true;
        else if (_capture)
        {
            _capture = false;
            Context.Log("hudmod lost capture");
        }

        Context.Log($"hudmod held K={Context.IsKeyDown('K')} capture={Context.HasInputCapture} tick={_ticks}");
        if (!_draw || _canvas == null)
            return;

        var frame = new HudFrame();
        frame.GameBackdrop(10, 20, 30, 40, BackdropPreset.Flamingos,
            tint: new(5, 6, 7, 8), fallback: new(80, 90, 100, 110));
        frame.GameBackdrop(60, 70, 80, 90);
        frame.Rect(48, 48, 120, 40, new SettingColor(10, 20, 32, 230), 6);
        frame.Gradient(48, 96, 120, 16, new SettingColor(97, 235, 197), new SettingColor(142, 194, 255));
        frame.Line(48, 120, 168, 120, new SettingColor(255, 255, 255), 2);
        frame.Text(56, 56, Context.IsKeyDown('K') ? "K held" : "Canvas HUD", 20,
            new SettingColor(240, 248, 255), TextWeight.Semibold);
        try
        {
            frame.Canvas(_canvas, 50, 140, 20, 20, new SettingColor(255, 255, 255));
        }
        catch (ObjectDisposedException)
        {
            Context.Log("hudmod canvas gone");
            return;
        }
        Context.SubmitHud(frame);
        frame.Text(56, 80, "Mutated", 20, new SettingColor(255, 0, 0));
        if (_ticks == 1)
            Context.Log("hudmod snapshot submitted");
    }

    public override void OnUnload()
    {
        _canvas?.Dispose();
        Context.ReleaseInput();
        Context.Log("hudmod unloaded");
    }

    private void Fail(string message) => throw new Exception(message);
}
