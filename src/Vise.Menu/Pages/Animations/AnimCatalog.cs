using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Vise;

namespace ViseMenu.Pages.Animations;

internal sealed record AnimClip(string Name, uint Hash, float Duration);
internal sealed record AnimAsset(string Kind, string Name, uint Hash, uint StreamIndex, bool Addon, string Path,
    IReadOnlyList<AnimClip> Clips);

// The streamed packs that vise-vfs.asi publishes (export vise_vfs_get_anim_catalog_v1). Empty without it.
internal sealed unsafe class AnimCatalog(ViseContext context)
{
    private const int MaxBytes = 1024 * 1024, MaxAssets = 512, MaxClips = 512;

    [StructLayout(LayoutKind.Sequential)]
    private struct Api
    {
        internal uint Size;
        internal ushort Major, Minor;
        internal delegate* unmanaged<ulong> Generation;
        internal delegate* unmanaged<byte*, nuint, nuint> CopySnapshotJson;
    }

    private ulong? _generation;

    internal IReadOnlyList<AnimAsset> Assets { get; private set; } = [];
    internal int Dictionaries => Assets.Count(a => a.Kind == "clip_dict");

    // `force` copies the snapshot again even when the VFS generation is unchanged.
    internal bool Refresh(bool force = false)
    {
        if (!OperatingSystem.IsWindows()) return false;
        nint module = GetModuleHandleW("vise-vfs.asi");
        if (module == 0 || !NativeLibrary.TryGetExport(module, "vise_vfs_get_anim_catalog_v1", out nint export))
            return false;
        var api = ((delegate* unmanaged<Api*>)export)();
        if (api == null || api->Size < sizeof(Api) || api->Major != 1 || api->Generation == null ||
            api->CopySnapshotJson == null)
            return false;
        ulong generation = api->Generation();
        if (!force && generation == _generation) return true;
        nuint needed = api->CopySnapshotJson(null, 0);
        if (needed == 0 || needed > MaxBytes) return false;
        var buffer = new byte[(int)needed + 1];
        nuint copied;
        fixed (byte* data = buffer) copied = api->CopySnapshotJson(data, (nuint)buffer.Length);
        if (copied > needed) return false;
        int length = Array.IndexOf(buffer, (byte)0, 0, buffer.Length);
        if (!Apply(Encoding.UTF8.GetString(buffer, 0, length < 0 ? (int)copied : length))) return false;
        _generation = generation;
        return true;
    }

    internal bool Apply(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new() { MaxDepth = 8 });
            var assets = new Dictionary<(string, uint, string), AnimAsset>();
            foreach (var item in document.RootElement.EnumerateArray())
            {
                string Text(JsonElement e, string key) => e.TryGetProperty(key, out var v) ? v.GetString() ?? "" : "";
                uint Number(JsonElement e, string key) => e.TryGetProperty(key, out var v) ? v.GetUInt32() : 0;
                var clips = new List<AnimClip>();
                if (item.TryGetProperty("clips", out var list))
                    foreach (var clip in list.EnumerateArray().Take(MaxClips))
                        clips.Add(new(Text(clip, "name"), Number(clip, "hash32"),
                            clip.TryGetProperty("duration", out var d) && d.GetSingle() is >= 0 and var s &&
                            float.IsFinite(s) ? s : 0));
                var asset = new AnimAsset(item.GetProperty("kind").GetString() ?? "", item.GetProperty("name").GetString() ?? "",
                    item.GetProperty("hash32").GetUInt32(), Number(item, "str_index"),
                    item.TryGetProperty("addon", out var addon) && addon.GetBoolean(), Text(item, "path"), clips);
                assets[(asset.Kind, asset.Hash, asset.Name)] = asset;
            }
            Assets = assets.Values.OrderBy(a => a.Kind, StringComparer.Ordinal)
                .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.Hash).Take(MaxAssets).ToArray();
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        {
            context.Log("Cannot read the streamed animation catalog. " + ex.Message, LogLevel.Warn);
            return false;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint GetModuleHandleW(string name);
}
