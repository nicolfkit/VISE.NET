using System.Reflection;
using System.Runtime.InteropServices;
using Vise.Interop;

internal static class Layout
{
    public static unsafe void Check(string path)
    {
        var native = File.ReadLines(path)
            .Select(line => line.Split(' '))
            .ToDictionary(parts => parts[0], parts => int.Parse(parts[1]));
        int count = native.Count;

        CheckType<StrView>();
        CheckType<Handle>();
        CheckType<NativeCtxV1>();
        CheckType<TargetImageInfoV1>();
        CheckType<DrawApiV1>();
        CheckType<HostApiV1>();
        CheckType<BootV1>();
        CheckType<ManagedV1>();
        if (native.Count != 0)
            throw new Exception($"Missing managed fields: {string.Join(", ", native.Keys)}");

        Console.WriteLine($"PASS ABI layout ({count} sizes and offsets)");

        void CheckType<T>() where T : unmanaged
        {
            string name = typeof(T).Name;
            Compare(name, sizeof(T));
            foreach (var field in typeof(T).GetFields(BindingFlags.Instance | BindingFlags.Public))
                Compare($"{name}.{field.Name}", (int)Marshal.OffsetOf<T>(field.Name));
        }

        void Compare(string key, int actual)
        {
            if (!native.Remove(key, out int expected))
                throw new Exception($"Missing C layout entry for {key}");
            if (actual != expected)
                throw new Exception($"{key}: C = {expected}, managed = {actual}");
        }
    }
}
