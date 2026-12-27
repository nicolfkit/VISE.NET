// VISE 2b9fe256 prop_sets.cpp (letilav0, MIT).
using System.Numerics;
using System.Text.Json;
using ViseMenu.Framework;

namespace ViseMenu.Pages.Objects;

internal sealed record PropPlacement(ulong Model, string Name, Vector3 Position, Vector3 Rotation, bool Frozen,
    bool Dynamic, bool Collision);
internal sealed record PropSet(string Name, Vector3 Anchor, float Heading, PropPlacement[] Props);

internal sealed class PropSets
{
    internal const int MaxSets = 64, MaxProps = 64;
    private const string FileName = "vise-menu-propsets.json";
    private readonly JsonStore _store;
    private readonly List<PropSet> _sets;

    internal PropSets(JsonStore store)
    {
        _store = store;
        _sets = store.Read(FileName, Parse, new List<PropSet>());
    }

    internal IReadOnlyList<PropSet> All => _sets;
    internal PropSet? Find(string name) => _sets.Find(s => s.Name == name);

    internal static bool ValidPosition(Vector3 v) =>
        MathF.Abs(v.X) <= 50000 && MathF.Abs(v.Y) <= 50000 && MathF.Abs(v.Z) <= 50000;

    // Rotation order 2 (ZXY) lets a world-space yaw compose on the Z angle.
    internal static PropPlacement Relative(PropPlacement prop, PropSet set, Vector3 anchor, float heading)
    {
        float yaw = MathF.IEEERemainder(heading - set.Heading, MathF.Tau);
        var (sin, cos) = MathF.SinCos(yaw);
        var offset = prop.Position - set.Anchor;
        return prop with
        {
            Position = anchor + new Vector3(cos * offset.X - sin * offset.Y, sin * offset.X + cos * offset.Y, offset.Z),
            Rotation = prop.Rotation with { Z = MathF.IEEERemainder(prop.Rotation.Z + yaw, MathF.Tau) }
        };
    }

    internal bool Put(PropSet set)
    {
        if (set.Name.Trim().Length == 0 || set.Name.Length > 64 || set.Name.Contains('/') ||
            set.Props.Length is 0 or > MaxProps) return false;
        var before = _sets.ToList();
        int index = _sets.FindIndex(s => s.Name == set.Name);
        if (index >= 0) _sets[index] = set;
        else if (_sets.Count < MaxSets) _sets.Add(set);
        else return false;
        return Save(before);
    }

    internal bool Erase(string name)
    {
        var before = _sets.ToList();
        return _sets.RemoveAll(s => s.Name == name) > 0 && Save(before);
    }

    private bool Save(List<PropSet> before)
    {
        if (_store.Write(FileName, Write)) return true;
        _sets.Clear();
        _sets.AddRange(before);
        return false;
    }

    private static Vector3 Vector(JsonElement v) => new(v[0].GetSingle(), v[1].GetSingle(), v[2].GetSingle());

    private static List<PropSet> Parse(JsonElement root)
    {
        var sets = new List<PropSet>();
        foreach (var set in root.GetProperty("sets").EnumerateArray())
        {
            var props = set.GetProperty("props").EnumerateArray().Select(p => new PropPlacement(
                ulong.Parse(p.GetProperty("model_hash").GetString()!.AsSpan(2), System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture),
                p.GetProperty("model_name").GetString()!, Vector(p.GetProperty("position")), Vector(p.GetProperty("rotation")),
                p.GetProperty("frozen").GetBoolean(), p.GetProperty("dynamic").GetBoolean(),
                p.GetProperty("collision").GetBoolean())).ToArray();
            var anchor = Vector(set.GetProperty("anchor"));
            if (props.Length is > 0 and <= MaxProps && sets.Count < MaxSets && ValidPosition(anchor) &&
                props.All(p => ValidPosition(p.Position)))
                sets.Add(new(set.GetProperty("name").GetString()!, anchor, set.GetProperty("heading").GetSingle(), props));
        }
        return sets;
    }

    private void Write(Utf8JsonWriter json)
    {
        void Vector(string name, Vector3 v)
        {
            json.WriteStartArray(name);
            json.WriteNumberValue(v.X);
            json.WriteNumberValue(v.Y);
            json.WriteNumberValue(v.Z);
            json.WriteEndArray();
        }
        json.WriteStartObject();
        json.WriteStartArray("sets");
        foreach (var set in _sets)
        {
            json.WriteStartObject();
            json.WriteString("name", set.Name);
            Vector("anchor", set.Anchor);
            json.WriteNumber("heading", set.Heading);
            json.WriteStartArray("props");
            foreach (var prop in set.Props)
            {
                json.WriteStartObject();
                json.WriteString("model_hash", $"0x{prop.Model:X16}");
                json.WriteString("model_name", prop.Name);
                Vector("position", prop.Position);
                Vector("rotation", prop.Rotation);
                json.WriteBoolean("frozen", prop.Frozen);
                json.WriteBoolean("dynamic", prop.Dynamic);
                json.WriteBoolean("collision", prop.Collision);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteEndObject();
    }
}
