using Microsoft.VisualStudio.TestPlatform.ObjectModel.Logging;
using NextUnit.Internal;

namespace NextUnit.TestAdapter;

internal static class AdapterDiagnostics
{
    // No message means it is not a managed test assembly, which is normal for files that VSTest passes in.
    public static void ReportAssemblyLoadFailure(
        IMessageLogger logger,
        string source,
        AssemblyLoadResult loadResult)
    {
        if (loadResult.ErrorMessage is null)
        {
            return;
        }

        logger.SendMessage(
            TestMessageLevel.Warning,
            DiagnosticPolicy.Shared
                ? "NextUnit: Could not load assembly. " + DiagnosticPolicy.Omitted
                : $"NextUnit: Could not load assembly {source} ({loadResult.ErrorCategory}): {loadResult.ErrorMessage}");
    }

    public static void ReportSourceFailure(
        IMessageLogger logger,
        string operation,
        string source,
        Exception exception)
    {
        logger.SendMessage(
            TestMessageLevel.Error,
            DiagnosticPolicy.Shared
                ? $"NextUnit: Error {operation}. {DiagnosticPolicy.Omitted}"
                : $"NextUnit: Error {operation} in {source}: {exception.GetType().FullName}: {Diagnostics.Describe(exception)}");
    }

    // Not thrown, because the tests have already run and their results must not be lost.
    public static void ReportSharedInstanceDisposalFailure(IMessageLogger logger, Exception exception)
    {
        logger.SendMessage(
            TestMessageLevel.Error,
            DiagnosticPolicy.Shared
                ? "NextUnit: Error disposing shared data source instances. " + DiagnosticPolicy.Omitted
                : $"NextUnit: Error disposing shared data source instances: {exception.GetType().FullName}: {Diagnostics.Describe(exception)}");
    }
}
