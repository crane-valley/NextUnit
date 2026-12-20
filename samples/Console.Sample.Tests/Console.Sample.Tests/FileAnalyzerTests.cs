using System.Text.Json;
using NextUnit;

namespace Console.Sample.Tests;

public class FileAnalyzerTests
{
    [Test]
    public void Help_WritesUsageToProvidedWriter()
    {
        using var output = new StringWriter();
        Assert.Equal(0, FileAnalyzer.Run(["--help"], output, TextWriter.Null));
        Assert.Contains("Usage:", output.ToString());
    }

    [Test]
    public void MissingInput_ReturnsFailureAndReportsValidFiles()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var input = Path.GetTempFileName();
        try
        {
            var missing = input + ".missing";
            Assert.Equal(1, FileAnalyzer.Run([missing], output, error));
            Assert.Equal("", output.ToString());
            Assert.Contains(missing, error.ToString());

            Assert.Equal(1, FileAnalyzer.Run([missing, input], output, error));
            Assert.Contains($"File: {input}", output.ToString());
        }
        finally
        {
            File.Delete(input);
        }
    }

    [Test]
    public void JsonOutput_WritesNewFileAndProtectsExistingFiles()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var input = Path.Join(directory.FullName, "input.txt");
            var report = Path.Join(directory.FullName, "report.json");
            File.WriteAllText(input, "one two\n");
            using var output = new StringWriter();
            using var error = new StringWriter();

            Assert.Equal(0, FileAnalyzer.Run(["-o", report, "-f", "json", input], output, error));
            Assert.Equal("", output.ToString());
            using var json = JsonDocument.Parse(File.ReadAllText(report));
            var item = json.RootElement[0];
            Assert.Equal(input, item.GetProperty("File").GetString());
            Assert.Equal(2, item.GetProperty("Statistics").GetProperty("WordCount").GetInt32());

            Assert.Equal(1, FileAnalyzer.Run(["-o", input, input], output, error));
            Assert.Equal("one two\n", File.ReadAllText(input));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
