using Microsoft.VisualStudio.TestPlatform.ObjectModel.Logging;
using NextUnit.Internal;

namespace NextUnit.TestAdapter;

internal static class SharedInstanceCleanup
{
    // Reported, not thrown: the results already exist and must not be lost.
    public static void Run(IMessageLogger logger, SharedInstanceStore store)
    {
        try
        {
            store.DisposeAll();
        }
        // The store reports several failures as one AggregateException, which can hide a critical one.
        catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
        {
            AdapterDiagnostics.ReportSharedInstanceDisposalFailure(logger, ex);
        }
    }
}
