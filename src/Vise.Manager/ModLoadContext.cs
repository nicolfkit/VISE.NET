using System.Reflection;
using System.Runtime.Loader;

namespace Vise.Manager;

internal sealed class ModLoadContext(string path)
    : AssemblyLoadContext(Path.GetFileNameWithoutExtension(path), isCollectible: true)
{
    private readonly AssemblyDependencyResolver _resolver = new(path);

    private Assembly LoadImage(string file)
    {
        using var image = new MemoryStream(File.ReadAllBytes(file), writable: false);
        return LoadFromStream(image);
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        // hostfxr can load the host into its own context. Share that exact Vise
        // assembly, even if a mod ships its own copy alongside the entry DLL.
        var api = typeof(ViseMod).Assembly;
        if (AssemblyName.ReferenceMatchesDefinition(assemblyName, api.GetName()))
            return api;

        string? dependency = _resolver.ResolveAssemblyToPath(assemblyName);
        return dependency == null ? null : LoadImage(dependency);
    }

    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        string? dependency = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return dependency == null ? 0 : LoadUnmanagedDllFromPath(dependency);
    }

    internal ViseMod CreateMod()
    {
        Type[] types;
        try { types = LoadImage(path).GetTypes(); }
        catch (ReflectionTypeLoadException ex)
        {
            var errors = ex.LoaderExceptions.OfType<Exception>().Select(e => e.Message).Distinct();
            throw new InvalidOperationException(
                $"Could not load types from {path}. Check the mod's dependencies. {string.Join(" | ", errors)}", ex);
        }

        var mods = types.Where(t => !t.IsAbstract && !t.ContainsGenericParameters &&
            typeof(ViseMod).IsAssignableFrom(t)).ToArray();
        if (mods.Length != 1)
        {
            string names = mods.Length == 0 ? "" : $" ({string.Join(", ", mods.Select(t => t.FullName))})";
            throw new InvalidOperationException(
                $"Expected exactly one concrete ViseMod subclass in {path}. Found {mods.Length}{names}.");
        }

        var type = mods[0];
        if (type.GetConstructor(Type.EmptyTypes) == null)
            throw new InvalidOperationException($"{type.FullName} needs a public parameterless constructor.");
        return (ViseMod)Activator.CreateInstance(type)!;
    }
}
