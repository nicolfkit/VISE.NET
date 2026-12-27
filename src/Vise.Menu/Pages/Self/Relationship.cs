using System.Buffers.Binary;
using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Self;

internal sealed class Relationship : IMenuArea
{
    private Menu _menu = null!;
    private ViseContext Context => _menu.Context;
    private (int Value, uint Tier, bool Locked)? _snapshot;
    private int _target = 50;

    public void Register(Menu menu)
    {
        _menu = menu;
        var page = menu.Add("self_relationship", "JASON & LUCIA RELATIONSHIP");
        page.Action("Warning: Apply and Lock change your story save",
            "The relationship value is story progress: the next save keeps what you set here. Back up your save first. (unconfirmed on 1.0.2.1)",
            () => menu.Toast("Relationship changes are written to your story save"), badge: "!");
        page.Section("CURRENT");
        page.Live("Read Relationship",
            "Reads the value (0-100) via PLAYER::_GET_RELATIONSHIP_VALUE, the tier via _GET_RELATIONSHIP_TIER, and the lock flag. (unconfirmed on 1.0.2.1)",
            Summary, () =>
            {
                Read();
                menu.Toast(_snapshot != null ? "Relationship: " + Summary() : "Natives unavailable");
            });
        page.Section("SET VALUE");
        page.Choice("Target Value", "Value to write on Apply (0-100 in steps of 5). Nothing changes until you press Apply.",
            Enumerable.Range(0, 21).Select(i => (i * 5).ToString()).ToArray(), () => _target / 5, v => _target = v * 5);
        page.Live("Apply Target Value",
            "Widens the bounds to 0-100, sets the value via PLAYER::_SET_RELATIONSHIP_VALUE, then clears both bounds. (unconfirmed on 1.0.2.1)",
            () => _target.ToString(), Apply);
        page.Section("LOCK");
        page.Live("Lock Relationship Level",
            "Locks the level via PLAYER::_LOCK_PROTAGONIST_RELATIONSHIP_LEVEL. Press twice within 3 seconds to confirm. Use Unlock Relationship Level below to undo on 1.0.2.1.",
            () => _snapshot is { } s ? s.Locked ? "LOCKED" : "UNLOCKED" : "?", Lock, confirm: true);
        page.Live("Unlock Relationship Level",
            "Clears the relationship level lock flag directly on GTA VI 1.0.2.1 so relationship level can change again.",
            () => _snapshot is { } s ? s.Locked ? "UNLOCK" : "OK" : "?", Unlock);
    }

    private string Summary() => _snapshot is { } s ? $"{s.Value} | Tier {s.Tier}{(s.Locked ? " | Locked" : "")}" : "?";

    private void Read()
    {
        var value = Context.Call(GET_RELATIONSHIP_VALUE);
        _snapshot = value.Ok && value.Count > 0
            ? ((int)MathF.Round(Math.Clamp(Batch3.Finite(value.Float), 0, 100)),
                Context.Call(GET_RELATIONSHIP_TIER).UInt32,
                Context.Call(IS_PROTAGONIST_RELATIONSHIP_LEVEL_LOCKED).Bool)
            : null;
    }

    private void Apply()
    {
        Context.Call(SET_RELATIONSHIP_VALUE_LOWER_BOUND, 0);
        Context.Call(SET_RELATIONSHIP_VALUE_UPPER_BOUND, 100);
        Context.Call(SET_RELATIONSHIP_VALUE, _target, 0u);
        Context.Call(CLEAR_RELATIONSHIP_VALUE_LOWER_BOUND);
        Context.Call(CLEAR_RELATIONSHIP_VALUE_UPPER_BOUND);
        Read();
        _menu.Toast($"{(_snapshot?.Value == _target ? "Relationship set to " : "Relationship apply sent ")}{_target} (read back: {Summary()})");
    }

    private void Lock()
    {
        if (!Context.Call(IS_PROTAGONIST_RELATIONSHIP_LEVEL_LOCKED).Bool)
            Context.Call(LOCK_PROTAGONIST_RELATIONSHIP_LEVEL);
        Read();
        _menu.Toast(_snapshot?.Locked == true ? "Relationship level locked" : "Relationship level did not lock");
    }

    private void Unlock()
    {
        bool cleared = ClearLockFlag();
        Read();
        _menu.Toast(!cleared ? "Relationship unlock unavailable (requires live 1.0.2.1)"
            : _snapshot?.Locked == false ? "Relationship level unlocked" : "Relationship unlock written (check status)");
    }

    // There is no unlock native. Follow the game's own "is locked" getter to the flag byte and clear it.
    private bool ClearLockFlag()
    {
        const ulong function = 0x045156F0;
        var memory = _menu.Memory;
        Span<byte> code = stackalloc byte[22];
        if (!memory.Resolve(function, 22, out ulong address) || !memory.ReadBytes(address, code) ||
            !code[..3].SequenceEqual<byte>([0x48, 0x8B, 0x05]) ||
            !code[7..14].SequenceEqual<byte>([0x48, 0x85, 0xC0, 0x74, 0x07, 0x8A, 0x80]) ||
            !code[18..].SequenceEqual<byte>([0xC3, 0x31, 0xC0, 0xC3]))
            return false;
        long global = (long)function + 7 + BinaryPrimitives.ReadInt32LittleEndian(code[3..]);
        uint offset = BinaryPrimitives.ReadUInt32LittleEndian(code[14..]);
        return global >= 0 && offset is >= 1 and <= 0x1000 && memory.ReadRva((ulong)global, out ulong manager) &&
            GameMemory.Pointer(manager) && memory.Read(manager + offset, out byte flag) && flag <= 1 &&
            (flag == 0 || memory.Write(manager + offset, (byte)0));
    }
}
