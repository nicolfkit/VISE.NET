using Vise;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Framework;

internal enum SpawnState { Unavailable, WaitingModel, WaitingTask, Complete, Failed, Refused, TimedOut, Cancelled }

internal sealed class SpawnJob : IDisposable
{
    private readonly GameCalls _calls;
    private readonly SpawnRequest _request;
    private readonly AssetLease? _model;
    private ulong _ticket;
    private double _elapsed, _next, _retry = .1;
    internal SpawnState State { get; private set; }
    internal NativeHandle Entity { get; private set; }
    internal bool Pending => State is SpawnState.WaitingModel or SpawnState.WaitingTask;

    internal SpawnJob(Menu menu, SpawnRequest request)
    {
        _calls = menu.Calls;
        _request = request;
        if (!_calls.Available)
        {
            State = SpawnState.Unavailable;
            return;
        }
        State = SpawnState.Failed;
        if (!menu.Context.CanInvokeNatives || !Entities.Finite(request.Position) || !float.IsFinite(request.Heading) ||
            request.Model == 0) return;
        ulong check = request.Kind switch
        {
            EntityKind.Ped => IS_MODEL_A_PED,
            EntityKind.Vehicle => IS_MODEL_A_VEHICLE,
            EntityKind.Object => IS_THIS_MODEL_AN_OBJECT,
            _ => 0
        };
        if (check == 0 || !menu.Context.Call(check, request.Model).Bool) return;
        _model = menu.Assets.Request(AssetKind.Model, request.Model);
        if (_model.State != LoadState.Failed) State = SpawnState.WaitingModel;
    }

    internal void Tick(double dt)
    {
        if (!Pending) return;
        _elapsed += dt;
        if (_elapsed >= 20 || _model!.State == LoadState.TimedOut)
        {
            Finish(SpawnState.TimedOut);
            return;
        }
        if (_elapsed < _next || _model.State != LoadState.Ready) return;
        if (State == SpawnState.WaitingModel)
        {
            var result = _calls.Submit(_request, out _ticket);
            if (result == TaskResult.Retry && _ticket == 0)
            {
                _retry = Math.Min(.5, _retry * 2);
                _next = _elapsed + _retry;
                return;
            }
            if (result != TaskResult.Pending || _ticket == 0)
            {
                Finish(Failure(result));
                return;
            }
            State = SpawnState.WaitingTask;
            _next = _elapsed + .15;
            return;
        }

        _next = _elapsed + .1;
        var status = _calls.Poll(_ticket, out var entity);
        if (status == TaskResult.Pending) return;
        // A terminal poll transfers ownership of the unpinned result to this job.
        _ticket = 0;
        if (status == TaskResult.Complete && Entities.Settled(entity))
        {
            Entity = entity;
            Finish(SpawnState.Complete);
        }
        else Finish(Failure(status));
    }

    private static SpawnState Failure(TaskResult result) => result switch
    {
        TaskResult.Unavailable => SpawnState.Unavailable,
        TaskResult.Refused => SpawnState.Refused,
        _ => SpawnState.Failed
    };

    private void Finish(SpawnState state)
    {
        if (_ticket != 0) _calls.Retire(_ticket);
        _ticket = 0;
        _model?.Dispose();
        State = state;
    }

    public void Dispose()
    {
        if (Pending) Finish(SpawnState.Cancelled);
    }
}

internal sealed class EntityTasks(Menu menu)
{
    private readonly List<SpawnJob> _jobs = [];
    private bool _recording;

    internal SpawnJob Spawn(SpawnRequest request)
    {
        var job = new SpawnJob(menu, request);
        if (job.Pending) _jobs.Add(job);
        return job;
    }

    internal void Tick(double dt)
    {
        for (int i = _jobs.Count - 1; i >= 0; i--)
        {
            _jobs[i].Tick(dt);
            if (!_jobs[i].Pending) _jobs.RemoveAt(i);
        }
    }

    internal void Restore()
    {
        foreach (var job in _jobs) job.Dispose();
        _jobs.Clear();
    }

    // Recording is synchronous and non-nestable. Never leave a script sequence open across ticks.
    internal bool Sequence(NativeHandle ped, params ReadOnlySpan<Func<NativeHandle, NativeResult>> steps)
    {
        if (_recording || steps.IsEmpty || !menu.Exists(ped)) return false;
        var context = menu.Context;
        var id = new NativeOut<int>(-1);
        if (!context.Call(OPEN_SEQUENCE_TASK, id).Ok || id.Value < 0) return false;
        _recording = true;
        try
        {
            bool closed;
            try
            {
                foreach (var step in steps)
                    if (!step(default).Ok) return false;
            }
            finally { closed = context.Call(CLOSE_SEQUENCE_TASK, id.Value).Ok; }
            return closed && context.Call(TASK_PERFORM_SEQUENCE, ped, id.Value).Ok;
        }
        finally
        {
            _recording = false;
            context.Call(CLEAR_SEQUENCE_TASK, new NativeOut<int>(id.Value));
        }
    }
}
