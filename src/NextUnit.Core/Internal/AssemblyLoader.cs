using System.Reflection;
using System.Security;

namespace NextUnit.Internal;

internal sealed class AssemblyLoadResult
{
    public Assembly? Assembly { get; init; }

    public bool Success => Assembly is not null;

    public string? ErrorMessage { get; init; }

    public string? ErrorCategory { get; init; }
}

internal static class AssemblyLoader
{
    public static AssemblyLoadResult TryLoadAssembly(string assemblyPath)
    {
        if (!File.Exists(assemblyPath))
        {
            return new AssemblyLoadResult
            {
                ErrorMessage = "Assembly file not found",
                ErrorCategory = "file not found"
            };
        }

        try
        {
            var assembly = Assembly.LoadFrom(assemblyPath);
            return new AssemblyLoadResult { Assembly = assembly };
        }
        catch (FileNotFoundException ex)
        {
            return new AssemblyLoadResult
            {
                ErrorMessage = ex.Message,
                ErrorCategory = "file not found"
            };
        }
        catch (BadImageFormatException ex)
        {
            return new AssemblyLoadResult
            {
                ErrorMessage = ex.Message,
                ErrorCategory = "bad image format"
            };
        }
        catch (FileLoadException ex)
        {
            return new AssemblyLoadResult
            {
                ErrorMessage = ex.Message,
                ErrorCategory = "file load error"
            };
        }
        catch (IOException ex)
        {
            return new AssemblyLoadResult
            {
                ErrorMessage = ex.Message,
                ErrorCategory = "I/O error"
            };
        }
        catch (UnauthorizedAccessException ex)
        {
            return new AssemblyLoadResult
            {
                ErrorMessage = ex.Message,
                ErrorCategory = "access denied"
            };
        }
        catch (SecurityException ex)
        {
            return new AssemblyLoadResult
            {
                ErrorMessage = ex.Message,
                ErrorCategory = "security error"
            };
        }
    }

    public static Type? GetTestRegistryType(Assembly assembly)
    {
        return assembly.GetType("NextUnit.Generated.GeneratedTestRegistry");
    }

    public static T? GetStaticPropertyValue<T>(Type type, string propertyName) where T : class
    {
        var property = type.GetProperty(propertyName, BindingFlags.Public | BindingFlags.Static);
        return property?.GetValue(null) as T;
    }

    public static T? GetStaticStructPropertyValue<T>(Type type, string propertyName) where T : struct
    {
        var property = type.GetProperty(propertyName, BindingFlags.Public | BindingFlags.Static);
        return property?.GetValue(null) as T?;
    }
}
