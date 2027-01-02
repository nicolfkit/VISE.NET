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
                     TrackerPolicy, GarageTuning, ExternalChange, ModelNameEscapes, TrainingReads, TrainingRemap, TrainingStale,
                     StartSettings, DamagedStartSettings, FlightKeys, AttachmentRules, AttachmentRestore, VersionPicker,
                     StartConfirmation, DuplicateStartKeys, StartCapacity, StartWrites, LoadoutFiles, OtherFiles,
                     StripBudget, WeaponRemoval, JumpSwitch, OptOutJump, QuickSearch, MorphHandoff, TrainingRegions,
                     CoreLanguageAtLoad, HeldKeys, UnfinishedSaveEntry, ReplacedScriptItem, ExtraFileData,
            StripThenRemoveAll, PendingLoadout })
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
        var rope = ViseMenu.Data.Catalogs.FactoryVersions.First(v => v.Display.Contains("Devil"));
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

    private string StartFile => Path.Combine(Folder, StartStates.FileName);

    private void StartSettings()
    {
        File.Delete(StartFile);
        var menu = Open();
        Check(menu.Starts.StateOf("self/no_ragdoll") == StartState.Save &&
              menu.Starts.StateOf("world_pop/random_cops") == StartState.On &&
              menu.Starts.StateOf("ext_mod/thing") == StartState.Leave &&
              menu.Starts.StateOf("misc/hide_hud") == StartState.Off, "toggles have upstream's default start states");
        Check(StartStates.SharedRow("camera/hide_game_hud") == "misc/hide_hud" && !StartStates.Allowed("settings/x") &&
              !StartStates.Allowed("vehicle/engine_on_off"), "shared rows share a state and one-off rows have none");
        Check(StartStates.NeedsConfirmation("self/noclip", StartState.On) &&
              !StartStates.NeedsConfirmation("self/noclip", StartState.Off), "noclip at start needs a second press");
        menu.Starts.Set("self/no_ragdoll", "No Ragdoll", StartState.On);
        menu.Starts.Set("self/fireproof", "Fireproof", StartState.Off);
        Press(menu, "self", "Bulletproof");
        menu.Starts.RowUsed();
        menu.Tick(.1);
        menu.Tick(.5);
        menu.Restore();
        var next = Open();
        Check(Row(next, "self", "No Ragdoll").Value!() == "ON" && Row(next, "self", "Bulletproof").Value!() == "ON" &&
              Row(next, "self", "Fireproof").Value!() == "OFF",
            "ON and SAVE toggles come back at start: " + File.ReadAllText(StartFile));
        next.Starts.Reset();
        Check(next.Starts.StateOf("self/no_ragdoll") == StartState.Save &&
              next.Starts.StateOf("self/fireproof") == StartState.Save && next.Starts.Entries.Count == 0,
            "reset forgets the start settings");
        next.Restore();
        File.Delete(StartFile);
    }

    private void DamagedStartSettings()
    {
        const string bad = """{"version":1,"start_states":[{"row":"self/no_ragdoll","label":"x","state":"ON"},{"row":"settings/x","label":"x","state":"ON"}]}""";
        File.WriteAllText(StartFile, bad);
        var menu = Open();
        Check(Row(menu, "self", "No Ragdoll").Value!() == "OFF", "no part of a damaged start file is applied");
        menu.Starts.Set("self/fireproof", "Fireproof", StartState.On);
        menu.Tick(2);
        Check(File.ReadAllText(StartFile) == bad, "a damaged start file is left as it is");
        menu.Restore();
        File.Delete(StartFile);
    }

    private string In(string name) => Path.Combine(Folder, name);

    private void StartConfirmation()
    {
        File.Delete(StartFile);
        var menu = Open();
        menu.Starts.Set("self/noclip", "Noclip", StartState.Off);
        menu.Starts.Set("ext_test/risky", "Risky", StartState.Off, "test/risky");
        Press(menu, "settings_start", "Noclip");
        Press(menu, "settings_start", "Risky");
        Check(menu.Starts.StateOf("self/noclip") == StartState.Off &&
              menu.Starts.StateOf("ext_test/risky") == StartState.Off && Toast(menu).Contains("Press again"),
            "F1 one press in At Start does not switch a risky row on");
        Press(menu, "settings_start", "Risky");
        Check(menu.Starts.StateOf("ext_test/risky") == StartState.On, "F1 a second press does");
        menu.Restore();
        File.Delete(StartFile);
    }

    private void DuplicateStartKeys()
    {
        const string bad = """{"version":1,"start_states":[{"row":"self/no_ragdoll","label":"x","state":"OFF","state":"ON"}]}""";
        File.WriteAllText(StartFile, bad);
        var menu = Open();
        menu.Starts.Set("self/fireproof", "Fireproof", StartState.On);
        Check(Row(menu, "self", "No Ragdoll").Value!() == "OFF" && File.ReadAllText(StartFile) == bad,
            "F5 a repeated property refuses the start file");
        menu.Restore();
        File.Delete(StartFile);
    }

    private void StartCapacity()
    {
        var rows = string.Join(',', Enumerable.Range(0, 128)
            .Select(i => $$"""{"row":"ext_test/item{{i}}","label":"x","state":"ON","target":"test/item{{i}}"}"""));
        File.WriteAllText(StartFile, $$"""{"version":1,"start_states":[{{rows}}]}""");
        var menu = Open();
        Press(menu, "self", "Bulletproof");
        menu.Starts.RowUsed();
        menu.Tick(.1);
        menu.Tick(.5);
        menu.Restore();
        var next = Open();
        Check(next.Starts.Entries.Count == 128, "F6 a full start file stays loadable: " + next.Starts.Entries.Count);
        Press(next, "self", "Fireproof");
        next.Starts.RowUsed();
        next.Tick(.1);
        next.Tick(.5);
        Check(Toast(next).StartsWith("Not remembered"), "T6a a full start file is reported: " + Toast(next));
        next.Restore();
        File.Delete(StartFile);
    }

    private void StartWrites()
    {
        File.Delete(StartFile);
        var menu = Open();
        Press(menu, "self", "Bulletproof");
        menu.Starts.RowUsed();
        menu.Tick(.1);
        menu.Restore();
        var next = Open();
        Check(Row(next, "self", "Bulletproof").Value!() == "ON", "F7 a SAVE value switched just before unload is kept");
        File.WriteAllText(StartFile, """{"version":1,"start_states":[]}""");
        next.Starts.Set("self/fireproof", "Fireproof", StartState.On);
        Check(next.Starts.StateOf("self/fireproof") == StartState.Save && Toast(next).StartsWith("Could not save"),
            "F7 a failed start edit is not kept or reported as done: " + Toast(next));
        Check(!next.Starts.Reset(), "F7 a failed reset is reported");
        next.Restore();
        File.Delete(StartFile);
    }

    private void LoadoutFiles()
    {
        string file = In("loadouts.json");
        const string future = """{"version":7,"loadouts":[{"name":"mine"}]}""";
        File.WriteAllText(file, future);
        var menu = Open();
        Press(menu, "loadouts", "Save Current Loadout");
        Check(File.ReadAllText(file) == future, "F8 a newer loadout file is left alone");
        menu.Restore();
        File.WriteAllText(file, """{"version":1,"loadouts":[{"name":"mine","primary_weapon_hash":55,"later":7,"primary_weapon_attachments":[{"item":12,"slot":5},{"item":13,"slot":5}]}]}""");
        menu = Open();
        Press(menu, "loadouts", "Save Current Loadout");
        using (var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file)))
        {
            var mine = doc.RootElement.GetProperty("loadouts")[0];
            Check(mine.GetProperty("primary_weapon_attachments").GetArrayLength() == 2 &&
                  mine.GetProperty("later").GetInt32() == 7, "F8 a saved loadout is not rewritten by saving another");
        }
        File.WriteAllText(file, future);
        Press(menu, "loadouts_delete", "Delete: mine");
        Check(Has(menu, "loadouts_delete", "Delete: mine") && Toast(menu).StartsWith("Could not delete"),
            "F8 a failed delete keeps the loadout: " + Toast(menu));
        Check(File.ReadAllText(file) == future, "F8 a loadout file changed on disk is not overwritten");
        menu.Restore();
        File.Delete(file);
    }

    private void OtherFiles()
    {
        (string File, string Text)[] damaged =
        [
            ("favorites.json", """{"vehicle":["gauntlet4",77]}"""),
            ("row_bindings.json", """{"enabled":true,"bindings":[{"row":"self/god_mode","key":999,"modifiers":0,"when":0,"label":"God Mode"}]}"""),
            ("shell-options.json", """{"gamepad":"bad","speedometer":99}"""),
        ];
        foreach (var (name, text) in damaged) File.WriteAllText(In(name), text);
        var menu = Open();
        menu.Favorites.Toggle(new("vehicle", "test"));
        Press(menu, "settings_key_bindings", "Enable Key Bindings");
        Press(menu, "settings", "Live Telemetry HUD");
        foreach (var (name, text) in damaged)
            Check(File.ReadAllText(In(name)) == text, "F9 a damaged file is not rewritten: " + name);
        menu.Restore();
        foreach (var (name, _) in damaged) File.Delete(In(name));

        menu = Open();
        menu.Favorites.Toggle(new("vehicle", "one"));
        Press(menu, "settings_key_bindings", "Enable Key Bindings");
        Press(menu, "settings", "Live Telemetry HUD");
        foreach (var (name, _) in damaged) File.WriteAllText(In(name), "{}");
        menu.Favorites.Toggle(new("vehicle", "two"));
        Press(menu, "settings_key_bindings", "Enable Key Bindings");
        Press(menu, "settings", "Live Telemetry HUD");
        foreach (var (name, _) in damaged)
            Check(File.ReadAllText(In(name)) == "{}", "F9 a file changed on disk is not overwritten: " + name);
        menu.Restore();
        foreach (var (name, _) in damaged) File.Delete(In(name));
    }

    private static ViseMenu.Pages.Weapon.WeaponArea Weapons(Menu menu) => Member<List<Action<double>>>(menu, "_ticks")
        .Select(t => t.Target).OfType<ViseMenu.Pages.Weapon.WeaponArea>().Single();

    private Menu Armed()
    {
        Native(GET_PLAYER_PED, 5, 0);
        Native(INVENTORY_GET_INVENTORY_ID_FROM_PED, 7);
        return Open();
    }

    private void StripBudget()
    {
        var menu = Armed();
        for (uint i = 1; i <= 6; i++) _calls.Children[i] = true;
        Press(menu, "weap_customize", "Strip All");
        int before = _calls.Transactions.Count;
        menu.Tick(.1);
        int first = _calls.Transactions.Count;
        menu.Tick(.1);
        Check(before == 0 && first == 4 && _calls.Transactions.Count == 6,
            $"F4 Strip All stays inside the transaction budget: {before} {first} {_calls.Transactions.Count}");
        menu.Restore();
    }

    private void WeaponRemoval()
    {
        var menu = Armed();
        Weapons(menu).Reattach(new NativeHandle(5, 0), new(55, "Gun", 1, [new(14, 101)]));
        var jobs = Member<System.Collections.IList>(Weapons(menu), "_jobs");
        Check(jobs.Count == 1 && Member<bool>(jobs[0]!, "Reselect"), "F10 an acquired weapon is reselected");
        menu.Tick(.1);
        Press(menu, "weapon", "Remove All Weapons");
        _calls.Transactions.Clear();
        menu.Tick(.1);
        Check(_calls.Transactions.Count == 0, "F10 removing weapons drops pending attachments: " +
            string.Join(", ", _calls.Transactions));
        Native(IS_WEAPON_VALID, 1);
        _calls.GiveStuck = true;
        Weapons(menu).Acquire("", new ViseMenu.Pages.Weapon.LoadoutWeapon(66, "Other", 1));
        Press(menu, "weapon", "Remove All Weapons");
        Check(Toast(menu) == "Weapon request already pending", "F10 weapons are not removed under a pending give: " + Toast(menu));
        menu.Restore();
    }

    private void JumpSwitch()
    {
        var menu = Armed();
        Press(menu, "self", "Super Jump");
        menu.Tick(.1);
        Native(GET_PLAYER_PED, 6, 0);
        menu.Tick(.1);
        Check(_calls.Flags.Contains("clear 5:SuperJump"), "F11 Super Jump leaves the previous ped");
        menu.Settings.SuperJump = false;
        menu.Restore();
        Native(GET_PLAYER_PED, 5, 0);
    }

    private void OptOutJump()
    {
        File.Delete(StartFile);
        Menu OptedOut()
        {
            var menu = new Menu(Context, new Preferences(false) { PersistToggles = false }, _calls = new());
            menu.RegisterAreas();
            menu.Tick(.1);
            return menu;
        }
        var menu = OptedOut();
        Press(menu, "self", "Super Jump");
        menu.Starts.RowUsed();
        menu.Tick(.1);
        menu.Tick(.5);
        menu.Restore();
        var next = OptedOut();
        Check(Row(next, "self", "Super Jump").Value!() == "OFF", "F12 opting out of saved toggles covers Super Jump");
        next.Restore();
        File.Delete(StartFile);
    }

    private void QuickSearch()
    {
        var menu = Open();
        var model = ViseMenu.Data.Catalogs.FactoryModels.First(m => m.Model == "gauntlet4");
        var variant = ViseMenu.Data.Catalogs.VehicleVariants[0];
        Check(Row(menu, "veh_search", model.Display).Target == "veh_versions_gauntlet4" &&
              Resolve(menu, "veh_search").Rows.Any(r => r.Label == variant.Display),
            "F13 Quick Search has the version picker and the named variants");
        menu.Restore();
    }

    // The switch back fails here, as it does in the mock: the protagonist must not be forgotten.
    private void MorphHandoff()
    {
        var menu = Armed();
        var morph = ViseMenu.Pages.Wardrobe.ModelMorph.Of(menu);
        void Set(string name, object value) => morph.GetType()
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(morph, value);
        Set("_original", new NativeHandle(40, 0));
        Set("_hidden", true);
        Member<HashSet<NativeHandle>>(morph, "_temps").Add(new NativeHandle(5, 0));
        menu.Restore();
        Check(Handoff()?.ContainsKey("morph.original") == true,
            "F3 a failed switch back keeps the protagonist for the next instance");
        var next = Open();
        Check(ViseMenu.Pages.Wardrobe.ModelMorph.Original(next) == new NativeHandle(40, 0), "F3 which takes it over");
        next.Restore();
        AppDomain.CurrentDomain.SetData(HandoffKey, null);
    }

    private string HandoffKey => "ViseMenu.Handoff|" + Path.GetFullPath(Context.ConfigDirectory);
    private Dictionary<string, ulong[]>? Handoff() =>
        AppDomain.CurrentDomain.GetData(HandoffKey) as Dictionary<string, ulong[]>;

    private void TrainingRegions()
    {
        var memory = new FakeMemory();
        memory.Map(0x20000000, 0x1000);
        memory.Map(0x20001000, 0x1000, 0x20000000);
        memory.Map(0x30000000, 0x1000).Protect = 1;
        var menu = Open(memory);
        Check(!menu.Memory.ReadRecord<ulong>(0x20000FFC, out _, (0x20000000UL, 0x2000UL)) &&
              menu.Memory.ReadRecord<ulong>(0x20000FF0, out _, (0x20000000UL, 0x2000UL)),
            "a training record must lie in one region");
        Check(!menu.Memory.ReadCommitted<ulong>(0x30000000, out _) && menu.Memory.ReadCommitted<ulong>(0x20000000, out _),
            "heap pointers are read only from readable regions");
        menu.Restore();
    }

    private void CoreLanguageAtLoad()
    {
        var menu = Open();
        var ask = Menu.CoreLanguage;
        try
        {
            Menu.CoreLanguage = () => "de";
            var fresh = new Preferences(false);
            Menu.AdoptCoreLanguage(fresh, In("absent.json"), menu.Translator);
            var chosen = new Preferences(false);
            File.WriteAllText(In("chosen.json"), """{"Language":"en"}""");
            Menu.AdoptCoreLanguage(chosen, In("chosen.json"), menu.Translator);
            Check(fresh.Language == "de" && chosen.Language == "en",
                "the core language is asked once, unless the player chose one");
        }
        finally { Menu.CoreLanguage = ask; }
        menu.Restore();
    }

    private void FlightKeys()
    {
        uint Layout(uint scan) => scan == 0x11 ? 'Z' : 0u;
        Check(KeyLayout.Map(0, 'W', Layout) == 'Z' && KeyLayout.Map(0, 'S', Layout) == 'S' &&
              KeyLayout.Map(1, 'W', Layout) == 'W' && KeyLayout.Map(2, 'A', Layout) == 'Q' &&
              KeyLayout.Map(2, 'Q', Layout) == 'A' && KeyLayout.Map(3, 'Z', Layout) == 'Y', "flight keys follow the layout");
    }

    private void AttachmentRules()
    {
        var kept = ViseMenu.Pages.Weapon.AttachmentLogic.Sanitize(9,
            [new(1, 5), new(1, 6), new(2, 5), new(9, 7), new(0, 8), new(3, 0xA1212100), new(4, 0)]);
        Check(kept.Select(a => a.Item).SequenceEqual([1u, 3u, 4u]) && kept[1].Slot == 0,
            "saved attachments keep one item per slot");
        Check(ViseMenu.Pages.Weapon.AttachmentLogic.Label("~s~Red~n~Dot") == "Red Dot" &&
              ViseMenu.Pages.Weapon.AttachmentLogic.Label("Press ~INPUT_AIM~") == "", "button prompts are not mod names");
    }

    private void AttachmentRestore()
    {
        var menu = Open();
        Native(INVENTORY_GET_INVENTORY_ID_FROM_PED, 7);
        var area = Member<List<Action<double>>>(menu, "_ticks").Select(t => t.Target)
            .First(t => t is ViseMenu.Pages.Weapon.WeaponArea)!;
        Attachment[] parts = [.. Enumerable.Range(1, 6).Select(i => new Attachment((uint)i, (uint)(100 + i)))];
        area.GetType().GetMethod("Restore", BindingFlags.Instance | BindingFlags.NonPublic, null,
                [typeof(NativeHandle), typeof(uint), typeof(string), typeof(IReadOnlyList<Attachment>), typeof(bool)], null)!
            .Invoke(area, [new NativeHandle(5, 0), 55u, "gun", parts, false]);
        menu.Tick(.1);
        Check(_calls.Transactions.Count == 4, "at most four inventory transactions a tick: " + _calls.Transactions.Count);
        for (int i = 0; i < 10; i++) menu.Tick(.1);
        Check(_calls.Children.Count == 6 && _calls.Children.Values.All(worn => worn) && _calls.Transactions.Count == 12 &&
              _calls.Mounts == 6, "every attachment is added once, worn and mounted");
        menu.Restore();
    }

    private void VersionPicker()
    {
        var menu = Open();
        var model = ViseMenu.Data.Catalogs.FactoryModels.First(m => m.Model == "gauntlet4");
        var category = VehicleModels.FindName("gauntlet4")!.Value.Category;
        var row = Row(menu, category, model.Display);
        Check(row.Kind == RowKind.Submenu && row.Target == "veh_versions_gauntlet4", "a model with versions opens its picker");
        string id = category + "/" + Menu.Slug(row.Label);
        Check(menu.FindRow(id) is { Kind: RowKind.Action } stock && stock.Value!() == "STOCK",
            "a binding on the old model row still spawns the stock vehicle");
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

    private void HeldKeys()
    {
        File.Delete(StartFile);
        var menu = Open();
        menu.Starts.Set("self/noclip", "Noclip", StartState.Off);
        if (!menu.Navigate("settings_start")) throw new Exception("cannot open At Start");
        menu.Key(new(35), false);
        menu.Key(new(39), false);
        menu.Tick(.36);
        menu.Key(new(39), true);
        Check(menu.SelectedRow?.Label == "Noclip" && menu.Starts.StateOf("self/noclip") == StartState.Off,
            "T1 a repeating key does not confirm a risky start setting");

        // A button held since before the menu opened counts as repeating too.
        var shell = Member<List<Action<double>>>(menu, "_ticks").Select(t => t.Target)
            .First(t => t is ViseMenu.Pages.Shell.ShellArea)!;
        var pad = shell.GetType().GetMethod("ApplyPad", BindingFlags.Instance | BindingFlags.NonPublic)!;
        void Pad(ushort buttons) => pad.Invoke(shell, [buttons, .016]);
        menu.Key(new(menu.Settings.ToggleVk), false);
        Pad(0x0008);
        menu.Key(new(menu.Settings.ToggleVk), false);
        Pad(0x0008);
        Check(menu.Starts.StateOf("self/noclip") == StartState.Off, "T1 nor does a button held while the menu opens");
        Pad(0);
        Pad(0x0008);
        Check(menu.Starts.StateOf("self/noclip") == StartState.On, "T1 a second distinct press does");
        menu.Restore();
        File.Delete(StartFile);
    }

    private void UnfinishedSaveEntry()
    {
        foreach (var (entry, what) in new[]
        {
            ("""{"row":"ext_test/safety","label":"Safety","state":"SAVE","target":"test/safety"}""", "SAVE without last"),
            ("""{"row":"ext_test/safety","label":"Safety","state":"ON"}""", "a mod row without its item"),
            ("""{"row":"self/fireproof","label":"Fireproof","state":"ON","later":1}""", "an unknown property"),
        })
        {
            string text = $$"""{"version":1,"start_states":[{{entry}}]}""";
            File.WriteAllText(StartFile, text);
            var menu = Open();
            menu.Starts.Set("self/bulletproof", "Bulletproof", StartState.Off);
            Check(menu.Starts.Entries.Count == 0 && File.ReadAllText(StartFile) == text,
                "T5a a start file is refused for " + what);
            menu.Restore();
        }
        File.Delete(StartFile);
    }

    private void ReplacedScriptItem()
    {
        string? before = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        string local = Path.Combine(Folder, "local"), bridge = Path.Combine(local, "VISE");
        Directory.CreateDirectory(bridge);
        Environment.SetEnvironmentVariable("LOCALAPPDATA", local);
        try
        {
            string script = Path.Combine(bridge, "custom_menu.json"), command = Path.Combine(bridge, "custom_menu_cmd.json");
            void Script(string id) => File.WriteAllText(script,
                $$"""{"menus":[{"id":"test","title":"Test","items":[{"id":"{{id}}","label":"Safety","type":"toggle","value":true}]}]}""");
            Menu Started()
            {
                var menu = Armed();
                for (int i = 0; i < 20; i++) menu.Tick(.5);
                return menu;
            }
            File.Delete(StartFile);
            Script("safety");
            var chosen = Open();
            if (!chosen.Navigate("ext_test")) throw new Exception("extension page unavailable");
            chosen.Key(new(118), false);
            chosen.Key(new(118), false);
            Check(chosen.Starts.StateOf("ext_test/safety") == StartState.Off, "T1a the mod row is set OFF");
            // At Start means the item the setting was made for, also after LEAVE and when the script changed
            // between the two presses.
            if (!chosen.Navigate("settings_start")) throw new Exception("cannot open At Start");
            chosen.Key(new(35), false);
            chosen.Key(new(37), false);
            chosen.Key(new(39), false);
            Script("replacement");
            chosen.Tick(1.5);
            chosen.Key(new(39), false);
            Check(chosen.SelectedRow?.Label == "Safety" && chosen.Starts.StateOf("ext_test/safety") == StartState.Off &&
                  File.ReadAllText(StartFile).Contains("\"test/safety\""),
                "T1a At Start does not move a setting to another item: " + File.ReadAllText(StartFile));
            chosen.Restore();

            Script("replacement");
            var other = Started();
            Check(!File.Exists(command), "T1a a setting does not move to another item with the same label");
            other.Restore();
            Script("safety");
            var same = Started();
            Check(File.Exists(command) && File.ReadAllText(command).Contains("\"item_id\":\"safety\""),
                "T1a and still applies to the item it was chosen for");
            same.Restore();

            // The confirmation is for one item as well.
            File.Delete(StartFile);
            var menu = Open();
            if (!menu.Navigate("ext_test")) throw new Exception("extension page unavailable");
            menu.Key(new(118), false);
            Script("replacement");
            menu.Tick(1.5);
            menu.Key(new(118), false);
            Check(menu.Starts.StateOf("ext_test/safety") == StartState.Leave,
                "T1a a first press on one item does not confirm another");
            menu.Restore();
        }
        finally
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", before);
            File.Delete(StartFile);
        }
    }

    // Nothing a menu file holds may be dropped by the next save.
    private void ExtraFileData()
    {
        string load = In("loadouts.json");
        File.WriteAllText(load, """{"version":1,"root_extra":17,"loadouts":[{"name":"mine","entry_extra":23,"primary_weapon_hash":55,"primary_weapon_attachments":[{"item":12,"slot":5,"part_extra":33}]}]}""");
        var menu = Open();
        Press(menu, "loadouts", "Save Current Loadout");
        string after = File.ReadAllText(load);
        Check(after.Contains("root_extra") && after.Contains("entry_extra") && after.Contains("part_extra"),
            "T8 unknown loadout data survives a save");
        menu.Restore();
        File.Delete(load);

        foreach (var (name, text) in new[]
        {
            ("row_bindings.json", """{"version":2,"enabled":true,"bindings":[]}"""),
            ("row_bindings.json", """{"enabled":true,"bindings":[{"row":"self/god_mode","key":82,"modifiers":0,"when":0,"label":"God Mode","future":1}]}"""),
        })
        {
            File.WriteAllText(In(name), text);
            var next = Open();
            Press(next, "settings_key_bindings", "Enable Key Bindings");
            Check(File.ReadAllText(In(name)) == text, "T9 a newer binding file is not downgraded");
            next.Restore();
            File.Delete(In(name));
        }

        const string spot = "\"name\":\"a\",\"x\":0,\"y\":0,\"z\":0";
        foreach (var (name, text) in new[]
        {
            ("saved_locations.json", $$"""{"version":2,"locations":[]}"""),
            ("saved_locations.json", $$"""{"locations":[{{{spot}},"later":1}]}"""),
            ("bookmarks.json", $$"""{"bookmarks":[{{{spot}}},{"name":"no position"}]}"""),
        })
        {
            File.WriteAllText(In(name), text);
            var next = Open();
            var page = name == "bookmarks.json" ? "Save Current Position" : "Save Current Spot";
            Press(next, name == "bookmarks.json" ? "tp_saved" : "tp_saved_locations", page);
            Check(File.ReadAllText(In(name)) == text, "T9 an unknown or damaged entry keeps " + name + " as it is");
            next.Restore();
            File.Delete(In(name));
        }

        foreach (var text in new[]
        {
            """{"version":2,"vehicles":[],"future":1}""",
            $$"""{"version":2,"vehicles":[{{Entry("good", ",\"later\":1")}}]}""",
        })
        {
            File.WriteAllText(GarageFile, text);
            var next = Open();
            SaveCurrent(next, "another");
            Check(File.ReadAllText(GarageFile) == text, "T9 a garage with unknown data is not rewritten");
            next.Restore();
        }
        File.Delete(GarageFile);

        foreach (var (name, text, page, row) in new[]
        {
            ("modelchanger.json", """{"save_protection":false,"later":1}""", "model_changer", "Save Protection"),
            ("criminal-profile.json", """{"key":1,"value":0,"condition":0,"later":1}""", "self_criminal_profile", "Lock Profile"),
        })
        {
            File.WriteAllText(In(name), text);
            var next = Open();
            Press(next, page, row);
            Check(File.ReadAllText(In(name)) == text, "T9 " + name + " with unknown data is not rewritten");
            next.Restore();
            File.Delete(In(name));
        }

        var spots = In("saved_locations.json");
        File.WriteAllText(spots, """{"locations":[]}""");
        var open = Armed();
        const string edited = """{"locations":[{"name":"by hand","x":0,"y":0,"z":0}]}""";
        File.WriteAllText(spots, edited);
        Press(open, "tp_saved_locations", "Save Current Spot");
        Check(File.ReadAllText(spots) == edited, "T9 a file changed on disk is not overwritten by saved spots");
        open.Restore();
        File.WriteAllText(spots, """{"schema_version":1,"locations":[]}""");
        open = Armed();
        Press(open, "tp_saved_locations", "Save Current Spot");
        Check(File.ReadAllText(spots) is var kept && kept.Contains("schema_version") && kept.Contains("\"name\""), "T9 upstream's schema version is read and kept");
        open.Restore();
        File.Delete(spots);
    }

    private void StripThenRemoveAll()
    {
        var menu = Armed();
        for (uint i = 1; i <= 6; i++) _calls.Children[i] = true;
        Press(menu, "weap_customize", "Strip All");
        menu.Tick(.1);
        Press(menu, "weapon", "Remove All Weapons");
        _calls.Transactions.Clear();
        menu.Tick(.1);
        Check(_calls.Transactions.Count == 0, "T10 removing weapons drops queued removals: " +
            string.Join(",", _calls.Transactions));
        menu.Restore();
    }

    private void PendingLoadout()
    {
        File.WriteAllText(In("loadouts.json"), """{"version":1,"loadouts":[{"name":"pending","primary_weapon_hash":55,"god_mode":true}]}""");
        var menu = Armed();
        Native(IS_WEAPON_VALID, 1);
        _calls.GiveStuck = true;
        Weapons(menu).Acquire("", new ViseMenu.Pages.Weapon.LoadoutWeapon(66, "Other", 1));
        menu.Settings.GodMode = false;
        Press(menu, "loadouts", "pending");
        Check(!menu.Settings.GodMode && Toast(menu) == "Weapon request already pending",
            "T10a a loadout that cannot give its weapon applies nothing: " + Toast(menu));
        menu.Restore();
        File.Delete(In("loadouts.json"));
    }
}
