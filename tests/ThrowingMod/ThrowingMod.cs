using Vise;

[ViseModInfo("ThrowingMod", "1.0", "QA")]
public sealed class ThrowingMod : ViseMod
{
    public override void OnLoad()
    {
        Context.Subscribe("qa.fail", (_, _) =>
        {
            Context.Log("thrower event started");
            throw new Exception("intentional event failure");
        });
        Context.Log("thrower loaded");
    }

    public override void OnTick(double dtSeconds)
    {
        Context.Log("thrower tick started");
        throw new Exception("intentional tick failure");
    }

    public override void OnUnload() => throw new Exception("intentional unload failure");
}
