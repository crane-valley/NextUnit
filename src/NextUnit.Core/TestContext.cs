namespace NextUnit.Core;

/// <summary>
/// Provides static access to the current test context via async-local storage.
/// The context is automatically set by the test execution engine during test execution.
/// </summary>
public static class TestContext
{
    private static readonly AsyncLocal<Scope?> _current = new();

    internal sealed class Scope(ITestContext context) : IDisposable
    {
        private ITestContext? _context = context;

        public ITestContext? Value => Volatile.Read(ref _context);

        // Child tasks inherit the holder. Clearing only the parent's AsyncLocal leaves them live.
        public void Dispose() => Volatile.Write(ref _context, null);
    }

    /// <summary>
    /// Gets the current test context for the executing test, or <c>null</c> if called outside a test execution context.
    /// </summary>
    /// <remarks>
    /// This property uses AsyncLocal storage, ensuring proper isolation in parallel test execution.
    /// The value is automatically set by the test execution engine before test execution and cleared afterward.
    /// </remarks>
    public static ITestContext? Current => _current.Value?.Value;

    /// <summary>
    /// Sets the current test context. This method is intended for internal use by the test execution engine.
    /// </summary>
    /// <param name="context">The context for one attempt.</param>
    internal static Scope Enter(ITestContext context) => _current.Value = new Scope(context);
}
