using System.Text.Json;

namespace Console.Sample;

public static class FileAnalyzer
{
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        var options = new ArgumentParser().Parse(args);
        if (!options.IsValid)
        {
            foreach (var message in options.Errors)
            {
                error.WriteLine($"Error: {message}");
            }

            return 1;
        }

        if (options.ShowHelp || args.Length == 0)
        {
            output.WriteLine("""
                Console.Sample - File analysis tool
                Usage: Console.Sample [options] <files>
                  -h, --help           Show this help message
                  -v, --verbose        Log progress to stderr
                  -o, --output <path>  Create a new report file
                  -f, --format <type>  Use text (default) or json
                Prefix file names starting with '-' with ./.
                """);
            return 0;
        }

        if (options.InputFiles.Count == 0)
        {
            error.WriteLine("Error: No input files specified");
            return 1;
        }

        var processor = new FileProcessor();
        var reports = new List<Report>();
        foreach (var path in options.InputFiles)
        {
            try
            {
                if (options.Verbose)
                {
                    error.WriteLine($"Analyzing {path}");
                }

                reports.Add(new Report(path, processor.AnalyzeFile(File.ReadAllText(path))));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                error.WriteLine($"Error reading '{path}': {ex.Message}");
            }
        }

        if (reports.Count == 0)
        {
            return 1;
        }

        try
        {
            if (options.OutputPath is { } destination)
            {
                using var stream = new FileStream(destination, FileMode.CreateNew, FileAccess.Write);
                using var writer = new StreamWriter(stream);
                WriteReports(writer, reports, options.Format);
            }
            else
            {
                WriteReports(output, reports, options.Format);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            error.WriteLine($"Error writing report: {ex.Message}");
            return 1;
        }

        return reports.Count == options.InputFiles.Count ? 0 : 1;
    }

    private static void WriteReports(TextWriter writer, List<Report> reports, string? format)
    {
        if (format == "json")
        {
            writer.WriteLine(JsonSerializer.Serialize(reports));
            return;
        }

        foreach (var (file, stats) in reports)
        {
            writer.WriteLine($"File: {file}");
            writer.WriteLine($"  Lines: {stats.LineCount}");
            writer.WriteLine($"  Words: {stats.WordCount}");
            writer.WriteLine($"  Characters: {stats.CharacterCount}");
            writer.WriteLine($"  Non-whitespace: {stats.NonWhitespaceCharacterCount}");
            writer.WriteLine($"  Avg words/line: {stats.AverageWordsPerLine:F2}");
        }
    }

    private sealed record Report(string File, FileStatistics Statistics);
}
