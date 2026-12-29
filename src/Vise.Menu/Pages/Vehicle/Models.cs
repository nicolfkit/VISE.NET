using System.Globalization;
using System.Numerics;
using System.Text;
using ViseMenu.Data;

namespace ViseMenu.Pages.Vehicle;

// Model names are keyed by the low 64 bits of MurmurHash3 x64 128 (seed 0), lower case.
internal static class VehicleModels
{
    private static Dictionary<ulong, VehicleEntry>? _byHash;

    internal static ulong Hash(string name)
    {
        const ulong c1 = 0x87c37b91114253d5, c2 = 0x4cf5ad432745937f;
        var text = Encoding.UTF8.GetBytes(name);
        for (int i = 0; i < text.Length; i++)
            text[i] = text[i] == '\\' ? (byte)'/' : text[i] is >= (byte)'A' and <= (byte)'Z' ? (byte)(text[i] + 32) : text[i];
        ulong h1 = 0, h2 = 0;
        static ulong Mix1(ulong k) => BitOperations.RotateLeft(k * c1, 31) * c2;
        static ulong Mix2(ulong k) => BitOperations.RotateLeft(k * c2, 33) * c1;
        static ulong Final(ulong k)
        {
            k = (k ^ (k >> 33)) * 0xff51afd7ed558ccd;
            k = (k ^ (k >> 33)) * 0xc4ceb9fe1a85ec53;
            return k ^ (k >> 33);
        }
        int blocks = text.Length / 16;
        for (int i = 0; i < blocks; i++)
        {
            h1 ^= Mix1(BitConverter.ToUInt64(text, i * 16));
            h1 = (BitOperations.RotateLeft(h1, 27) + h2) * 5 + 0x52dce729;
            h2 ^= Mix2(BitConverter.ToUInt64(text, i * 16 + 8));
            h2 = (BitOperations.RotateLeft(h2, 31) + h1) * 5 + 0x38495ab5;
        }
        ulong k1 = 0, k2 = 0;
        for (int i = text.Length - 1; i >= blocks * 16; i--)
        {
            int b = i - blocks * 16;
            if (b >= 8) k2 |= (ulong)text[i] << ((b - 8) * 8);
            else k1 |= (ulong)text[i] << (b * 8);
        }
        h2 ^= Mix2(k2);
        h1 ^= Mix1(k1);
        h1 ^= (ulong)text.Length;
        h2 ^= (ulong)text.Length;
        h1 += h2;
        h2 += h1;
        return Final(h1) + Final(h2);
    }

    internal static VehicleEntry? Find(ulong model)
    {
        _byHash ??= Catalogs.VehicleCatalog.GroupBy(e => Hash(e.Model)).ToDictionary(g => g.Key, g => g.First());
        return _byHash.TryGetValue(model, out var entry) ? entry : null;
    }

    internal static VehicleEntry? FindName(string name)
    {
        foreach (var entry in Catalogs.VehicleCatalog)
            if (entry.Model.Equals(name, StringComparison.OrdinalIgnoreCase)) return entry;
        return null;
    }

    // The name a preset hash is listed under in the static variant and factory version tables.
    internal static (string Label, string Model)? Preset(uint preset)
    {
        foreach (var variant in Catalogs.VehicleVariants)
            if (variant.PresetHash == preset) return (variant.Display, variant.Model);
        if (preset == Catalogs.DevilsRope.Preset) return (Catalogs.DevilsRope.Display, "gauntlet4");
        foreach (var model in Catalogs.FactoryModels)
            for (int i = model.First; i < model.First + model.Count; i++)
                if (Catalogs.FactoryVersions[i].Preset == preset)
                    return (Catalogs.FactoryVersions[i].Display, model.Model);
        return null;
    }

    internal static bool ParsePreset(string text, out uint preset)
    {
        preset = 0;
        text = text.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) text = text[2..];
        return text.Length is > 0 and <= 8 &&
            uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out preset) && preset != 0;
    }

    // "name" or "0x<hash64>", each with an optional ":0x<preset>".
    internal static bool ParseSpawn(string text, out ulong model, out string name, out uint preset)
    {
        (model, preset) = (0, 0);
        text = text.Trim();
        int colon = text.IndexOf(':');
        name = (colon < 0 ? text : text[..colon].Trim()).ToLowerInvariant();
        if (colon >= 0 && !ParsePreset(text[(colon + 1)..], out preset)) return false;
        if (name.Length == 0 || name.Length > 64 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')) return false;
        if (!name.StartsWith("0x", StringComparison.Ordinal))
        {
            model = Hash(name);
            return true;
        }
        return ulong.TryParse(name.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out model) && model != 0;
    }
}
