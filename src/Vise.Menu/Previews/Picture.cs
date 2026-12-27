using Vise;
using ViseMenu.Data;

namespace ViseMenu.Previews;

internal enum PictureStyle { None, Photo, Icon, Ink, Paint }

// What a row shows beside the menu. Texture is a name hash in the game's UI texture store.
internal readonly record struct Picture(PictureStyle Style, ulong Texture, string? Badge = null,
    SettingColor Primary = default, SettingColor Secondary = default)
{
    private static readonly Lazy<Dictionary<ulong, ulong>> Cars = Table(() => Catalogs.PreviewCars);
    private static readonly Lazy<Dictionary<ulong, ulong>> Animals = Table(() => Catalogs.PreviewAnimals);
    private static readonly Lazy<Dictionary<ulong, ulong>> Props = Table(() => Catalogs.PreviewProps);
    private static readonly Lazy<Dictionary<ulong, ulong>> Inventory = Table(() => Catalogs.PreviewInventory);
    private static readonly Lazy<Dictionary<ulong, ulong>> Styles = Table(() => Catalogs.PreviewStyles);
    private static readonly Lazy<Dictionary<ulong, ulong>> Tattoos = Table(() => Catalogs.PreviewTattoos);
    private static readonly Lazy<Dictionary<ulong, ulong>> Icons = Table(() => Catalogs.PreviewCategoryIcons);

    private static Lazy<Dictionary<ulong, ulong>> Table(Func<IReadOnlyList<PreviewKey>> keys) =>
        new(() => keys().GroupBy(k => k.Id).ToDictionary(g => g.Key, g => g.First().Texture));

    private static Picture Of(Lazy<Dictionary<ulong, ulong>> table, ulong id, PictureStyle style, string? badge = null) =>
        table.Value.TryGetValue(id, out ulong texture) ? new(style, texture, badge) : default;

    internal static Picture Vehicle(ulong model, bool variant = false) =>
        Of(Cars, model, PictureStyle.Photo, variant ? "BASE MODEL" : null);
    internal static Picture Animal(ulong model) => Of(Animals, model, PictureStyle.Photo, "SPECIES");
    internal static Picture Object(ulong model) => Of(Props, model, PictureStyle.Icon, "ITEM ICON");
    internal static Picture InventoryIcon(uint item) => Of(Inventory, item, PictureStyle.Icon);

    internal static Picture Clothing(uint item)
    {
        if (Styles.Value.TryGetValue(item, out ulong photo)) return new(PictureStyle.Icon, photo);
        if (Tattoos.Value.TryGetValue(item, out ulong ink)) return new(PictureStyle.Ink, ink);
        return Of(Icons, item, PictureStyle.Icon, "CATEGORY ICON");
    }

    internal static Picture Paint(SettingColor primary, SettingColor secondary) =>
        new(PictureStyle.Paint, 0, "PAINT", primary, secondary);
}
