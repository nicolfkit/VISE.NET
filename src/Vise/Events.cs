using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Vise.Interop;

namespace Vise;

public sealed unsafe partial class ViseContext
{
    // One session per plugin. Use at most half of VISE's 64 shared slots.
    // The last slot is available for "*" and any overflow names.
    private const int ExactSlotLimit = 31;
    private static readonly object EventLock = new();
    private static readonly Dictionary<string, Registration> ByName = new(StringComparer.Ordinal);
    private static readonly Dictionary<nint, Registration> ByToken = new();
    private static nint s_nextToken;
    private readonly HashSet<Subscription> _subscriptions = [];

    private sealed class Registration(string filter)
    {
        internal readonly string Filter = filter;
        internal readonly nint Token = ++s_nextToken;
        internal readonly List<Subscription> Listeners = [];
        internal Handle Handle;
    }

    private sealed class Subscription(ViseContext owner, Registration registration,
        string name, Action<string, string> callback) : IDisposable
    {
        internal string Name => name;
        private volatile bool _disposed;

        internal void Deliver(string topic, string json)
        {
            if (_disposed || owner._disabled || (name != "*" && name != topic))
                return;

            try
            {
                using var scope = new CallbackScope(owner, script: true);
                callback(topic, json);
            }
            catch (Exception ex) { owner.Fault(ex); }
        }

        public void Dispose()
        {
            // Always take the mod lifetime lock before the shared registry lock.
            lock (owner._lifetime)
            lock (EventLock)
            {
                if (!owner._subscriptions.Remove(this))
                    return;

                _disposed = true;
                registration.Listeners.Remove(this);
                if (registration.Listeners.Count != 0)
                    return;

                ByName.Remove(registration.Filter);
                ByToken.Remove(registration.Token);
                if (!owner._closed && registration.Handle.Id != 0)
                    owner._host->UnsubscribeEvent(owner._host->Ctx, registration.Handle);
            }
        }
    }

    private static Registration FindRegistration(string name)
    {
        if (ByName.TryGetValue(name, out var exact))
            return exact;

        // Keep overflow listeners together even when another exact slot opens.
        bool wildcard = ByName.TryGetValue("*", out var all);
        int exactCount = ByName.Count - (wildcard ? 1 : 0);
        if (exactCount >= ExactSlotLimit || (all != null && all.Listeners.Any(s => s.Name == name)))
            return all ?? new Registration("*");

        return new Registration(name);
    }

    /// <summary>
    /// Subscribe by name or "*" for all events. The callback receives the name
    /// and JSON payload (empty for nil). Dispose early or leave cleanup to unload.
    /// </summary>
    public IDisposable Subscribe(string name, Action<string, string> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (s_callbackContext != this)
            throw new InvalidOperationException("Subscribe from a mod callback or its tick continuation.");
        if (name.Contains('\0') || Encoding.UTF8.GetByteCount(name) > 128)
            throw new ArgumentException("Expected 1–128 UTF-8 bytes without NUL.", nameof(name));

        lock (_lifetime)
        lock (EventLock)
        {
            ObjectDisposedException.ThrowIf(_disabled, this);
            if (_host->SubscribeEvent == null || _host->UnsubscribeEvent == null)
                throw new NotSupportedException("The host does not provide event subscriptions.");

            var registration = FindRegistration(name);
            var subscription = new Subscription(this, registration, name, callback);
            _subscriptions.Add(subscription);
            try
            {
                registration.Listeners.Add(subscription);
                if (registration.Handle.Id != 0)
                    return subscription;

                ByName.Add(registration.Filter, registration);
                ByToken.Add(registration.Token, registration);
                byte[] bytes = Encoding.UTF8.GetBytes(registration.Filter);
                Handle handle = default;
                Status status;
                fixed (byte* data = bytes)
                    status = _host->SubscribeEvent(_host->Ctx, new StrView(data, bytes.Length),
                        &OnEvent, (void*)registration.Token, &handle);
                if (status != Status.Ok || handle.Id == 0)
                    throw new InvalidOperationException($"Could not subscribe to '{name}': {status}");

                registration.Handle = handle;
                return subscription;
            }
            catch
            {
                subscription.Dispose();
                throw;
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnEvent(void* user, StrView name, StrView payloadJson)
    {
        try
        {
            // Snapshot membership, then release the lock before running any mod.
            // Disposed listeners are skipped, even during nested event delivery.
            Subscription[] listeners;
            lock (EventLock)
            {
                if (!ByToken.TryGetValue((nint)user, out var registration))
                    return;
                listeners = registration.Listeners.ToArray();
            }

            string topic = name.ToString();
            string json = payloadJson.ToString();
            foreach (var listener in listeners)
                listener.Deliver(topic, json);
        }
        catch (Exception ex) { Report(null, "Event dispatch failed", ex); }
    }

    public Status Emit(string name, string payloadJson = "", EventFlags flags = EventFlags.None)
    {
        // Synchronous delivery can reenter arbitrary mods. Dispatch is already
        // protected from shutdown on the script thread, so don't hold a lock there.
        if (s_scriptContext == this)
            return EmitCore(name, payloadJson, flags);

        lock (_lifetime)
            return EmitCore(name, payloadJson, flags);
    }

    private Status EmitCore(string name, string payloadJson, EventFlags flags)
    {
        if (_disabled || _host->EmitEvent == null)
            return Status.Unavailable;

        byte[] key = Encoding.UTF8.GetBytes(name);
        byte[] payload = Encoding.UTF8.GetBytes(payloadJson);
        fixed (byte* keyData = key, payloadData = payload)
            return _host->EmitEvent(_host->Ctx, new StrView(keyData, key.Length),
                new StrView(payloadData, payload.Length), (uint)flags);
    }
}
