using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vise;
using ViseMenu.Data;
using ViseMenu.Framework;
using ViseMenu.Pages.Npcs;
using ViseMenu.Pages.Self;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Animations;

internal sealed class Animations : IMenuArea
{
    private const string Group = "animations";
    private const string ZcdPrefix = "self_anim_zcd_";

    private enum Phase { Idle, WaitingDict, WaitingPlayback, Playing }

    // TASK::PLAY_ENTITY_SCRIPTED_ANIM's 0x90-byte parameter block on 1.0.2.1.
    [StructLayout(LayoutKind.Explicit, Size = 0x90)]
    private struct ScriptedAnimParams
    {
        [FieldOffset(0x08)] internal uint Dict;
        [FieldOffset(0x0C)] internal uint Clip;
        [FieldOffset(0x14)] internal float Rate;
        [FieldOffset(0x18)] internal float Weight;
        [FieldOffset(0x20)] internal float BlendIn;
        [FieldOffset(0x24)] internal float BlendOut;
        [FieldOffset(0x28)] internal int Duration;
        [FieldOffset(0x38)] internal ulong Flags;
        [FieldOffset(0x40)] internal ulong SecondaryFlags;
        [FieldOffset(0x50)] internal float BlendInOverride;
        [FieldOffset(0x58)] internal Vector3 Position;
        [FieldOffset(0x68)] internal Vector3 Rotation;
    }

    private Menu _menu = null!;
    private ViseContext Context => _menu.Context;
    private AnimCatalog _catalog = null!;

    private bool _loop = true, _hold, _upper, _movable, _enter = true, _atPosition;
    private float _rate = 1;
    private string _dictInput = "", _clipInput = "", _lastPlayed = "";

    // One scripted clip being streamed or played: the player's, or the single spawned-NPC one.
    private sealed class Playback
    {
        internal Phase Phase;
        internal AssetLease? Lease;
        internal uint Dict, Clip;
        internal NativeHandle Ped;
        internal string Label = "", ClipLabel = "";
        internal double Elapsed;
    }

    // A spawned NPC page target; null means the player.
    private sealed record Npc(int Index, NativeHandle Handle);

    private static readonly ConditionalWeakTable<Menu, Animations> Instances = new();
    private readonly Playback _self = new(), _npc = new();

    public void Register(Menu menu)
    {
        _menu = menu;
        Instances.Add(menu, this);
        RegisterNpc();
        _catalog = new(menu.Context);
        menu.Dynamic("self_animations", "ANIMATION PLAYER", (page, _) => Root(page));
        menu.Dynamic("self_anim_custom", "CUSTOM STREAMED PACKS", (page, _) => Custom(page, null));
        menu.Dynamic(ZcdPrefix + "*", "CUSTOM CLIP DICT", (page, token) => Dictionary(page, token, null));
        menu.Dynamic("self_anim_favorites", "FAVORITE ANIMATIONS", (page, _) => Favorites(page, null));
        menu.Dynamic("self_anim_all", $"ALL ANIMATIONS ({Catalogs.CuratedAnimPresets.Count})", (page, _) => Presets(page, null, null));
        foreach (var category in Catalogs.CuratedAnimCategories)
            menu.Dynamic(category.Id, category.Subtitle, (page, _) => Presets(page, category.Id, null));
    }

    private void RegisterNpc()
    {
        const string prefix = "npc_spawned_anim_";
        Npc? At(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int index) &&
            NpcSpawner.Of(_menu)?.At(index) is { } npc ? new(index, npc.Handle) : null;
        void Route(string name, string title, Action<Page, Npc, string> build) =>
            _menu.Dynamic(prefix + name + "*", title, (page, suffix) =>
            {
                int split = suffix.IndexOf('_');
                if (At(split < 0 ? suffix : suffix[..split]) is { } npc) build(page, npc, split < 0 ? "" : suffix[(split + 1)..]);
                else page.Status(() => "That NPC is gone (Press Back)");
            });
        Route("", "NPC ANIMATIONS", (page, npc, _) => NpcRoot(page, npc));
        Route("custom_", "CUSTOM STREAMED PACKS", (page, npc, _) => Custom(page, npc));
        Route("favorites_", "FAVORITE ANIMATIONS", (page, npc, _) => Favorites(page, npc));
        Route("all_", "ALL ANIMATIONS", (page, npc, _) => Presets(page, null, npc));
        Route("cat_", "NPC ANIMATIONS", (page, npc, id) => Presets(page, id, npc));
        Route("zcd_", "CUSTOM CLIP DICT", (page, npc, token) => Dictionary(page, token, npc));
    }

    private void NpcRoot(Page page, Npc npc)
    {
        _catalog.Refresh();
        StopRow(page, npc);
        page.Submenu("Custom Streamed Packs", "Play streamed clips on this NPC.", $"npc_spawned_anim_custom_{npc.Index}");
        page.Submenu("Favorite Animations", "Quick-play your starred animations on this NPC.",
            $"npc_spawned_anim_favorites_{npc.Index}");
        page.Submenu("Search All Curated Presets (Press /)", "Browse or search the curated animations.",
            $"npc_spawned_anim_all_{npc.Index}");
        page.Section("CATEGORIES");
        foreach (var category in Catalogs.CuratedAnimCategories)
            page.Submenu(category.Label, category.Description, $"npc_spawned_anim_cat_{npc.Index}_{category.Id}");
        FlagRows(page);
    }

    private void Root(Page page)
    {
        _catalog.Refresh();
        StopRow(page, null);
        page.Link("Custom Streamed Packs",
            "Play .zcd clips streamed by vise-vfs and inspect registered .mrf AnimGraphs and .zfd FrameFilters.",
            "self_anim_custom", () => _catalog.Dictionaries switch { 0 => "None", 1 => "1 dict", var n => n + " dicts" });
        page.Link("Favorite Animations", "Quick-play your starred animations. Press Right / F7 / X on any preset to favorite or unfavorite.",
            "self_anim_favorites", () => _menu.Favorites.Items(Group).Count.ToString());
        page.Link("Search All Curated Presets (Press /)",
            "Browse or live-search all 48 curated 1.0.2.1 ped animations (dance, sit, smoke, lean, phone, gym, combat).",
            "self_anim_all", () => Catalogs.CuratedAnimPresets.Count.ToString());
        page.Section("CATEGORIES");
        foreach (var category in Catalogs.CuratedAnimCategories)
        {
            string count = Catalogs.CuratedAnimPresets.Count(p => p.CategoryId == category.Id).ToString();
            page.Link(category.Label, category.Description, category.Id, () => count);
        }
        FlagRows(page);
        page.Section("CUSTOM ANIM DICT & CLIP (1.0.2.1 JOAAT32)");
        page.Text("Set Anim Dict (Name or 0xHEX)",
            "Streams via STREAMING::REQUEST_ANIM_DICT(joaat32). Verified with DOES_ANIM_DICT_EXIST before requesting.",
            () => _dictInput, v => SetInput(v, "dict", ref _dictInput, "Anim Dict"));
        page.Text("Set Anim Clip (Name or 0xHEX)",
            "Clip name or 0xHEX hash passed in ScriptedAnimParams+0x0C to TASK::PLAY_ENTITY_SCRIPTED_ANIM.",
            () => _clipInput, v => SetInput(v, "clip", ref _clipInput, "Anim Clip"));
        page.Live("Play Custom Dict + Clip",
            "Async-loads the configured anim dict via REQUEST_ANIM_DICT and plays via TASK::PLAY_ENTITY_SCRIPTED_ANIM (0xB818030E885E113A).",
            () => _lastPlayed.Length == 0 ? "PLAY" : "READY", () => Play(_dictInput, _clipInput));
    }

    private void FlagRows(Page page)
    {
        page.Section("PLAYBACK FLAGS & OPTIONS");
        page.Toggle("Loop Animation", "Sets eAnimFlags bit 0 (AF_LOOPING) for scripted dict+clip animations.",
            () => _loop, v => _loop = v);
        page.Toggle("Hold Last Frame", "Sets eAnimFlags bit 1 (AF_HOLD_LAST_FRAME) when a scripted clip finishes.",
            () => _hold, v => _hold = v);
        page.Toggle("Upper Body Only", "Sets eAnimFlags bit 4 (AF_UPPERBODY) so legs remain free during scripted clips.",
            () => _upper, v => _upper = v);
        page.Toggle("Movable / Secondary Slot", "Sets eAnimFlags bit 5 (AF_SECONDARY) so you can move while playing scripted clips.",
            () => _movable, v => _movable = v);
        page.Slider("Playback Speed", "Scripted animation playback rate multiplier (0.25x to 2.50x).",
            () => _rate, v => _rate = v, .25f, 2.5f, .25f, "0.00x");
        page.Toggle("Curated Play Mode: At Position",
            "Off = TASK_START_SCENARIO_IN_PLACE_HASH (default); On = TASK_START_SCENARIO_AT_POSITION at current coords.",
            () => _atPosition, v => _atPosition = v);
        page.Toggle("Play Enter Transition", "Plays entry transition animation when starting curated scenarios in place.",
            () => _enter, v => _enter = v);
    }

    internal static bool TryHash(string raw, out uint hash)
    {
        string text = raw.Trim();
        hash = 0;
        if (text.Length == 0) return false;
        if (text.Length >= 3 && text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return uint.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out hash) && hash != 0;
        hash = ViseContext.Joaat(text);
        return hash != 0;
    }

    private void SetInput(string value, string kind, ref string target, string name)
    {
        if (!TryHash(value, out uint hash)) _menu.Toast($"Invalid anim {kind} input");
        else
        {
            target = value;
            _menu.Toast($"{name} set: {value} (0x{hash:X8})");
        }
    }

    private bool Alive(Npc npc, out NativeHandle ped)
    {
        ped = NpcSpawner.Of(_menu)?.Live(npc.Index, npc.Handle)?.Handle ?? default;
        return ped.IsValid;
    }

    private void StopRow(Page page, Npc? npc) => page.Action("Stop Animation / Clear Tasks",
        "Stops active scripted animation (STOP_ANIM_TASK + STOP_ANIM_PLAYBACK), unloads anim dict, and clears ped tasks.", () =>
        {
            if (npc == null) Stop(_self, _menu.Player());
            else if (Alive(npc, out var ped)) Stop(_npc.Ped == ped ? _npc : null, ped);
            else return;
            _menu.Toast(npc == null ? "Stopped animation" : "Stopped NPC animation");
        }, badge: "STOP");

    private void Stop(Playback? slot, NativeHandle ped)
    {
        var playing = slot != null && _menu.Exists(slot.Ped) ? slot.Ped : ped;
        if (playing.IsValid)
        {
            if (slot is { Phase: Phase.Playing or Phase.WaitingPlayback })
            {
                Context.Call(STOP_ANIM_TASK, playing, slot.Dict, slot.Clip, -4f);
                Context.Call(STOP_ENTITY_ANIM, playing, slot.Dict, slot.Clip, -4f);
            }
            Context.Call(STOP_ANIM_PLAYBACK, playing, 0ul, false);
            Context.Call(STOP_ANIM_PLAYBACK, playing, 0ul, true);
            Context.Call(CLEAR_PED_TASKS_IMMEDIATELY, playing, false, false);
        }
        if (slot != null) End(slot);
    }

    private static void End(Playback slot)
    {
        slot.Lease?.Dispose();
        slot.Lease = null;
        slot.Phase = Phase.Idle;
        slot.Elapsed = 0;
        slot.Ped = default;
    }

    // Called before a spawned NPC is deleted, or when it disappears.
    internal static void Forget(Menu menu, NativeHandle ped, bool stop)
    {
        if (!Instances.TryGetValue(menu, out var player) || player._npc.Ped != ped) return;
        if (stop && menu.Exists(ped)) player.Stop(player._npc, ped);
        else End(player._npc);
    }

    private void Play(string dictInput, string clipInput, Npc? npc = null)
    {
        if (!TryHash(dictInput, out uint dict))
        {
            _menu.Toast("Invalid anim dict (enter name or 0xHEX hash)");
            return;
        }
        if (!TryHash(clipInput, out uint clip))
        {
            _menu.Toast("Invalid anim clip (enter name or 0xHEX hash)");
            return;
        }
        NativeHandle ped;
        if (npc == null)
        {
            (_dictInput, _clipInput) = (dictInput, clipInput);
            ped = _menu.Player();
            if (!ped.IsValid)
            {
                _menu.Toast("No active player ped");
                return;
            }
        }
        else if (!Alive(npc, out ped)) return;
        var slot = npc == null ? _self : _npc;
        // Take the new lease first, so that replaying the same dictionary does not unload it.
        var lease = _menu.Assets.Request(AssetKind.Animation, dict, 5);
        if (lease.State == LoadState.Failed)
        {
            _menu.Toast($"Anim dict not found in 1.0.2.1: 0x{dict:X8}");
            return;
        }
        if (slot.Phase is Phase.Playing or Phase.WaitingPlayback) Stop(slot, ped);
        else End(slot);
        (slot.Lease, slot.Dict, slot.Clip, slot.Ped, slot.Label, slot.ClipLabel) =
            (lease, dict, clip, ped, dictInput, clipInput);
        slot.Phase = Phase.WaitingDict;
        _menu.Toast($"Streaming anim dict 0x{dict:X8}...");
    }

    private unsafe bool Launch(Playback slot, NativeHandle ped)
    {
        var block = (ScriptedAnimParams*)NativeMemory.AlignedAlloc((nuint)sizeof(ScriptedAnimParams), 16);
        try
        {
            *block = default;
            block->Dict = slot.Dict;
            block->Clip = slot.Clip;
            block->Rate = Math.Clamp(_rate, .25f, 2.5f);
            block->Weight = 1;
            block->BlendIn = block->BlendOut = .25f;
            block->Duration = -1;
            block->Flags = (_loop ? 1ul : 0) | (_hold ? 2ul : 0) | (_upper ? 16ul | 1ul << 21 : 0) | (_movable ? 32ul : 0);
            block->SecondaryFlags = _movable ? 1ul : 0;
            block->BlendInOverride = -1;
            if (_atPosition)
            {
                block->Position = Context.Coords(ped);
                block->Rotation = Context.Call(GET_ENTITY_ROTATION, ped, 2).Vector;
            }
            return Context.Call(PLAY_ENTITY_SCRIPTED_ANIM, ped, (ulong)block).Ok;
        }
        finally { NativeMemory.AlignedFree(block); }
    }

    public void Tick(double seconds)
    {
        Advance(_self, false, seconds);
        Advance(_npc, true, seconds);
    }

    private void Advance(Playback slot, bool npc, double seconds)
    {
        if (slot.Phase is not (Phase.WaitingDict or Phase.WaitingPlayback)) return;
        var ped = slot.Ped;
        if (npc ? !_menu.Exists(ped) : _menu.Player() != ped)
        {
            End(slot);
            _menu.Toast(npc ? "NPC animation canceled: target no longer exists"
                : "Animation canceled because the player ped changed");
            return;
        }
        if (slot.Phase == Phase.WaitingDict)
        {
            if (slot.Lease!.State == LoadState.Ready)
            {
                if (Launch(slot, ped))
                {
                    slot.Phase = Phase.WaitingPlayback;
                    slot.Elapsed = 0;
                }
                else
                {
                    Stop(slot, ped);
                    _menu.Toast($"Anim did not start: {slot.ClipLabel} (0x{slot.Dict:X8})");
                }
            }
            else if (slot.Lease.State != LoadState.Loading)
            {
                End(slot);
                _menu.Toast($"Timed out loading anim dict 0x{slot.Dict:X8}");
            }
        }
        else if (Context.Call(IS_ENTITY_PLAYING_ANIM, ped, slot.Dict, slot.Clip, 1).Bool)
        {
            slot.Phase = Phase.Playing;
            if (!npc) _lastPlayed = $"{slot.Label} / {slot.ClipLabel}";
            _menu.Toast($"Playing {(npc ? "NPC " : "")}anim: {slot.ClipLabel} (0x{slot.Dict:X8})");
        }
        else if ((slot.Elapsed += seconds) >= 2)
        {
            Stop(slot, ped);
            _menu.Toast($"Anim did not start: {slot.ClipLabel} (0x{slot.Dict:X8})");
        }
    }

    private void PlayPreset(CuratedAnimPreset preset, Npc? npc)
    {
        if (npc == null) _menu.WithPlayer(ped => Scenario(ped, preset, false));
        else if (Alive(npc, out var target))
        {
            if (_npc.Ped == target) End(_npc);
            Scenario(target, preset, true);
        }
    }

    private void Scenario(NativeHandle ped, CuratedAnimPreset preset, bool npc)
    {
        Context.Call(CLEAR_PED_TASKS_IMMEDIATELY, ped, false, false);
        float heading = _menu.Entities.Heading(ped);
        if (_atPosition)
            Context.Call(TASK_START_SCENARIO_AT_POSITION, ped, preset.ScenarioHash, Context.Coords(ped), heading, -1,
                false, true, 0u, -1f, false);
        else
            Context.Call(TASK_START_SCENARIO_IN_PLACE_HASH, ped, preset.ScenarioHash, -1, _enter, 0u, heading, false);
        if (!npc) _lastPlayed = preset.DisplayName;
        _menu.Toast((npc ? "NPC Anim: " : "Anim: ") + preset.DisplayName);
    }

    private void PresetRow(Page page, CuratedAnimPreset preset, Npc? npc) => page.Action(preset.DisplayName,
        $"Enter: Play | Right/F7/X: Toggle Favorite | Key: {preset.RawKey} (0x{preset.ScenarioHash:X8})",
        () => PlayPreset(preset, npc), badge: preset.Tag, secondary: () =>
        {
            var key = new Favorite(Group, preset.Id);
            if (!_menu.Favorites.Toggle(key)) _menu.Toast("Could not save favorites");
            else _menu.Toast((_menu.Favorites.Contains(key) ? "Favorited: " : "Unfavorited: ") + preset.DisplayName);
        }, favorite: new(Group, preset.Id), aliases: $"{preset.RawKey} {preset.Tag}");

    private void Presets(Page page, string? category, Npc? npc)
    {
        StopRow(page, npc);
        foreach (var preset in Catalogs.CuratedAnimPresets)
            if (category == null || preset.CategoryId == category)
                PresetRow(page, preset, npc);
    }

    private void Favorites(Page page, Npc? npc)
    {
        StopRow(page, npc);
        var presets = Catalogs.CuratedAnimPresets.Where(p => _menu.Favorites.Contains(new(Group, p.Id))).ToArray();
        if (presets.Length == 0)
            page.Action("No favorites yet (Browse presets & press Right/F7/X)",
                "Star any preset in Curated Presets or Categories to pin it here.", () => { }, badge: "EMPTY");
        foreach (var preset in presets) PresetRow(page, preset, npc);
    }

    private void PackControls(Page page)
    {
        page.Action("Refresh Streamed Packs",
            "Re-reads the vise-vfs catalog now. New .zcd, .mrf, and .zfd files show up without restarting.", () =>
            {
                if (!_catalog.Refresh(force: true))
                {
                    _menu.Toast("Streamed pack refresh failed (vise-vfs is not loaded)");
                    return;
                }
                int count = _catalog.Dictionaries;
                _menu.Toast($"Streamed packs refreshed: {count} {(count == 1 ? "clip dictionary" : "clip dictionaries")}");
            }, badge: "RELOAD");
        page.Toggle("Loop Animation", "Sets eAnimFlags bit 0 (AF_LOOPING) for streamed clip playback.", () => _loop, v => _loop = v);
        page.Toggle("Upper Body Only", "Sets eAnimFlags bit 4 (AF_UPPERBODY) so legs stay free during streamed clips.",
            () => _upper, v => _upper = v);
        page.Slider("Playback Speed", "Streamed clip playback rate (0.25x to 2.50x).", () => _rate, v => _rate = v,
            .25f, 2.5f, .25f, "0.00x");
    }

    private static string Named(string name, uint hash) => name.Length == 0 ? $"0x{hash:X8}" : name;

    private void Custom(Page page, Npc? npc)
    {
        _catalog.Refresh();
        StopRow(page, npc);
        PackControls(page);
        var assets = _catalog.Assets;
        if (assets.Count == 0)
        {
            page.Action("Drop .zcd / .mrf files into mods/stream/addon/",
                "vise-vfs publishes streamed clip dictionaries, MoVE AnimGraphs, and frame filters on the host event bus.",
                () => { }, badge: "INFO");
            return;
        }
        if (_catalog.Dictionaries > 0)
        {
            page.Section("CLIP DICTIONARIES (.zcd)");
            foreach (var asset in assets.Where(a => a.Kind == "clip_dict"))
            {
                string label = Named(asset.Name, asset.Hash), count = asset.Clips.Count.ToString();
                if (asset.Clips.Count == 0)
                    page.Action(label, $"No parsed clips. Dict hash 0x{asset.Hash:X8} strIdx {asset.StreamIndex}",
                        () => { }, badge: $"0x{asset.Hash:X8}");
                else
                    page.Link(label, $"{count} clip(s). Dict hash 0x{asset.Hash:X8}", (npc == null ? ZcdPrefix : $"npc_spawned_anim_zcd_{npc.Index}_") + asset.Hash.ToString("X8"), () => count);
            }
        }
        foreach (var (kind, title) in new[] { ("network_def", "MOVE ANIMGRAPHS (.mrf)"), ("frame_filter", "FRAME FILTERS (.zfd)") })
        {
            if (!assets.Any(a => a.Kind == kind)) continue;
            page.Section(title);
            foreach (var asset in assets.Where(a => a.Kind == kind))
                page.Action(Named(asset.Name, asset.Hash),
                    $"hash 0x{asset.Hash:X8}  strIdx {asset.StreamIndex}{(asset.Path.Length == 0 ? "" : "  " + asset.Path)}",
                    () => { }, badge: asset.Addon ? "ADDON" : "OVERRIDE");
        }
    }

    private void Dictionary(Page page, string token, Npc? npc)
    {
        _catalog.Refresh();
        StopRow(page, npc);
        PackControls(page);
        uint hash = token.Length == 8 && uint.TryParse(token, NumberStyles.AllowHexSpecifier,
            CultureInfo.InvariantCulture, out uint parsed) ? parsed : 0;
        var found = _catalog.Assets.FirstOrDefault(a => a.Kind == "clip_dict" && a.Hash == hash);
        if (found == null)
        {
            page.Action("Clip dictionary is no longer registered", "The streamed pack disappeared from the vise-vfs catalog.",
                () => { }, badge: "MISSING");
            return;
        }
        string dict = Named(found.Name, found.Hash);
        if (found.Clips.Count == 0)
            page.Action(dict, $"No parsed clips. Dict hash 0x{found.Hash:X8}", () => { }, badge: $"0x{found.Hash:X8}");
        foreach (var clip in found.Clips)
        {
            string key = Named(clip.Name, clip.Hash);
            page.Action(key, $"Play on {(npc == null ? "the player ped" : "this NPC")}. Clip hash 0x{clip.Hash:X8}  duration {clip.Duration.ToString("0.00", CultureInfo.InvariantCulture)}s",
                () => Play(dict, key, npc), badge: "PLAY");
        }
    }

    public void Restore()
    {
        Instances.Remove(_menu);
        if (!Context.CanInvokeNatives)
        {
            End(_self);
            End(_npc);
            return;
        }
        if (_self.Phase != Phase.Idle) Stop(_self, _menu.Player());
        if (_npc.Phase != Phase.Idle) Stop(_npc, _npc.Ped);
    }
}
