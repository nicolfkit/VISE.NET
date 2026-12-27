using System.Text;
using Vise.Interop;

namespace Vise;

/// <summary>
/// Services owned by one mod. Call from mod callbacks or their tick continuations.
/// Logging and event emission are also available from background threads.
/// </summary>
public sealed unsafe partial class ViseContext
{
    // Neither callback access nor script access may flow through Task.Run.
    [ThreadStatic] private static ViseContext? s_callbackContext;
    [ThreadStatic] private static ViseContext? s_scriptContext;

    private HostApiV1* _host;
    private readonly TickContext _ticks;
    private readonly object _lifetime = new();
    private readonly string _name;
    private int _failures;
    private bool _disabled;
    private bool _closed;

    internal ViseContext(HostApiV1* host, string name, string configDirectory, IModInput input)
    {
        _host = host;
        ConfigDirectory = configDirectory;
        _input = input;
        _name = name;
        _ticks = new TickContext(Fault, WarnClosed);
    }

    public void Log(string message, LogLevel level = LogLevel.Info)
    {
        lock (_lifetime)
        {
            if (!_closed)
                WriteLog(_host, level, $"[{_name}] {message}");
        }
    }

    internal static void WriteLog(HostApiV1* host, LogLevel level, string message)
    {
        if (host == null || host->Log == null)
        {
            Console.Error.WriteLine(message);
            return;
        }

        byte[] bytes = Encoding.UTF8.GetBytes(message);
        fixed (byte* data = bytes)
            host->Log(host->Ctx, level, new StrView(data, bytes.Length));
    }

    // Even formatting a mod-defined exception may execute code that throws.
    internal static void Report(HostApiV1* host, string operation, Exception ex)
    {
        try { WriteLog(host, LogLevel.Error, $"{operation}: {ex}"); }
        catch
        {
            try { WriteLog(host, LogLevel.Error, operation); }
            catch { /* Last line of defense at the ABI boundary. */ }
        }
    }

    public bool HasCapability(string name)
    {
        return s_callbackContext == this && QueryCapability(Encoding.UTF8.GetBytes(name));
    }

    private bool QueryCapability(ReadOnlySpan<byte> name) => !_closed && QueryCapability(_host, name);

    internal static bool QueryCapability(HostApiV1* host, ReadOnlySpan<byte> name)
    {
        if (host->QueryCapability == null)
            return false;

        int present = 0;
        fixed (byte* data = name)
            return host->QueryCapability(host->Ctx, new StrView(data, name.Length), &present)
                == Status.Ok && present != 0;
    }

    public TargetImageInfo? GetTargetImage()
    {
        if (s_callbackContext != this || _closed || _host->TargetImage == null)
            return null;

        TargetImageInfoV1 info = new() { Size = (uint)sizeof(TargetImageInfoV1) };
        if (_host->TargetImage(_host->Ctx, &info) != Status.Ok)
            return null;
        return new(info.CoffTimestamp, info.BaseAddress, info.ImageSize, info.Build.ToString());
    }

    public Status ResolveNativeName(string name, out ulong hash)
    {
        hash = 0;
        if (s_callbackContext != this || !QueryCapability("natives"u8) || _host->ResolveNativeName == null)
            return Status.Unavailable;

        byte[] bytes = Encoding.UTF8.GetBytes(name);
        fixed (byte* data = bytes)
        fixed (ulong* result = &hash)
            return _host->ResolveNativeName(_host->Ctx, new StrView(data, bytes.Length), result);
    }

    /// <summary>
    /// Invoke on the script thread using raw 64-bit slots. Supply space for four
    /// return slots. Only the first returnCount slots are valid on success.
    /// </summary>
    public Status InvokeNative(ulong hash, ReadOnlySpan<ulong> args, Span<ulong> returns, out int returnCount)
    {
        returnCount = 0;
        if (!CanInvokeNatives || !QueryCapability("natives"u8) || _host->InvokeNative == null)
            return Status.Unavailable;
        if (hash == 0 || args.Length > NativeCtxV1.MaxArgs || returns.Length < NativeCtxV1.MaxReturns)
            return Status.InvalidArg;

        NativeCtxV1 call = new() { Size = (uint)sizeof(NativeCtxV1), ArgCount = (uint)args.Length };
        args.CopyTo(new Span<ulong>(call.Args, NativeCtxV1.MaxArgs));
        Status status = _host->InvokeNative(_host->Ctx, hash, &call);
        if (status != Status.Ok)
            return status;
        if (call.ReturnCount > NativeCtxV1.MaxReturns)
            return Status.Internal;

        returnCount = (int)call.ReturnCount;
        new ReadOnlySpan<ulong>(call.Returns, returnCount).CopyTo(returns);
        return Status.Ok;
    }

    // The host pauses dispatch during load and shutdown. Events may nest inside
    // other callbacks, including callbacks owned by a different managed mod.
    private readonly ref struct CallbackScope
    {
        private readonly SynchronizationContext? _previous = SynchronizationContext.Current;
        private readonly ViseContext? _previousCallback = s_callbackContext;
        private readonly ViseContext? _previousScript = s_scriptContext;

        internal CallbackScope(ViseContext owner, bool script)
        {
            SynchronizationContext.SetSynchronizationContext(owner._ticks);
            s_callbackContext = owner;
            s_scriptContext = script ? owner : null;
        }

        public void Dispose()
        {
            s_scriptContext = _previousScript;
            s_callbackContext = _previousCallback;
            SynchronizationContext.SetSynchronizationContext(_previous);
        }
    }

    internal void Load(ViseMod mod, Action configure)
    {
        mod.Context = this;
        using var scope = new CallbackScope(this, script: false);
        configure();
        mod.OnLoad();
    }

    internal void Tick(ViseMod mod, double dtSeconds)
    {
        if (_disabled)
            return;

        try
        {
            using var scope = new CallbackScope(this, script: true);
            _ticks.Pump();
            if (!_disabled)
                mod.OnTick(dtSeconds);
        }
        catch (Exception ex) { Fault(ex); }
    }

    /// <summary>True in script callbacks, including cleanup during tick-driven disable or reload.</summary>
    public bool CanInvokeNatives => s_scriptContext == this && !_closed && (!_disabled || _restoring);
    private bool _restoring;
    internal void BeginFrame() => Frame = [];
    internal bool Disabled => _disabled;

    internal void RunCallback(Action callback)
    {
        if (_disabled)
            return;
        try
        {
            using var scope = new CallbackScope(this, script: true);
            callback();
        }
        catch (Exception ex) { Fault(ex); }
    }

    private void Fault(Exception ex)
    {
        Report(_host, $"[{_name}] callback failed", ex);
        if (++_failures == 3)
        {
            StopCallbacks();
            RemoveRegistrations();
            Log("Disabled after three callback failures.", LogLevel.Error);
        }
    }

    private void StopCallbacks()
    {
        lock (_lifetime)
        {
            _disabled = true;
            _ticks.Close();
        }
    }

    private void RemoveRegistrations()
    {
        lock (_lifetime)
        {
            _input?.Release(this);
            _input = null;
            Frame = [];
            _keys.Clear();
            foreach (var subscription in _subscriptions.ToArray())
                subscription.Dispose();
        }
    }

    private void WarnClosed()
    {
        try
        {
            lock (_lifetime)
            {
                WriteLog(_closed ? null : _host, LogLevel.Warn,
                    $"[{_name}] Tick processing has stopped. Pending continuations will be dropped. OnUnload must complete synchronously.");
            }
        }
        catch (Exception ex) { Report(null, "Tick shutdown warning failed", ex); }
    }

    // Quarantine skips the ordinary shutdown callback. Never touch the old
    // table, even for logging or unregistering from a mod's OnUnload.
    internal void Detach()
    {
        lock (_lifetime)
        {
            _closed = _disabled = true;
            _host = null;
        }
    }

    internal void Close(ViseMod? mod, bool onTick)
    {
        StopCallbacks();
        try
        {
            _restoring = onTick && !_closed;
            using var scope = new CallbackScope(this, script: _restoring);
            mod?.OnUnload();
        }
        catch (Exception ex) { Report(_host, $"[{_name}] unloading failed", ex); }
        finally
        {
            _restoring = false;
            RemoveRegistrations();
            lock (_lifetime)
                _closed = true;
        }
    }
}
