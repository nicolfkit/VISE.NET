namespace ViseMenu.Pages.Shell;

// SET_GAME_PAUSED would also suspend the scripts that drain the menu. Ask the frame timer instead,
// with the same two one-shot request bytes the game writes itself (build 1.0.2.1).
internal sealed partial class ShellArea
{
    private const ulong PauseWriters = 0x02226A50, PauseRequests = 0x0744627A, UserPause = 0x0ABBE2E0;

    private static ReadOnlySpan<byte> PauseCode =>
    [
        0xC6, 0x05, 0x23, 0xF8, 0x21, 0x05, 0x01, 0xC6, 0x05, 0x1D, 0xF8, 0x21, 0x05, 0x00, 0xC3, 0xCC,
        0xC6, 0x05, 0x13, 0xF8, 0x21, 0x05, 0x00, 0xC6, 0x05, 0x0D, 0xF8, 0x21, 0x05, 0x01, 0xC3,
    ];

    private bool _paused, _resumePending, _wasOpen;

    private bool RequestPause(bool paused)
    {
        var memory = _menu.Memory;
        if (!memory.Prologue(PauseWriters, PauseCode) || !memory.Resolve(PauseRequests, 2, out ulong requests))
            return false;
        // Someone else already paused the game: leave it to them.
        if (paused && (!memory.ReadRva(UserPause, out byte applied) || applied != 0 ||
                       !memory.Read(requests, out ushort pending) || pending != 0))
            return false;
        // Both bytes in one write. Off also cancels an unconsumed On.
        return memory.Write(requests, (ushort)(paused ? 0x0001 : 0x0100));
    }

    private void PauseGame(bool paused)
    {
        if (RequestPause(paused)) (_paused, _resumePending, _wasOpen) = (paused, false, _menu.Open);
        else
        {
            _resumePending = !paused;
            _menu.Toast(paused ? "Game pause unavailable" : "Could not resume game yet. Retrying.");
        }
    }

    // Closing the menu resumes the game, so nobody is left in a frozen world.
    private void TickPause()
    {
        if (_paused && (_resumePending || _wasOpen && !_menu.Open) && RequestPause(false))
            (_paused, _resumePending) = (false, false);
        else if (_paused && _wasOpen && !_menu.Open) _resumePending = true;
        _wasOpen = _menu.Open;
    }
}
