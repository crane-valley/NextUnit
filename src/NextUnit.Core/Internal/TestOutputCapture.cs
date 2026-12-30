using System.Globalization;
using System.Text;
using NextUnit.Core;

namespace NextUnit.Internal;

internal class TestOutputCapture : ITestOutput
{
    private const string LimitVariable = "NEXTUNIT_MAX_OUTPUT_CHARS";
    private StringBuilder? _buffer;

    public static TestOutputCapture Create(int limit) => Create(limit, DiagnosticPolicy.Shared);

    internal static TestOutputCapture Create(int limit, bool shared)
    {
        if (shared)
        {
            return new DiscardedOutput();
        }

        return limit == int.MaxValue ? new TestOutputCapture() : new LimitedOutput(limit);
    }

    public static int ResolveLimit()
    {
        var value = Environment.GetEnvironmentVariable(LimitVariable);
        if (string.IsNullOrEmpty(value))
        {
            return int.MaxValue;
        }
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var limit))
        {
            return limit;
        }
        throw new InvalidOperationException($"{LimitVariable} must be a non-negative 32-bit integer.");
    }

    public string GetOutput()
    {
        var buffer = Volatile.Read(ref _buffer);
        if (buffer is null)
        {
            return string.Empty;
        }

        lock (buffer)
        {
            return buffer.ToString();
        }
    }

    public virtual void WriteLine(string message) => WriteFrameworkLine(message);

    private sealed class LimitedOutput(int maxCharacters) : TestOutputCapture
    {
        private int _remaining = maxCharacters;
        private bool _discard = maxCharacters == 0;

        public override void WriteLine(string message)
        {
            if (Volatile.Read(ref _discard))
            {
                return;
            }

            var buffer = GetOrCreateBuffer();
            lock (buffer)
            {
                if (_discard)
                {
                    return;
                }

                var text = message.AsSpan();
                if (text.Length <= _remaining - Environment.NewLine.Length)
                {
                    buffer.AppendLine(message);
                    _remaining -= text.Length + Environment.NewLine.Length;
                    return;
                }

                // Keep complete UTF-16 pairs and CRLFs. The marker starts on its own line.
                var take = Math.Min(text.Length, _remaining);
                if (take > 0 && take < text.Length &&
                    (char.IsSurrogatePair(text[take - 1], text[take]) ||
                        (text[take - 1] == '\r' && text[take] == '\n')))
                {
                    take--;
                }
                if (take > 0)
                {
                    buffer.Append(text[..take]).AppendLine();
                }
                buffer.AppendLine("[NextUnit] Test output truncated.");
                Volatile.Write(ref _discard, true);
            }
        }
    }

    // A zero quota alone would still keep the retry summary and allocate a buffer.
    private sealed class DiscardedOutput : TestOutputCapture
    {
        internal override void WriteFrameworkLine(string message) { }
    }

    internal virtual void WriteFrameworkLine(string message)
    {
        var buffer = GetOrCreateBuffer();
        lock (buffer)
        {
            buffer.AppendLine(message);
        }
    }

    public void WriteLine(string format, params object?[] args)
    {
        WriteLine(string.Format(format, args));
    }

    private StringBuilder GetOrCreateBuffer()
    {
        var buffer = Volatile.Read(ref _buffer);
        if (buffer is not null)
        {
            return buffer;
        }

        var created = new StringBuilder();
        return Interlocked.CompareExchange(ref _buffer, created, null) ?? created;
    }
}

internal sealed class NullTestOutput : ITestOutput
{
    public static readonly NullTestOutput Instance = new();

    private NullTestOutput() { }

    public void WriteLine(string message)
    {
    }

    public void WriteLine(string format, params object?[] args)
    {
    }
}
