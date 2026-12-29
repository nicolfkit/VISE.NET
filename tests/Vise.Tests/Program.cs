using System.Text;
using Vise.Host;
using Vise.Interop;

internal static unsafe partial class Program
{
    private static int Main(string[] args)
    {
        try
        {
            Layout.Check(args[0]);
            using var install = new Install();
            install.Add("FixtureMod");
            install.Add("ThrowingMod");
            CheckCompatibility();
            install.Run(CheckLifecycle);
            ExpectLog("fixture unloaded");
            ExpectLog("intentional unload failure");
            Console.WriteLine("PASS shutdown and registration cleanup");
            CheckManager(args[1]);
            CheckModApi();
            CheckViseMenu();
            LlmsTests.Run(args[2]);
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

    private static Status Initialize(HostApiV1* host, ManagedV1* managed, string root)
    {
        byte[] hostPath = Encoding.UTF8.GetBytes(Path.Combine(root, "host"));
        byte[] modsPath = Encoding.UTF8.GetBytes(Path.Combine(root, "mods"));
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
            Status status = Initialize(&host, &managed, AppContext.BaseDirectory);
            MockHost.CheckCallbacks();
            Require(status == Status.AbiMismatch, $"Expected ABI mismatch for {reason}, got {status}");
            Require(MockHost.TickCount == 0 && MockHost.EventCount == 0 &&
                    MockHost.HudCount == 0 && MockHost.KeyCount == 0, $"Leaked registrations for {reason}");
        }
    }

    private sealed class Install : IDisposable
    {
        // A runner folder of its own, laid out as installed: dotnet/{host,config,mods}.
        private readonly DirectoryInfo runner = Directory.CreateTempSubdirectory("vise-qa-");
        private readonly DirectoryInfo root;
        public string Runner => runner.FullName;
        public string Mods => Path.Combine(root.FullName, "mods");
        public string Config => Path.Combine(root.FullName, "config");

        public Install()
        {
            root = runner.CreateSubdirectory("dotnet");
            root.CreateSubdirectory("host");
            Directory.CreateDirectory(Mods);
            Directory.CreateDirectory(Config);
        }

        public void Add(string name, bool updated = false)
        {
            var dir = Directory.CreateDirectory(Path.Combine(Mods, name));
            string source = Path.Combine(AppContext.BaseDirectory, updated ? "updated" : "fixtures", name + ".dll");
            File.Copy(source, Path.Combine(dir.FullName, name + ".dll"), overwrite: true);
        }

        public void Run(Action test, bool nullSlots = false, bool capabilities = true,
            NativeSupport natives = NativeSupport.Unavailable, bool gameNatives = false,
            string build = "1.0.2.1", bool canvasSlots = true, ushort abiMinor = 10)
        {
            MockHost.Logs.Clear();
            MockHost.ResetSession();
            MockHost.AbiMinor = abiMinor;
            MockHost.MenuCapabilities = capabilities;
            MockHost.Natives = natives;
            MockHost.GameNatives = gameNatives;
            MockHost.Build = build;
            MockHost.CanvasSlots = canvasSlots;
            MockHost.DisabledControls.Clear();
            // Keep the host table alive until shutdown. Only the boot strings are borrowed during init.
            HostApiV1 api = MockHost.CreateApi();
            if (nullSlots)
            {
                api.RegisterHud = null;
                api.RegisterKey = null;
            }
            ManagedV1 managed = new() { Size = (uint)sizeof(ManagedV1) };
            Status status = Initialize(&api, &managed, root.FullName);
            Require(status == Status.Ok, $"Initialize returned {status}");
            Require(managed.Shutdown != null, "Missing shutdown callback");
            try
            {
                MockHost.CheckCallbacks();
                test();
            }
            finally
            {
                managed.Shutdown();
            }

            MockHost.CheckCallbacks();
            foreach (string line in MockHost.Logs.Where(line => line.Contains("] probe ")))
                Require(line.EndsWith($"thread={Environment.CurrentManagedThreadId}"), $"Mod called off tick thread: {line}");
            Require(MockHost.TickCount == 0 && MockHost.EventCount == 0 &&
                    MockHost.HudCount == 0 && MockHost.KeyCount == 0,
                $"Leaked registrations: tick={MockHost.TickCount}, events={MockHost.EventCount}, " +
                $"HUD={MockHost.HudCount}, key={MockHost.KeyCount}");
        }

        public void Dispose() => runner.Delete(recursive: true);
    }

    private static void CheckLifecycle()
    {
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
