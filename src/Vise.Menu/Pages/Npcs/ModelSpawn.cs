using Vise;
using ViseMenu.Framework;

namespace ViseMenu.Pages.Npcs;

// One pending spawn. Upstream order: load the model first, then take the position and submit.
internal sealed class ModelSpawn(Menu menu)
{
    private const double LoadSeconds = 12;
    private AssetLease? _lease;
    private SpawnJob? _job;
    private Func<SpawnRequest?>? _request;
    private Action<NativeHandle>? _done;
    private Action<SpawnState>? _failed;
    private double _waited;

    internal bool Busy => _lease != null || _job != null;

    internal void Start(ulong model, Func<SpawnRequest?> request, Action<NativeHandle> done, Action<SpawnState> failed)
    {
        Cancel();
        _lease = menu.Assets.Request(AssetKind.Model, model, LoadSeconds);
        (_request, _done, _failed, _waited) = (request, done, failed, 0);
        if (_lease.State == LoadState.Failed) Fail(SpawnState.Failed);
    }

    internal void Tick(double seconds)
    {
        if (_lease != null)
        {
            _waited += seconds;
            if (_lease.State is LoadState.TimedOut or LoadState.Failed || _waited >= LoadSeconds)
                Fail(_lease.State == LoadState.Failed ? SpawnState.Failed : SpawnState.TimedOut);
            // A null request (no player yet) waits until the load time is up.
            else if (_lease.State == LoadState.Ready && _request!() is { } request)
            {
                _job = menu.Tasks.Spawn(request);
                _lease.Dispose();
                _lease = null;
            }
        }
        if (_job is { Pending: false } job)
        {
            _job = null;
            if (job.State == SpawnState.Complete) _done!(job.Entity);
            else _failed!(job.State);
        }
    }

    private void Fail(SpawnState state)
    {
        var failed = _failed!;
        Cancel();
        failed(state);
    }

    internal void Cancel()
    {
        _lease?.Dispose();
        _lease = null;
        if (_job is { } job)
        {
            job.Dispose();
            // Finished but never handed over: nothing else owns the entity.
            if (job.State == SpawnState.Complete && menu.Context.CanInvokeNatives) menu.Delete(job.Entity);
        }
        _job = null;
    }

    internal static string Failure(Menu menu, string what, string label, SpawnState state) => state switch
    {
        SpawnState.Refused => $"Engine refused {what} spawn: {label}",
        SpawnState.TimedOut => $"{what} spawn timed out: {label}",
        SpawnState.Unavailable => $"{what} spawner unavailable ({(menu.Calls.LastError is { Length: > 0 } e ? e : "game calls")})",
        _ => $"{what} spawn failed: {label}"
    };
}
