using System.Security.Cryptography;
using System.Text.Json;

namespace NextUnit.TestIndex;

internal static class Program
{
    public static int Main(string[] args)
        => Run(args, Console.OpenStandardOutput(), Console.Error);

    internal static int Run(string[] args, Stream output, TextWriter error)
    {
        if (args is not (["export" or "list", _, _] or ["find", _, _, _])
            || (args.Length == 4 && (args[3].Length is 0 or > IndexDocument.MaxKeyLength + 6 || args[3].Any(char.IsControl))))
        {
            error.WriteLine("Usage: NextUnit.TestIndex (export|list) <assembly.dll> <index.json> | find <assembly.dll> <index.json> <uid>");
            return 2;
        }

        try
        {
            using var assembly = File.OpenRead(args[1]);
            var digest = Convert.ToHexString(SHA256.HashData(assembly));
            if (args[0] == "export")
            {
                assembly.Position = 0;
                var data = IndexExporter.Export(assembly, digest).Encode();
                using var file = new FileStream(args[2], FileMode.CreateNew, FileAccess.Write, FileShare.None);
                file.Write(data);
            }
            else
            {
                using var file = File.OpenRead(args[2]);
                var document = IndexDocument.Read(file, digest);
                document.Query(output, args.Length == 4 ? args[3] : null);
            }

            return 0;
        }
        catch (InvalidDataException ex)
        {
            error.WriteLine(ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or BadImageFormatException or JsonException or NotSupportedException)
        {
            error.WriteLine("Cannot read the assembly or index, or create a new index file. Check the input format, paths and permissions.");
        }

        return 1;
    }
}
