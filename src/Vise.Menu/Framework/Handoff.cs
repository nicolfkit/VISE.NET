using Vise;

namespace ViseMenu.Framework;

// A bridge hot reload unloads the menu without a tick, so nothing can be switched off. Each area then
// records what is still applied, and the next instance in the same game process undoes it on a tick.
// The record lives in the process, in framework types only, so that no disk failure loses it and it does
// not keep the unloaded mod alive.
internal sealed partial class Menu
{
    private string HandoffKey => "ViseMenu.Handoff|" + Path.GetFullPath(Context.ConfigDirectory);
    private readonly List<(Action<Dictionary<string, ulong[]>> Save, Action<IReadOnlyDictionary<string, ulong[]>> Recover)>
        _handoffs = [];
    private Dictionary<string, ulong[]>? _handoff;

    internal void OnHandoff(Action<Dictionary<string, ulong[]>> save,
        Action<IReadOnlyDictionary<string, ulong[]>> recover) => _handoffs.Add((save, recover));

    internal static void Record(Dictionary<string, ulong[]> state, string key, NativeHandle entity)
    {
        if (entity.IsValid) state[key] = [entity.Low, entity.High];
    }

    internal static NativeHandle Recorded(IReadOnlyDictionary<string, ulong[]> state, string key) =>
        state.TryGetValue(key, out var v) && v.Length == 2 ? new(v[0], v[1]) : default;

    private void TakeOver()
    {
        if (_handoff == null || !Context.CanInvokeNatives || !Player().IsValid) return;
        var state = _handoff;
        _handoff = null;
        AppDomain.CurrentDomain.SetData(HandoffKey, null);
        foreach (var (_, recover) in _handoffs)
        {
            try { recover(state); }
            catch (Exception ex) { Context.Log($"Cannot undo an effect from before the reload: {ex.Message}", LogLevel.Error); }
        }
        Toast("Switched off what was still active before the reload");
    }

    // After the restores: whatever they could not undo is still recorded by its area.
    private void SaveHandoff()
    {
        var state = _handoff != null ? new Dictionary<string, ulong[]>(_handoff) : [];
        foreach (var (save, _) in _handoffs) save(state);
        AppDomain.CurrentDomain.SetData(HandoffKey, state.Count == 0 ? null : state);
    }
}
