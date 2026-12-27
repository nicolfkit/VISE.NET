using System.Numerics;
using Vise;
using Vise.Interop;

[ViseModInfo("Native Probe", "1.0", "QA")]
public sealed class NativeMod : ViseMod
{
    private bool _ran;

    public override void OnLoad()
    {
        if (ViseContext.Joaat("INPUT_MOVE_LR") != 0x4D8FB4C1 ||
            ViseContext.Joaat("input_move_lr") != 0x4D8FB4C1 ||
            ViseContext.Joaat("aDdEr") != 0xB779A091)
            throw new Exception("joaat mismatch");
        if (Context.Call(0x51E5C0FFEE000001, 1).Status != Status.Unavailable)
            throw new Exception("native call during OnLoad was not unavailable");
        if (Context.ResolveNativeName("GET_PLAYER_PED", out ulong hash) != Status.Ok || hash != 0x2DFE46C8D8A0DAA1)
            throw new Exception("ResolveNativeName failed");
        var image = Context.GetTargetImage();
        if (image?.Build != "1.0.2.1")
            throw new Exception($"unexpected build {image?.Build}");
        Context.Log("nativemod loaded");
    }

    public override void OnTick(double dtSeconds)
    {
        if (_ran)
            return;
        _ran = true;

        var output = new NativeOut<Vector3>();
        var result = Context.Call(0x51E5C0FFEE000001, -1, 2.25f, false, true, "café 🌍",
            new NativeHandle(10, 11), new Vector3(1, 2, 3), output);
        if (!result.Ok || result.Int32 != -100 || output.Value != new Vector3(1, 2, 3))
            throw new Exception($"typed call failed {result.Status} {result.Int32} {output.Value}");

        var ped = Context.Call(0x2DFE46C8D8A0DAA1, 0);
        if (!ped.Ok || ped.Handle != new NativeHandle(23, 99) || !ped.Handle.IsValid)
            throw new Exception("handle return failed");

        var tooMany = new NativeArg[33];
        if (Context.Call(0x51E5C0FFEE000001, tooMany).Status != Status.InvalidArg)
            throw new Exception("slot cap missed");

        try { _ = new NativeOut<Wide>(); throw new Exception("oversized NativeOut accepted"); }
        catch (ArgumentException) { }

        var inout = new NativeOut<int>(-1);
        if (inout.Value != 0)
            throw new Exception("NativeOut initial value leaked before the call");

        Context.Log("nativemod typed ok");
    }

    public override void OnUnload() => Context.Log("nativemod unloaded");

    private struct Wide
    {
        public long A, B, C;
        public Wide(long a, long b, long c) => (A, B, C) = (a, b, c);
    }
}
