using ViseMenu.Framework;

namespace ViseMenu.Pages.Shell;

// Stable row ids and running a row from outside the open menu: key bindings, quick hotkeys and the control pipe.
internal sealed partial class ShellArea
{
    private string _armedRow = "";
    private double _armedUntil;

    private static bool Bindable(RowKind kind) => kind is RowKind.Action or RowKind.Toggle or RowKind.Slider or RowKind.Choice;

    // Does what Enter does on the row. Null means the row is not there or cannot be run.
    private Row? RunRow(string rowId)
    {
        if (_menu.FindRow(rowId) is not { Change: { } change } row || !Bindable(row.Kind)) return null;
        if (row.Confirm && (_armedRow != rowId || _elapsed > _armedUntil))
        {
            (_armedRow, _armedUntil) = (rowId, _elapsed + 3);
            _menu.Toast("Press again to confirm " + row.Label);
            return row;
        }
        _armedRow = "";
        change(0);
        if (_menu.Open) _menu.Refresh();
        return _menu.FindRow(rowId) ?? row;
    }

    private bool IsOn(string rowId) => _menu.FindRow(rowId) is { Kind: RowKind.Toggle } row && row.Value!() == "ON";
}
