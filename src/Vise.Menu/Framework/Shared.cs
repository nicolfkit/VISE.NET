using Vise;
using ViseMenu.Data;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Framework;

// State that more than one area needs.
internal sealed partial class Menu
{
    private const ulong JasonModel = 0xB7431D4F0C0A634F, LuciaModel = 0xA6B910D64A400959;
    private readonly List<Action> _registered = [];
    private ProtagonistSwitch? _protagonist;

    internal ProtagonistSwitch Protagonist => _protagonist ??= new(this);
    // Set while areas undo their effects, so that saved toggles read as off without being forgotten.
    internal bool Restoring { get; private set; }
    // Key binding capture owns the keyboard: only Esc reaches the menu.
    internal bool CapturingKey { get; set; }
    internal bool BookmarkBlips { get; set; }

    // Runs once every area has added its pages, for rows that one area puts on another's page.
    internal void AfterRegister(Action action) => _registered.Add(action);

    internal bool StoryModel(ulong model) => model is JasonModel or LuciaModel ||
        Catalogs.PedCatalog.Any(p => p.ModelHash64 == model && p.Name.StartsWith("player_story00", StringComparison.Ordinal));

    // The player wears another ped's body. An unreadable model is not treated as a disguise.
    internal bool Disguised()
    {
        var ped = Player();
        if (!ped.IsValid) return false;
        var model = Context.Call(GET_ENTITY_MODEL, ped);
        return model.Ok && model.Low != 0 && !StoryModel(model.Low);
    }
}
