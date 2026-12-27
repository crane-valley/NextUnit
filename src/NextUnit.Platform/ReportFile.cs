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
        // Serialize before publishing. CreateNew reserves the final name exclusively even on
        // platforms where a non-overwriting move can race another writer.
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None,
            Options = FileOptions.DeleteOnClose
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, Path.GetRandomFileName());
        using var buffer = new FileStream(temporary, options);
        write(buffer);
        buffer.Position = 0;

        options.Access = FileAccess.Write;
        options.Options = FileOptions.None;
        var output = new FileStream(destination, options);
        try
        {
            using (output)
            {
                buffer.CopyTo(output);
            }
        }
        catch
        {
            try
            {
                File.Delete(destination);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Diagnostics.SafeWriteError("Could not remove the incomplete report", ex);
            }

            throw;
        }
    }
}
