using Vise;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Framework;

internal enum AssetKind { Model, Animation, Particle }
internal enum LoadState { Loading, Ready, Failed, TimedOut, Released }

internal sealed class AssetLease(Streaming owner, AssetKind kind, ulong hash, double timeout) : IDisposable
{
    internal AssetKind Kind => kind;
    internal ulong Hash => hash;
    internal LoadState State { get; set; } = LoadState.Loading;
    internal double Remaining { get; set; } = timeout;
    public void Dispose() => owner.Release(this);
}

// The last lease releases the native resource. Deadlines are per caller, requests per asset.
internal sealed class Streaming(ViseContext context)
{
    private sealed class Entry
    {
        internal readonly List<AssetLease> Leases = [];
        internal double Poll, Refresh;
        internal bool Ready;
    }

    private readonly Dictionary<(AssetKind Kind, ulong Id), Entry> _assets = [];

    internal AssetLease Request(AssetKind kind, ulong id, double timeout = 20)
    {
        var lease = new AssetLease(this, kind, id, timeout);
        if (!context.CanInvokeNatives || !double.IsFinite(timeout) || timeout <= 0 || id == 0 ||
            (kind != AssetKind.Model && id > uint.MaxValue))
        {
            lease.State = LoadState.Failed;
            return lease;
        }
        if (!_assets.TryGetValue((kind, id), out var entry))
        {
            bool valid = kind switch
            {
                AssetKind.Model => (context.Call(IS_MODEL_VALID, id).UInt32 & 255) != 0,
                AssetKind.Animation => context.Call(DOES_ANIM_DICT_EXIST, (uint)id).Bool,
                AssetKind.Particle => true,
                _ => false
            };
            if (!valid || !Send(kind, id))
            {
                lease.State = LoadState.Failed;
                return lease;
            }
            _assets.Add((kind, id), entry = new() { Refresh = 1, Poll = .1 });
        }
        entry.Leases.Add(lease);
        if (entry.Ready) lease.State = LoadState.Ready;
        return lease;
    }

    private bool Send(AssetKind kind, ulong id) => kind switch
    {
        AssetKind.Model => context.Call(REQUEST_MODEL, id, false).Ok,
        AssetKind.Animation => context.Call(REQUEST_ANIM_DICT, (uint)id).Ok,
        _ => context.Call(REQUEST_NAMED_PTFX_ASSET, (uint)id).Ok
    };

    internal void Release(AssetLease lease)
    {
        if (!_assets.TryGetValue((lease.Kind, lease.Hash), out var entry) || !entry.Leases.Remove(lease)) return;
        lease.State = LoadState.Released;
        if (entry.Leases.Count != 0) return;
        _assets.Remove((lease.Kind, lease.Hash));
        if (!context.CanInvokeNatives) return;
        ulong release = lease.Kind switch
        {
            AssetKind.Model => SET_MODEL_AS_NO_LONGER_NEEDED,
            AssetKind.Animation => REMOVE_ANIM_DICT,
            _ => REMOVE_NAMED_PTFX_ASSET
        };
        context.Call(release, lease.Hash);
    }

    internal void Tick(double dt)
    {
        foreach (var ((kind, id), entry) in _assets)
        {
            if (entry.Ready) continue;
            for (int i = entry.Leases.Count - 1; i >= 0; --i)
            {
                var lease = entry.Leases[i];
                if ((lease.Remaining -= dt) > 0) continue;
                Release(lease);
                lease.State = LoadState.TimedOut;
            }
            entry.Refresh -= dt;
            if (entry.Leases.Count == 0 || (entry.Poll -= dt) > 0) continue;
            entry.Poll = .1;
            ulong loaded = kind switch
            {
                AssetKind.Model => HAS_MODEL_LOADED,
                AssetKind.Animation => HAS_ANIM_DICT_LOADED,
                _ => HAS_NAMED_PTFX_ASSET_LOADED
            };
            if ((context.Call(loaded, id).UInt32 & 255) != 0)
            {
                entry.Ready = true;
                foreach (var lease in entry.Leases) lease.State = LoadState.Ready;
            }
            else if (entry.Refresh <= 0)
            {
                Send(kind, id);
                entry.Refresh = 1;
            }
        }
    }

    internal void Restore()
    {
        foreach (var entry in _assets.Values)
            while (entry.Leases.Count > 0)
                Release(entry.Leases[^1]);
    }
}
