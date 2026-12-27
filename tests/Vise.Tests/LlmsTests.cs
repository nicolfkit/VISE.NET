using System.Reflection;
using System.Runtime.CompilerServices;
using Vise;

/// <summary>llms.txt must name every public type and member of the compiled mod API.</summary>
internal static class LlmsTests
{
    internal static void Run(string path)
    {
        string text = File.ReadAllText(path);
        int start = text.IndexOf("## Complete public API", StringComparison.Ordinal);
        string api = text[start..text.IndexOf("## Full example", start, StringComparison.Ordinal)];
        var words = System.Text.RegularExpressions.Regex.Matches(api, @"\w+").Select(m => m.Value).ToHashSet();
        string[] generated = ["Equals", "GetHashCode", "ToString", "Deconstruct", "<Clone>$", "PrintMembers"];
        var missing = new List<string>();
        foreach (var type in typeof(ViseMod).Assembly.GetExportedTypes())
        {
            if (type.Namespace == "Vise.Interop" && type.Name is not ("Status" or "NativeCtxV1"))
                continue;
            string name = type.Name.Split('`')[0];
            if (!words.Contains(name))
                missing.Add(name);
            var members = type.GetMembers(BindingFlags.Public | BindingFlags.Instance |
                BindingFlags.Static | BindingFlags.DeclaredOnly);
            foreach (var member in members)
            {
                if (member is ConstructorInfo or Type || member is MethodBase { IsSpecialName: true } ||
                    member is FieldInfo { IsSpecialName: true } || generated.Contains(member.Name) ||
                    member.IsDefined(typeof(CompilerGeneratedAttribute)))
                    continue;
                if (!words.Contains(member.Name))
                    missing.Add($"{name}.{member.Name}");
            }
        }
        if (missing.Count > 0)
            throw new InvalidOperationException("llms.txt is missing: " + string.Join(", ", missing));
        Console.WriteLine("PASS llms.txt names the whole public mod API");
    }
}
