using Microsoft.Testing.Platform.CommandLine;

namespace NextUnit.Platform;

internal static class ReportFile
{
    public static string? GetPath(ICommandLineOptions? options, string name, string extension)
    {
        if (options?.IsOptionSet(name) != true)
        {
            return null;
        }

        if (!options.TryGetOptionArgumentList(name, out var args) || args is not [var path]
            || string.IsNullOrWhiteSpace(path) || !path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"--{name} requires one new {extension} file path.");
        }

        var fullPath = Path.GetFullPath(path);
        if (Path.GetFileName(fullPath).IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || !Directory.Exists(Path.GetDirectoryName(fullPath)) || File.Exists(fullPath) || Directory.Exists(fullPath))
        {
            throw new ArgumentException($"--{name} requires a new file in an existing directory.");
        }

        return fullPath;
    }

    public static void Write(string destination, Action<Stream> write)
    {
        // Keep partial reports private. Publishing in the same directory also protects against
        // another process creating the requested name after option validation.
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, Path.GetRandomFileName());
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        var file = new FileStream(temporary, options);
        try
        {
            using (file)
            {
                write(file);
            }

            File.Move(temporary, destination);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }
}
