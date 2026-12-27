using Microsoft.Testing.Platform.CommandLine;
using NextUnit.Internal;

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

        try
        {
            var fullPath = Path.GetFullPath(path);
            if (Path.GetFileName(fullPath).IndexOfAny(Path.GetInvalidFileNameChars()) < 0
                && Directory.Exists(Path.GetDirectoryName(fullPath)) && !Path.Exists(fullPath)
                && new FileInfo(fullPath).LinkTarget is null)
            {
                return fullPath;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new ArgumentException($"--{name} could not validate the report path.", ex);
        }

        throw new ArgumentException($"--{name} requires a new file in an existing directory.");
    }

    public static void Write(string destination, Action<Stream> write)
    {
        // Write beside the destination so a failed serializer never exposes a partial report
        // at the requested name. On Windows, use the permissions of the trusted parent directory.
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

            File.Move(temporary, destination, overwrite: false);
        }
        catch
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Diagnostics.SafeWriteError("Could not remove the incomplete report", ex);
            }

            throw;
        }
    }
}
