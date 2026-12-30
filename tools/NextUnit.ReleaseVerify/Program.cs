using System.Diagnostics.CodeAnalysis;

namespace NextUnit.ReleaseVerify;

internal static class Program
{
    private const string VerifyCommand = "verify-repository-signature";
    private const string PackageOption = "--package";
    private const string ServiceIndexOption = "--expected-service-index";

    private const string Usage =
        $"usage: NextUnit.ReleaseVerify {VerifyCommand} {PackageOption} <path.nupkg> {ServiceIndexOption} <url>";

    // Separate codes, so a broken workflow edit does not read as a failed package in the release log.
    private const int VerificationFailedExitCode = 1;
    private const int UsageErrorExitCode = 2;

    internal static int Main(string[] args)
    {
        if (!TryParseArguments(args, out string? package, out string? expectedServiceIndex, out string? error))
        {
            Console.Error.WriteLine(error);
            Console.Error.WriteLine(Usage);
            return UsageErrorExitCode;
        }

        try
        {
            RepositorySignatureVerifier.Verify(package, expectedServiceIndex);
        }
        catch (ReleaseVerifyException ex)
        {
            Console.WriteLine($"::error::{EscapeAnnotationData(package)}: {EscapeAnnotationData(ex.Message)}");
            return VerificationFailedExitCode;
        }

        Console.WriteLine($"OK {package} repository-signed for {expectedServiceIndex}");
        return 0;
    }

    private static bool TryParseArguments(
        string[] args,
        [NotNullWhen(true)] out string? package,
        [NotNullWhen(true)] out string? expectedServiceIndex,
        [NotNullWhen(false)] out string? error)
    {
        package = null;
        expectedServiceIndex = null;
        error = null;

        if (args.Length == 0 || !string.Equals(args[0], VerifyCommand, StringComparison.Ordinal))
        {
            error = $"expected the '{VerifyCommand}' command";
            return false;
        }

        for (int index = 1; index < args.Length; index += 2)
        {
            if (index + 1 >= args.Length)
            {
                error = $"option '{args[index]}' has no value";
                return false;
            }

            // Taking the last value would let a mangled workflow edit verify a different file.
            switch (args[index])
            {
                case PackageOption:
                    if (package is not null)
                    {
                        error = $"option '{PackageOption}' is given more than once";
                        return false;
                    }

                    package = args[index + 1];
                    break;

                case ServiceIndexOption:
                    if (expectedServiceIndex is not null)
                    {
                        error = $"option '{ServiceIndexOption}' is given more than once";
                        return false;
                    }

                    expectedServiceIndex = args[index + 1];
                    break;

                default:
                    error = $"unknown option '{args[index]}'";
                    return false;
            }
        }

        if (string.IsNullOrWhiteSpace(package))
        {
            error = $"{PackageOption} is required";
            return false;
        }

        if (string.IsNullOrWhiteSpace(expectedServiceIndex))
        {
            error = $"{ServiceIndexOption} is required";
            return false;
        }

        return true;
    }

    private static string EscapeAnnotationData(string value)
    {
        return value
            .Replace("%", "%25", StringComparison.Ordinal)
            .Replace("\r", "%0D", StringComparison.Ordinal)
            .Replace("\n", "%0A", StringComparison.Ordinal);
    }
}
