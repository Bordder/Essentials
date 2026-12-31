using System.Reflection;

namespace Essentials.Core;

/// <summary>Finds the tools that ship beside the app. One broken tool never stops the others.</summary>
public static class ToolLoader
{
    public const string AssemblyPrefix = "Essentials.Tools.";

    public static IReadOnlyList<ITool> LoadFrom(string folder, Action<string, Exception?> log)
    {
        var assemblies = new List<Assembly>();
        var files = Directory.EnumerateFiles(folder, "*.dll")
            .Where(file => Path.GetFileName(file).StartsWith(AssemblyPrefix, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            try { assemblies.Add(Assembly.LoadFrom(file)); }
            catch (Exception error) { log($"Could not load {Path.GetFileName(file)}", error); }
        }
        return Create(assemblies.SelectMany(a => ToolTypes(a, log)), log);
    }

    /// <summary>Creates the tools, and drops ids that the catalogue does not know or that repeat.</summary>
    public static IReadOnlyList<ITool> Create(IEnumerable<Type> types, Action<string, Exception?> log)
    {
        var tools = new Dictionary<string, ITool>();
        foreach (var type in types)
        {
            try
            {
                var tool = (ITool)Activator.CreateInstance(type)!;
                if (ToolCatalog.All.All(info => info.Id != tool.Id))
                    log($"{type.FullName} has the id '{tool.Id}', which is not in ToolCatalog", null);
                else if (!tools.TryAdd(tool.Id, tool))
                    log($"{type.FullName} repeats the id '{tool.Id}'", null);
            }
            catch (Exception error) { log($"Could not create {type.FullName}", error); }
        }
        return [.. tools.Values];
    }

    private static IEnumerable<Type> ToolTypes(Assembly assembly, Action<string, Exception?> log)
    {
        try
        {
            return assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false } && t.IsAssignableTo(typeof(ITool)));
        }
        catch (ReflectionTypeLoadException error)
        {
            log($"Could not read {assembly.GetName().Name}", error);
            return [];
        }
    }
}
