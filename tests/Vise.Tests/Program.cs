using System.Text;
using Vise.Host;
using Vise.Interop;

internal static unsafe class Program
{
    private static int Main(string[] args)
    {
        try
        {
            Layout.Check(args.Single());
            CheckCompatibility();
            RunSession();
            return 0;
        }
        catch (Exception ex)
        {
            foreach (string line in MockHost.Logs)
                Console.Error.WriteLine(line);
            Console.Error.WriteLine($"FAIL {ex}");
            return 1;
        }
    }

    private static Status Initialize(HostApiV1* host, ManagedV1* managed)
    {
        byte[] hostPath = Encoding.UTF8.GetBytes(AppContext.BaseDirectory);
        byte[] modsPath = Encoding.UTF8.GetBytes(Path.Combine(AppContext.BaseDirectory, "mods"));
        fixed (byte* h = hostPath, m = modsPath)
        {
            BootV1 boot = new()
            {
                Size = (uint)sizeof(BootV1),
                Version = 1,
                Host = host,
                HostDir = new() { Data = h, Len = (nuint)hostPath.Length },
                ModsDir = new() { Data = m, Len = (nuint)modsPath.Length }
            };
            delegate* unmanaged[Cdecl]<BootV1*, ManagedV1*, Status> initialize = &Entry.Initialize;
            return initialize(&boot, managed);
        }
    }

    private static void CheckCompatibility()
    {
        var api = MockHost.CreateApi();
        Reject(api with { Size = api.Size - 1 }, "short host table");
        Reject(api with { AbiMajor = 2 }, "wrong major version");
        Reject(api with { AbiMinor = 9 }, "old minor version");
        Console.WriteLine("PASS incompatible host rejection");

        static void Reject(HostApiV1 host, string reason)
        {
            ManagedV1 managed = new() { Size = (uint)sizeof(ManagedV1) };
            Status status = Initialize(&host, &managed);
            MockHost.CheckCallbacks();
            Require(status == Status.AbiMismatch, $"Expected ABI mismatch for {reason}, got {status}");
            Require(MockHost.TickCount == 0 && MockHost.EventCount == 0, $"Leaked registrations for {reason}");
        }
    }

    private static void RunSession()
    {
        // Keep the host table alive until shutdown returns. Boot strings are borrowed only during init.
        HostApiV1 api = MockHost.CreateApi();
        ManagedV1 managed = new() { Size = (uint)sizeof(ManagedV1) };
        Status status = Initialize(&api, &managed);
        Require(status == Status.Ok, $"Initialize returned {status}");
        Require(managed.Shutdown != null, "Missing shutdown callback");
        try
        {
            MockHost.CheckCallbacks();
            Require(MockHost.TickCount > 0 && MockHost.EventCount > 0, "Missing host registrations");
            ExpectLog("fixture loaded");
            ExpectLog("thrower loaded");
            Console.WriteLine("PASS Initialize and mod discovery");

            MockHost.Send("qa.é", "\"café 🍵\"");
            MockHost.Send("qa.fail", "");
            ExpectLog("intentional event failure");
            MockHost.Tick(0.125);
            ExpectLog("intentional tick failure");
            ExpectLog("fixture tick 1 received qa.é \"café 🍵\"");
            ExpectLog("fixture resumed", 0);

            MockHost.Tick(0.125);
            ExpectLog("fixture resumed after 1 ticks");
            ExpectLog("fixture tick 2 received qa.é 42");
            Console.WriteLine("PASS tick continuation and UTF-8 event round trip");

            for (int i = 3; i <= 6; i++)
                MockHost.Tick(0.125);

            int attempts = CountLogs("thrower tick started");
            Require(attempts is > 0 and < 6, $"Expected the throwing mod to stop, saw {attempts} ticks");
            MockHost.Send("qa.fail", "");
            MockHost.Send("qa.é", "true");
            MockHost.Tick(0.125);
            ExpectLog("thrower event started");
            ExpectLog("thrower tick started", attempts);
            ExpectLog("intentional tick failure", attempts);
            ExpectLog("fixture tick 7 received qa.é true");
            ExpectLog("fixture tick ", 7);
            Console.WriteLine("PASS isolation of the throwing mod");
        }
        finally
        {
            managed.Shutdown();
        }

        MockHost.CheckCallbacks();
        ExpectLog("fixture unloaded");
        ExpectLog("intentional unload failure");
        Require(MockHost.TickCount == 0 && MockHost.EventCount == 0,
            $"Shutdown leaked {MockHost.TickCount} ticks and {MockHost.EventCount} subscriptions");
        Console.WriteLine("PASS shutdown and registration cleanup");
    }

    private static int CountLogs(string text) => MockHost.Logs.Count(line => line.Contains(text));

    private static void ExpectLog(string text, int expected = 1)
    {
        int count = CountLogs(text);
        Require(count == expected, $"Expected {expected} log(s) containing '{text}', got {count}");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }
}
