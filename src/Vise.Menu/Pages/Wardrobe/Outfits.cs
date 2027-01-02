// VISE 2b9fe256 trainer.cpp copy_outfit_between_peds and advance_outfit_strip (letilav0, MIT).
using System.Runtime.CompilerServices;
using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Wardrobe;

// Outfit collections: appearance copies and the one pending outfit strip request.
internal sealed class Outfits : IMenuArea
{
    private const double TimeoutSeconds = 8;
    private static readonly ConditionalWeakTable<Menu, Outfits> Instances = new();

    private sealed record Pending(NativeHandle Ped, OutfitStrip Strip, Action<bool> Done);

    private Menu _menu = null!;
    private Pending? _pending;
    private double _elapsed;
    private readonly List<(uint Id, double Left)> _deferred = [];
    private ViseContext C => _menu.Context;

    internal static Outfits Of(Menu menu) => Instances.TryGetValue(menu, out var found)
        ? found : throw new InvalidOperationException("Outfits is not registered.");

    public void Register(Menu menu)
    {
        _menu = menu;
        Instances.Add(menu, this);
    }

    // Default to Modeled Base Parts, for the player and spawned NPCs alike.
    internal bool BaseParts = true;

    internal bool Busy => _pending != null;
    internal bool BusyWith(NativeHandle ped) => _pending?.Ped == ped;

    internal uint? Capture(NativeHandle ped)
    {
        var request = C.Call(REQUEST_OUTFIT_COLLECTION);
        if (!request.Ok || request.Count < 1 || (request.UInt32 & 0xFFFF) == 0xFFFF) return null;
        uint id = request.UInt32;
        if (C.Call(COPY_APPEARANCE_OF_PED_TO_COLL, ped, id).Bool ||
            C.Call(COPY_PED_OUTFIT_TO_COLLECTION, ped, id).Bool) return id;
        C.Call(RELEASE_OUTFIT_COLLECTION, id);
        return null;
    }

    internal bool Apply(NativeHandle ped, uint id) =>
        C.Call(FORCE_APPLY_OUTFIT_AND_OV_FROM_COLL, id, 0UL, ped, 0UL, 0UL, 0u).Bool ||
        C.Call(FORCE_APPLY_OUTFIT_FROM_COLL, id, 0UL, ped, 0u).Bool;

    internal bool Copy(NativeHandle source, NativeHandle target)
    {
        if (!_menu.Exists(source) || !_menu.Exists(target) || Capture(source) is not uint id) return false;
        try { return Apply(target, id); }
        finally { C.Call(RELEASE_OUTFIT_COLLECTION, id); }
    }

    // True when the game wants the request polled: `done` then reports whether it was applied.
    internal bool Strip(NativeHandle ped, uint tag, bool preserveBaseParts, Action<bool> done, out TaskResult result, out OutfitStrip strip)
    {
        result = _menu.Calls.StripOutfit(ped, tag, preserveBaseParts, out strip);
        if (!strip.RequestPending) return false;
        _pending = new(ped, strip, done);
        _elapsed = 0;
        return true;
    }

    // The game streams an applied collection asynchronously, so it is released two seconds later.
    internal void Defer(uint id)
    {
        if (_deferred.Count >= 8)
        {
            C.Call(RELEASE_OUTFIT_COLLECTION, _deferred[0].Id);
            _deferred.RemoveAt(0);
        }
        _deferred.Add((id, 2));
    }

    public void Tick(double seconds)
    {
        for (int i = _deferred.Count - 1; i >= 0; i--)
        {
            var (id, left) = _deferred[i];
            if (left > seconds) _deferred[i] = (id, left - seconds);
            else
            {
                C.Call(RELEASE_OUTFIT_COLLECTION, id);
                _deferred.RemoveAt(i);
            }
        }
        if (_pending is not { } pending) return;
        _elapsed += seconds;
        if (!_menu.Exists(pending.Ped) || _elapsed > TimeoutSeconds)
        {
            Finish(pending, false);
            return;
        }
        var strip = pending.Strip;
        if (!C.Call(HAS_OUTFIT_REQUEST_LOADED, strip.RequestLow, strip.RequestHigh).Bool) return;
        Finish(pending, C.Call(APPLY_OUTFIT_REQUEST_TO_PED, pending.Ped, strip.RequestLow, strip.RequestHigh, false).Bool);
    }

    private void Finish(Pending pending, bool applied)
    {
        _pending = null;
        C.Call(RELEASE_OUTFIT_COLLECTION, pending.Strip.Collection);
        pending.Done(applied);
    }

    public void Restore()
    {
        if (_pending is { } pending && C.CanInvokeNatives) C.Call(RELEASE_OUTFIT_COLLECTION, pending.Strip.Collection);
        _pending = null;
        if (C.CanInvokeNatives)
            foreach (var (id, _) in _deferred) C.Call(RELEASE_OUTFIT_COLLECTION, id);
        _deferred.Clear();
    }
}
