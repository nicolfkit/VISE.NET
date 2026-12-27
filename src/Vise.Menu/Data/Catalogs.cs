using System.Text.Json;

namespace ViseMenu.Data;

internal static partial class Catalogs
{
    // Keep reflection-based serializer caches out of the collectible mod context.
    private static IReadOnlyList<T> Read<T>(string table, Func<JsonElement, T> convert)
    {
        using var stream = typeof(Catalogs).Assembly.GetManifestResourceStream($"ViseMenu.Data.{table}.json")
            ?? throw new InvalidDataException($"Missing catalog {table}.");
        using var document = JsonDocument.Parse(stream);
        return Array.AsReadOnly(document.RootElement.EnumerateArray().Select(convert).ToArray());
    }
}
