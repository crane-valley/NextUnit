using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Extensions;
using Microsoft.Testing.Platform.Extensions.CommandLine;

namespace NextUnit.Platform;

/// <summary>
/// Provides command-line option definitions for NextUnit test filtering.
/// </summary>
internal sealed class NextUnitCommandLineOptionsProvider : ICommandLineOptionsProvider
{
    public const string CategoryOption = "category";
    public const string ExcludeCategoryOption = "exclude-category";
    public const string TagOption = "tag";
    public const string ExcludeTagOption = "exclude-tag";
    public const string TestNameOption = "test-name";
    public const string TestNameRegexOption = "test-name-regex";
    public const string ExplicitOption = "explicit";
    public const string ReplayOption = "nextunit-replay";
    public const string ReplayBatchOption = "nextunit-replay-batch";
    public const string AllowPositionalOption = "nextunit-allow-positional";
    public const string ListJsonOption = "nextunit-list-json";
    public const string JsonOption = "nextunit-json";
    public const string HtmlOption = "nextunit-html";

    /// <summary>
    /// Gets the unique identifier for this extension.
    /// </summary>
    public string Uid => nameof(NextUnitCommandLineOptionsProvider);

    /// <summary>
    /// Gets the version of this extension, taken from the assembly informational version.
    /// </summary>
    public string Version => PlatformVersion.Value;

    /// <summary>
    /// Gets the display name of this extension.
    /// </summary>
    public string DisplayName => "NextUnit Filter Options";

    /// <summary>
    /// Gets the description of this extension.
    /// </summary>
    public string Description => "Command-line options for filtering tests by category, tag, and name";

    /// <summary>
    /// Determines whether the extension is enabled.
    /// </summary>
    public Task<bool> IsEnabledAsync() => Task.FromResult(true);

    /// <summary>
    /// Gets the command-line option definitions.
    /// </summary>
    public IReadOnlyCollection<CommandLineOption> GetCommandLineOptions()
    {
        return new[]
        {
            new CommandLineOption(
                CategoryOption,
                "Include only tests with the specified category (can be specified multiple times)",
                ArgumentArity.OneOrMore,
                isHidden: false),

            new CommandLineOption(
                ExcludeCategoryOption,
                "Exclude tests with the specified category (can be specified multiple times)",
                ArgumentArity.OneOrMore,
                isHidden: false),

            new CommandLineOption(
                TagOption,
                "Include only tests with the specified tag (can be specified multiple times)",
                ArgumentArity.OneOrMore,
                isHidden: false),

            new CommandLineOption(
                ExcludeTagOption,
                "Exclude tests with the specified tag (can be specified multiple times)",
                ArgumentArity.OneOrMore,
                isHidden: false),

            new CommandLineOption(
                TestNameOption,
                "Include only tests matching the specified name pattern (supports * and ? wildcards, can be specified multiple times)",
                ArgumentArity.OneOrMore,
                isHidden: false),

            new CommandLineOption(
                TestNameRegexOption,
                "Include only tests matching the specified regular expression pattern (can be specified multiple times)",
                ArgumentArity.OneOrMore,
                isHidden: false),

            new CommandLineOption(
                ReplayOption,
                "Replay one test or keyed row by UID. Rejects positional rows and deferred groups.",
                ArgumentArity.ExactlyOne,
                isHidden: false),

            new CommandLineOption(
                ReplayBatchOption,
                "Replay all specified stable test or keyed row UIDs. Missing, duplicate or skipped targets fail the batch.",
                ArgumentArity.OneOrMore,
                isHidden: false),

            new CommandLineOption(
                AllowPositionalOption,
                "Allow --filter-uid to select rows by their current position after checking the data order.",
                ArgumentArity.Zero,
                isHidden: false),

            new CommandLineOption(
                ListJsonOption,
                "With --list-tests json, save selection and replay metadata to a new .json file.",
                ArgumentArity.ExactlyOne,
                isHidden: false),

            new CommandLineOption(
                JsonOption,
                "Save the summary and failure details to a new .json file.",
                ArgumentArity.ExactlyOne,
                isHidden: false),

            new CommandLineOption(
                HtmlOption,
                "Save the run summary and test results to a new standalone .html file.",
                ArgumentArity.ExactlyOne,
                isHidden: false),

            new CommandLineOption(
                ExplicitOption,
                "Include tests marked with [Explicit] attribute in test execution",
                ArgumentArity.Zero,
                isHidden: false)
        };
    }

    /// <summary>
    /// Validates the option arguments.
    /// </summary>
    public Task<ValidationResult> ValidateOptionArgumentsAsync(CommandLineOption commandOption, string[] arguments)
    {
        return commandOption.Name == TestNameRegexOption
            ? ValidatePatterns(arguments)
            : ValidationResult.ValidTask;
    }

    /// <summary>
    /// Validates all command-line options together.
    /// </summary>
    public Task<ValidationResult> ValidateCommandLineOptionsAsync(ICommandLineOptions commandLineOptions)
    {
        try
        {
            _ = GetReplayBatch(commandLineOptions);
            _ = GetReplayUid(commandLineOptions);
            _ = GetFilteredUids(commandLineOptions);
            _ = GetReportPaths(commandLineOptions);
        }
        catch (ArgumentException ex)
        {
            return ValidationResult.InvalidTask(ex.Message);
        }

        return ValidatePatterns(TestFilterConfigurationLoader.GetRegexPatterns(commandLineOptions));
    }

    internal static bool IsJsonListing(ICommandLineOptions? options) =>
        options?.IsOptionSet("list-tests") == true
        && options.TryGetOptionArgumentList("list-tests", out var arguments)
        && arguments is [var format] && string.Equals(format, "json", StringComparison.OrdinalIgnoreCase);

    internal static (string? Json, string? Html, string? List) GetReportPaths(ICommandLineOptions? options)
    {
        if (options?.IsOptionSet(ListJsonOption) == true && !IsJsonListing(options))
        {
            throw new ArgumentException("--nextunit-list-json requires --list-tests json.");
        }

        var json = ReportFile.GetPath(options, JsonOption, ".json");
        var html = ReportFile.GetPath(options, HtmlOption, ".html");
        var list = ReportFile.GetPath(options, ListJsonOption, ".json");
        if (list is not null && string.Equals(list, json,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new ArgumentException("--nextunit-list-json and --nextunit-json require different paths.");
        }

        return (json, html, list);
    }

    internal static string[]? GetFilteredUids(ICommandLineOptions? options)
    {
        if (options?.IsOptionSet("filter-uid") != true)
        {
            if (options?.IsOptionSet(AllowPositionalOption) == true)
            {
                throw new ArgumentException("--nextunit-allow-positional requires --filter-uid.");
            }

            return null;
        }

        if (!options.TryGetOptionArgumentList("filter-uid", out var uids) || uids is not { Length: > 0 })
        {
            throw new ArgumentException("--filter-uid requires at least one UID.");
        }

        return options.IsOptionSet("list-tests") || options.IsOptionSet(AllowPositionalOption) ? null : uids;
    }

    internal static ReplayBatch? GetReplayBatch(ICommandLineOptions? options)
    {
        if (options?.IsOptionSet(ReplayBatchOption) != true)
        {
            return null;
        }

        if (options.IsOptionSet(ReplayOption) || options.IsOptionSet("filter-uid")
            || options.IsOptionSet("list-tests") || options.IsOptionSet(AllowPositionalOption))
        {
            throw new ArgumentException("--nextunit-replay-batch cannot be combined with --nextunit-replay, "
                + "--filter-uid, --list-tests or --nextunit-allow-positional.");
        }

        if (!options.TryGetOptionArgumentList(ReplayBatchOption, out var values) || values is not { Length: > 0 })
        {
            throw new ArgumentException("--nextunit-replay-batch requires at least one UID.");
        }

        return new ReplayBatch(values);
    }

    internal static string? GetReplayUid(ICommandLineOptions? options)
    {
        if (options?.IsOptionSet(ReplayOption) != true)
        {
            return null;
        }

        if (options.IsOptionSet("filter-uid"))
        {
            throw new ArgumentException("Choose either --nextunit-replay or --filter-uid.");
        }

        if (!options.TryGetOptionArgumentList(ReplayOption, out var values)
            || values is not [var value] || string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("--nextunit-replay requires exactly one non-empty UID.");
        }

        return value;
    }

    private static Task<ValidationResult> ValidatePatterns(IReadOnlyList<string> patterns)
    {
        try
        {
            TestFilterConfigurationLoader.CompileRegexPatterns(patterns, compile: false);
            return ValidationResult.ValidTask;
        }
        catch (ArgumentException ex)
        {
            return ValidationResult.InvalidTask(ex.Message);
        }
    }
}
