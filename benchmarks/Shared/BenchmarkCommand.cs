using System.Reflection;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Exporters;
using BenchmarkDotNet.Loggers;
using BenchmarkDotNet.Running;

namespace BenchmarkSupport;

internal static class BenchmarkCommand
{
    public static int Run(string[] args, IConfig? config = null)
    {
        var summaries = BenchmarkSwitcher.FromAssembly(Assembly.GetExecutingAssembly()).Run(args, config).ToArray();
        if (args.Any(arg => arg is "--list" or "--help" or "-h" or "--version" or "--info"))
        {
            return 0;
        }

        if (summaries.Length == 0 || summaries.Any(summary => summary.HasCriticalValidationErrors
            || summary.Reports.Length == 0 || summary.Reports.Any(report => !report.Success || report.ResultStatistics is null)))
        {
            Console.Error.WriteLine("No complete benchmark results were produced.");
            return 1;
        }

        if (Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY") is { Length: > 0 } path)
        {
            foreach (var summary in summaries)
            {
                var logger = new AccumulationLogger();
                MarkdownExporter.GitHub.ExportToLog(summary, logger);
                File.AppendAllText(path, logger.GetLog() + Environment.NewLine);
            }
        }

        return 0;
    }
}
