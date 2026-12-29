using System.Reflection;
using Vise;
using ViseMenu;
using ViseMenu.Framework;
using ViseMenu.Pages.Self;
using ViseMenu.Pages.Vehicle;
using static ViseMenu.Data.Natives;
using Skill = ViseMenu.Pages.Self.TrainingVm.Skill;

// Runs every scenario on its first tick and logs "gp ok" or "gp FAIL" lines.
[ViseModInfo("Menu probe", "1.0", "QA")]
public sealed class ProbeMod : ViseMod
{
    private bool _done;
    private FakeCalls _calls = new();
    private string Folder => Context.ConfigDirectory;
    private string GarageFile => Path.Combine(Folder, "vise-menu-garage.json");

    public override void OnTick(double dtSeconds)
    {
        if (_done) return;
        _done = true;
        Directory.CreateDirectory(Folder);
        Native(IS_MODEL_A_VEHICLE, 1);
        Native(DOES_ENTITY_EXIST, 1);
        Native(IS_MODEL_VALID, 1);
        Native(HAS_MODEL_LOADED, 1);
        ulong one = BitConverter.SingleToUInt32Bits(1);
        Native(GET_ENTITY_COORDS, one | one << 32, one);
        foreach (var scenario in new Action[] { DamagedGarage, LegacyGarage, FailedEdits, Names, PresetIdentity,
                     TrackerPolicy, GarageTuning, ExternalChange, ModelNameEscapes, TrainingReads, TrainingRemap, TrainingStale })
        {
            try { scenario(); }
            catch (Exception ex) { Context.Log($"gp FAIL {scenario.Method.Name}: {ex}"); }
            File.Delete(GarageFile);
            File.Delete(Path.Combine(Folder, "vise-menu-garage.v1.json"));
        }
        Context.Log("gp done");
    }

    private void Check(bool ok, string what) => Context.Log($"gp {(ok ? "ok" : "FAIL")} {what}");

    // Asks the test host to return this from a native.
    private void Native(ulong hash, params ulong[] slots)
    {
        if (Context.Emit("qa.native", $"{hash} {string.Join(' ', slots)}") != Vise.Interop.Status.Ok) throw new Exception("No native override");
    }

    private Menu Open(IProcessMemory? memory = null)
    {
        var menu = new Menu(Context, new Preferences(false), _calls = new(), memory);
        menu.RegisterAreas();
        menu.Show();
        menu.Tick(.1);
        return menu;
    }

    private static T Member<T>(object from, string name) => (T)from.GetType()
        .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(from)!;
    private static Page Resolve(Menu menu, string id) => (Page)typeof(Menu)
        .GetMethod("Resolve", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(menu, [id])!;
    private static Row Row(Menu menu, string page, string label) =>
        Resolve(menu, page).Rows.First(r => r.Label.StartsWith(label, StringComparison.Ordinal));
    private static bool Has(Menu menu, string page, string label) =>
        Resolve(menu, page).Rows.Any(r => r.Label.StartsWith(label, StringComparison.Ordinal));
    private static void Press(Menu menu, string page, string label) => Row(menu, page, label).Change!(0);
    private static void Commit(Menu menu, string page, string label, string text) => Row(menu, page, label).Commit!(text);
    private static string Toast(Menu menu) => Member<string>(menu, "_toast");
    private static void Spawn(Menu menu, string page = "veh_garage/1", int ticks = 120)
    {
        Press(menu, page, "Spawn");
        for (int i = 0; i < ticks; i++) menu.Tick(.5);
    }

    private static string Entry(string name, string extra = "", string mods = "11,12", string model = "\"0x0000000000000077\"",
        string modelName = "x", double brake = 1) =>
        $$"""{"name":"{{name}}","model_hash":{{model}},"model_name":"{{modelName}}","primary_paint":0,"secondary_paint":0,"pearlescent_paint":0,"tertiary_paint":0,"plate_text":"PLATE1","plate_type":0,"plate_style":0,"mods":[{{mods}}],"lights":[],"handling":{"drift":false,"power":1,"top_speed_pct":0,"brake_strength":{{brake}},"brake_bias":0,"front_height_mm":0,"rear_height_mm":0,"front_camber_deg":0,"rear_camber_deg":0,"front_track_mm":0,"rear_track_mm":0},"dirt":0,"interior_dirt":0,"engine_health":1,"body_health":1,"tank_health":1{{extra}}}""";

    private void Garage(params string[] entries) =>
        File.WriteAllText(GarageFile, $$"""{"version":2,"vehicles":[{{string.Join(',', entries)}}]}""");

    private void SaveCurrent(Menu menu, string name)
    {
        Native(GET_VEHICLE_PED_IS_USING, 555, 0);
        Native(GET_ENTITY_MODEL, 0x77);
        Commit(menu, "veh_garage", "Save Current Vehicle", name);
        Native(GET_VEHICLE_PED_IS_USING, 0, 0);
    }

    private void DamagedGarage()
    {
        string good = Entry("good");
        (string What, string Entry)[] damaged =
        [
            ("text in mods", Entry("bad", mods: "11,\"bad\",13")),
            ("duplicate part", Entry("bad", mods: "11,11")),
            ("roof 3", Entry("bad", ",\"roof_state\":3")),
            ("tracker 5", Entry("bad", ",\"has_tracker\":5")),
            ("preset without kit", Entry("bad", ",\"captured_preset\":42,\"captured_kit\":0")),
            ("missing field", Entry("bad").Replace("\"dirt\":0,", "")),
            ("fraction above 1", Entry("bad").Replace("\"dirt\":0", "\"dirt\":2")),
            ("numeric hash in schema 2", Entry("bad", model: "119")),
            ("repeated key", Entry("bad", ",\"name\":\"other\"")),
            ("nested duplicate key", Entry("bad").Replace("\"power\":1", "\"power\":1,\"power\":2")),
            ("paint missing from parts", Entry("bad").Replace("\"primary_paint\":0", "\"primary_paint\":99")),
            ("duplicate light group", Entry("bad").Replace("\"lights\":[]",
                "\"lights\":[{\"group\":9,\"on\":true},{\"group\":9,\"on\":false}]")),
            ("oversized parts list", Entry("bad", mods: string.Join(',', Enumerable.Range(1, 257)))),
            ("invalid kit", Entry("bad", ",\"captured_kit\":4294967295")),
            ("fractional tracker", Entry("bad", ",\"has_tracker\":0.5")),
            ("duplicate name", Entry("GOOD")),
        ];
        foreach (var (what, entry) in damaged)
        {
            Garage(good, entry);
            string before = File.ReadAllText(GarageFile);
            var menu = Open();
            SaveCurrent(menu, "another");
            Check(!Has(menu, "veh_garage", "good") && File.ReadAllText(GarageFile) == before,
                "damaged garage is refused and kept: " + what);
            menu.Restore();
        }
        const string future = """{"version":3,"vehicles":[],"future_data":42}""";
        File.WriteAllText(GarageFile, future);
        var newer = Open();
        SaveCurrent(newer, "another");
        Check(File.ReadAllText(GarageFile) == future && !Has(newer, "veh_garage", "another"),
            "a newer garage is protected even when the vehicle list is empty");
        newer.Restore();
    }

    // What VISE.NET 0.4.0 wrote: no version, a numeric hash, loosely cleaned names and plates.
    private void LegacyGarage()
    {
        string longName = new('é', 50);
        string entry = Entry(longName, model: "18364758544493064720").Replace("PLATE1", "ab-12")
            .Replace("\"plate_style\":0", "\"plate_style\":99");
        File.WriteAllText(GarageFile, $$"""{"vehicles":[{{entry}}]}""");
        byte[] original = File.ReadAllBytes(GarageFile);
        var menu = Open();
        string name = new('é', 32);
        Check(Has(menu, "veh_garage", name), "a 0.4.0 garage loads with names cut to 64 bytes");
        SaveCurrent(menu, "new");
        string written = File.ReadAllText(GarageFile);
        Check(written.Contains("\"version\": 2") && written.Contains("\"0xfedcba9876543210\"") &&
              written.Contains($"\"{name}\"") && written.Contains("\"AB12\""), "it is rewritten as schema 2: " + Toast(menu));
        menu.Restore();
        menu = Open();
        Check(Has(menu, "veh_garage", name) && Has(menu, "veh_garage", "new"), "the rewritten garage loads");
        Commit(menu, "veh_garage/2", "Rename", "changed");
        Check(Has(menu, "veh_garage", "changed") &&
              File.ReadAllBytes(Path.Combine(Folder, "vise-menu-garage.v1.json")).SequenceEqual(original),
            "schema 1 backup survives subsequent schema 2 edits byte for byte");
        menu.Restore();
    }

    private void FailedEdits()
    {
        if (OperatingSystem.IsWindows()) return;
        Garage(Entry("one"), Entry("two"));
        var menu = Open();
        var mode = File.GetUnixFileMode(Folder);
        File.SetUnixFileMode(Folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            Press(menu, "veh_garage/1", "Delete");
            Commit(menu, "veh_garage/2", "Rename", "renamed");
            SaveCurrent(menu, "third");
        }
        finally { File.SetUnixFileMode(Folder, mode); }
        Check(Has(menu, "veh_garage", "one") && Has(menu, "veh_garage", "two") && !Has(menu, "veh_garage", "renamed") &&
              !Has(menu, "veh_garage", "third"), "failed saves leave the garage as it was");
        SaveCurrent(menu, "later");
        string written = File.ReadAllText(GarageFile);
        Check(written.Contains("\"one\"") && written.Contains("\"two\"") && written.Contains("\"later\"") &&
              !written.Contains("renamed") && !written.Contains("third"), "a failed edit is not committed later");
        menu.Restore();
    }

    private void ExternalChange()
    {
        const string future = """{"version":3,"vehicles":[],"future_data":42}""";
        string backup = Path.Combine(Folder, "vise-menu-garage.v1.json");
        foreach (bool legacy in new[] { false, true })
        {
            if (legacy) File.WriteAllText(GarageFile, $$"""{"vehicles":[{{Entry("original")}}]}""");
            else Garage(Entry("original"));
            var menu = Open();
            File.WriteAllText(GarageFile, future);
            Commit(menu, "veh_garage/1", "Rename", "after");
            SaveCurrent(menu, "added");
            Press(menu, "veh_garage/1", "Delete");
            Check(File.ReadAllText(GarageFile) == future && !File.Exists(backup) && Has(menu, "veh_garage", "original"),
                $"a schema {(legacy ? 1 : 2)} garage replaced during play is not overwritten: {Toast(menu)}");
            menu.Restore();
        }
        Garage(Entry("original"));
        var open = Open();
        File.Delete(GarageFile);
        SaveCurrent(open, "added");
        Check(!File.Exists(GarageFile), "a garage removed during play is not recreated");
        open.Restore();
    }

    private void ModelNameEscapes()
    {
        const string name = @"left\tmiddle\r\nright";
        Garage(Entry("car", modelName: name));
        var menu = Open();
        Commit(menu, "veh_garage/1", "Rename", "renamed");
        string written = File.ReadAllText(GarageFile);
        Check(written.Contains($"\"{name}\""), "tab, CR and LF in a model name are kept: " + Toast(menu));
        menu.Restore();
    }

    private void TrainingRemap()
    {
        var older = new Skill(1, 10, 1);
        var wanted = new Skill(2, 0, 0);
        foreach (bool rollback in new[] { false, true })
        {
            var memory = Arena();
            var (vm, _) = Scan(memory);
            int reads = 0;
            // The page becomes another allocation, with the same bytes, during the last read before a write.
            memory.BeforeRead = (address, length) =>
            {
                if (address != Strength || length != 12 || reads++ != (rollback ? 1 : 0)) return;
                int page = memory.Regions.FindIndex(r => r.Base == Young);
                var bytes = memory.Regions[page].Bytes;
                memory.Regions[page] = new(Young, Young, bytes[..0x2000]);
                memory.Regions.Add(new(Physique, Physique, bytes[0x2000..]));
            };
            if (rollback) memory.RefuseWrite = address => address == Record + 4;
            bool written = vm.Write(0, 0, wanted, out _);
            Check(!written && memory.Get<Skill>(Strength) == (rollback ? wanted : older),
                (rollback ? "a rollback" : "a training write") + " never lands in an unrelated allocation");
        }
    }

    private void Names()
    {
        var menu = Open();
        SaveCurrent(menu, "Sam's \"car\" \\ é 🚗");
        SaveCurrent(menu, new string('é', 40));
        string prefix = new('x', 60);
        SaveCurrent(menu, prefix + "🚗tail");
        SaveCurrent(menu, new string('y', 61) + "🚗");
        string written = File.ReadAllText(GarageFile);
        Check(written.Contains("\"Sam's \\\"car\\\" \\\\ é 🚗\"") && !written.Contains("\\u"),
            "names are written without unicode escapes");
        Check(written.Contains($"\"{new string('é', 32)}\"") && !written.Contains(new string('é', 33)),
            "names are limited to 64 bytes");
        menu.Restore();
        menu = Open();
        Check(Has(menu, "veh_garage", "Sam's \"car\" \\ é 🚗"), "the written names load again");
        Check(Row(menu, "veh_garage", prefix).Label == prefix + "🚗" &&
              Row(menu, "veh_garage", "yyy").Label == new string('y', 61),
            "a four-byte character fits exactly or is omitted whole at the byte limit");
        menu.Restore();
    }

    private void PresetIdentity()
    {
        var rope = ViseMenu.Data.Catalogs.DevilsRope;
        string Saved(string name, ulong hash) =>
            Entry(name, $",\"factory_preset\":{rope.Preset}", model: $"\"0x{hash:x16}\"", modelName: "gauntlet4");
        Garage(Saved("other", 0x77), Saved("real", VehicleModels.Hash("gauntlet4")));
        var menu = Open();
        Check(!Row(menu, "veh_garage", "other").Help.Contains(rope.Display) &&
              !Has(menu, "veh_garage/1", "Factory Preset"), "a preset is not vouched for by the stored model name");
        Check(Row(menu, "veh_garage", "real").Help.Contains(rope.Display) && Has(menu, "veh_garage/2", "Factory Preset"),
            "the model hash lists its presets");
        Native(GET_ENTITY_MODEL, 0x77);
        Press(menu, "veh_garage/1", "Spawn");
        Check(Toast(menu).Contains("unverified preset"), "the mismatched preset is not applied: " + Toast(menu));
        menu.Restore();
    }

    private void TrackerPolicy()
    {
        // kBasicTrackerHash in scarlett_runtime.hpp. An ordinary part would always be added.
        const uint basicTracker = 0x8BC8BE8D;
        Garage(Entry("tracked", ",\"has_tracker\":1", mods: $"11,12,{basicTracker}"));
        var menu = Open();
        var area = Member<List<Action<double>>>(menu, "_ticks").Select(t => t.Target).First(t => t is VehicleArea)!;
        object spawn = Member<object>(area, "_spawn");
        var trackers = spawn.GetType().GetField("Trackers", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
        trackers.SetValue(spawn, false);
        Native(GET_ENTITY_MODEL, 0x77);
        Press(menu, "veh_garage/1", "Spawn");
        trackers.SetValue(spawn, true); // while the vehicle is still loading
        for (int i = 0; i < 120; i++) menu.Tick(.5);
        Check(_calls.TrackerRemovals == 0, "queued keep policy survives enabling tracker removal");
        Press(menu, "veh_garage/1", "Spawn");
        trackers.SetValue(spawn, false);
        for (int i = 0; i < 120; i++) menu.Tick(.5);
        Check(_calls.TrackerRemovals > 0 && !Toast(menu).Contains("missing"),
            "queued strip policy survives disabling tracker removal: " + Toast(menu));
        menu.Restore();
    }

    private void GarageTuning()
    {
        Garage(Entry("braked", brake: 2));
        var menu = Open();
        string Brake() => Row(menu, "veh_handling", "Brake Strength").Value!();
        string stock = Brake();
        Native(GET_ENTITY_MODEL, 0x77);
        Spawn(menu);
        ulong car = _calls.LastSpawned.Low;
        Check(Brake() == stock, "a parked garage vehicle leaves the sliders alone: " + Toast(menu));
        Native(GET_VEHICLE_PED_IS_USING, car, 0);
        Native(IS_PED_IN_ANY_VEHICLE, 1);
        menu.Tick(.5);
        string mine = Brake();
        Check(mine != stock && mine.StartsWith('2'), $"getting in loads its brake setting: {stock} -> {mine}");
        Commit(menu, "veh_garage", "Save Current Vehicle", "copy");
        Check(File.ReadAllText(GarageFile).Split("\"brake_strength\": 2").Length == 3, "saving it again keeps the brake setting");
        Native(GET_VEHICLE_PED_IS_USING, 0, 0);
        Native(IS_PED_IN_ANY_VEHICLE, 0);
        menu.Tick(.5);
        Check(Brake() == stock, "getting out brings the previous settings back: " + Brake());
        Native(GET_VEHICLE_PED_IS_USING, car, 0);
        Native(IS_PED_IN_ANY_VEHICLE, 1);
        menu.Tick(.5);
        Check(Brake() == mine, "the vehicle remembers its settings");
        Press(menu, "veh_handling", "Reset Handling");
        menu.Tick(.5);
        Check(Brake() == stock, "reset returns to stock while inside");
        Native(GET_VEHICLE_PED_IS_USING, 0, 0);
        Native(IS_PED_IN_ANY_VEHICLE, 0);
        menu.Restore();
    }

    private const ulong Young = 0x200000000, Old = 0x300000000, Image = 0x140000000,
        MapType = Image + 0x0ABC4750, Map = Young + 0x100, Owner = Young + 0x1000, Physique = Young + 0x2000,
        Record = Physique + 8, Strength = Record + 20, Elsewhere = Young + 0x3000;

    // Jason's record in a story VM arena. The last page of the young window can belong to someone else.
    private static FakeMemory Arena(ulong owner = Owner)
    {
        var memory = new FakeMemory();
        memory.Map(Image + 0x0ABCE178, 8);
        memory.Put(Image + 0x0ABCE178, Young);
        memory.Map(Image + 0x0ABCE1E8, 8);
        memory.Put(Image + 0x0ABCE1E8, Old);
        memory.Map(Young, 0x3000);
        memory.Map(Elsewhere, 0x1000);
        memory.Map(Young + 0x4000, 0x200000 - 0x4000, Young);
        memory.Map(Old, 0x1000000);
        memory.Put(Map, MapType | 0xAB00000000000000);
        memory.Put(Map + 8, 1u);
        memory.Put(Map + 12, 1u);
        memory.Put(Map + 16, 24UL);
        memory.Put(Map + 40 + 8, TrainingVm.Characters[0]);
        memory.Put(Map + 40 + 16, owner);
        memory.Put(owner + 12, TrainingVm.Characters[0]);
        memory.Put(owner + 16, 0u);
        memory.Put(owner + 20, TrainingVm.Scopes[0]);
        memory.Put(owner + 0x50, Physique);
        memory.Put(Record, new TrainingVm.Record
        {
            Character = TrainingVm.Characters[0], Body = 4, Strength = new(1, 10, 1), Cardio = new(1, 0, 0), FocusLevel = 1
        });
        return memory;
    }

    private (TrainingVm Vm, bool Found) Scan(FakeMemory memory)
    {
        var vm = new TrainingVm(new GameMemory(Context, Context.GetTargetImage(), memory));
        int found = 0;
        for (int i = 0; i < 40 && found == 0; i++) found = vm.Poll(i * .1, 1, true);
        return (vm, found == 1);
    }

    private void TrainingReads()
    {
        var memory = Arena();
        var (vm, found) = Scan(memory);
        Check(found && vm.Read(0, out var record) && record.Strength == new Skill(1, 10, 1), "the training record is found");
        Check(vm.Write(0, 0, new(2, 0, 0), out _) && memory.Get<Skill>(Strength) == new Skill(2, 0, 0) &&
              memory.Get<int>(Record + 4) == 8, "a training write changes the skill and body shape");

        // The page holding the cached record now belongs to an unrelated allocation.
        int young = memory.Regions.FindIndex(r => r.Base == Young);
        memory.Regions[young] = memory.Regions[young] with { AllocationBase = Young + 0x80 };
        Check(!vm.Read(0, out _), "a cached record outside the heap allocation is not read");
        Check(!Scan(Arena(owner: Elsewhere)).Found, "an owner in an unrelated allocation is not followed");
        Check(!Scan(Arena(owner: Elsewhere - 0x40)).Found,
            "an owner spanning a heap page and an unrelated page is rejected");

        memory = Arena();
        (vm, _) = Scan(memory);
        memory.BeforeRead = (address, length) =>
        {
            if (address == Record + 4 && length == sizeof(int)) memory.Put(Record + 4, 12);
        };
        Check(!vm.Write(0, 0, new(2, 0, 0), out _) && memory.Get<int>(Record + 4) == 12 &&
              memory.Get<Skill>(Strength) == new Skill(1, 10, 1),
            "a concurrent body change is preserved while the skill rolls back");

        memory = Arena();
        (vm, _) = Scan(memory);
        var newer = new Skill(3, 77, 2);
        int reads = 0;
        // The game updates the field after the record was read.
        memory.BeforeRead = (address, length) =>
        {
            if (address == Strength && length == 12 && reads++ == 0) memory.Put(Strength, newer);
        };
        Check(!vm.Write(0, 0, new(2, 0, 0), out _) && memory.Get<Skill>(Strength) == newer,
            "a training write does not overwrite a newer value");

        memory = Arena();
        (vm, _) = Scan(memory);
        memory.RefuseWrite = address =>
        {
            if (address != Record + 4) return false;
            memory.Put(Strength, newer);
            return true;
        };
        Check(!vm.Write(0, 0, new(2, 0, 0), out _) && memory.Get<Skill>(Strength) == newer,
            "a rollback does not overwrite a newer value");
    }

    private void TrainingStale()
    {
        var memory = Arena();
        var menu = Open(memory);
        typeof(Menu).GetField("_page", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(menu, Resolve(menu, "self_training_jason"));
        bool Ready() => Has(menu, "self_training_jason", "Max Out Training");
        for (int i = 0; i < 60 && !Ready(); i++) menu.Tick(.1);
        Check(Ready(), "the training page shows the record");
        int reads = 0;
        // Valid for the poll, gone for the read that follows it in the same tick.
        memory.BeforeRead = (address, length) =>
        {
            if (address == Record && length > 8 && reads++ == 1) memory.Put(Record, 0u);
        };
        menu.Tick(1);
        Check(reads >= 2 && !Ready(), "a failed read clears the ready state");
        menu.Restore();
    }
}
