using System.Text.Json;
using NextUnit.Internal;

namespace NextUnit.Platform;

internal sealed partial class TestRunReport(string? jsonPath, string? htmlPath = null)
{
    private const int MaxFailures = 1000;
    private readonly Lock _gate = new();
    private readonly Lock _publication = new();
    private readonly List<Failure> _failures = [];
    private readonly string? _reportPairId = jsonPath is not null && htmlPath is not null && DiagnosticPolicy.Shared
        ? Guid.NewGuid().ToString("N")
        : null;
    private bool _closed;
    private Exception? _writeError;
    private bool _started;
    private bool _interrupted;
    private StartupFailure? _startupFailure;
    private int _active;
    private int _passed;
    private int _skipped;
    private int _failed;
    private int _errors;

    internal enum StartupFailure { Discovery, Setup }

    public async Task ObserveAsync(Func<Task> run, CancellationToken token, StartupFailure? startupFailure = null)
    {
        lock (_gate)
        {
            _started = true;
            _active++;
            if (!_closed)
            {
                _startupFailure ??= startupFailure;
            }
        }

        var completed = false;
        try
        {
            await run().ConfigureAwait(false);
            completed = !token.IsCancellationRequested;
        }
        finally
        {
            lock (_gate)
            {
                _active--;
                if (!_closed)
                {
                    _interrupted |= !completed;
                }
            }

            // An MTP timeout can exit without closing or disposing the framework.
            if (token.IsCancellationRequested)
            {
                SavePartialReport();
            }
        }
    }

    public void RecordSetupFailure()
    {
        lock (_gate)
        {
            if (!_closed)
            {
                _startupFailure ??= StartupFailure.Setup;
            }
        }
    }

    public void SavePartialReport()
    {
        try
        {
            Complete(sessionFailed: null);
        }
        catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
        {
            Diagnostics.SafeWriteError("Could not save the interrupted test report", ex);
        }
    }

    public void Record(in SharedTestResult result) =>
        RecordCore(result, null, result.Reason, null);

    public void RecordDetailed(in SharedTestResult result, string? exceptionType, string? message, TestMethodMetadata? source) =>
        RecordCore(result, exceptionType, message, source);

    private void RecordCore(in SharedTestResult result, string? exceptionType, string? message, TestMethodMetadata? source)
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            switch (result.Outcome)
            {
                case TestOutcome.Failed:
                    _failed++;
                    break;
                case TestOutcome.Error:
                    _errors++;
                    break;
                case TestOutcome.Skipped:
                    _skipped++;
                    CaptureOther(result, skipped: true);
                    return;
                case TestOutcome.Passed:
                    _passed++;
                    CaptureOther(result, skipped: false);
                    return;
                default:
                    throw new ArgumentOutOfRangeException(nameof(result));
            }

            if (_failures.Count < MaxFailures)
            {
                _failures.Add(Failure.Create(result, exceptionType, message, source));
            }
        }
    }

    private void CaptureOther(in SharedTestResult result, bool skipped)
    {
        if (_others is { Count: < MaxOtherResults })
        {
            // Never present a truncated UID that could accidentally select a different test.
            var id = result.Identity.Uid is { Length: <= MaxOtherUidLength } value ? value : null;
            _others.Add(new OtherResult(id, skipped, result.WasExecuted ? result.Duration.TotalMilliseconds : null));
        }
    }

    public void Complete(bool? sessionFailed)
    {
        lock (_publication)
        {
            if (sessionFailed.HasValue && _writeError is not null)
            {
                throw new IOException("A previous attempt to publish the report failed.", _writeError);
            }

            lock (_gate)
            {
                if (_closed || !_started)
                {
                    return;
                }

                _closed = true;
                _interrupted |= _active != 0;
            }

            try
            {
                Publish(sessionFailed);
            }
            catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
            {
                _writeError = ex;
                throw;
            }
        }
    }

    private void Publish(bool? sessionFailed)
    {
        Exception? first = null;
        if (jsonPath is not null)
        {
            try
            {
                ReportFile.Write(jsonPath, stream => WriteJson(stream, sessionFailed));
            }
            catch (Exception ex) when (htmlPath is not null && !ExceptionHelper.IsCriticalFailure(ex))
            {
                first = ex;
            }
        }

        if (htmlPath is not null)
        {
            try
            {
                ReportFile.Write(htmlPath, stream => WriteHtml(stream, sessionFailed));
            }
            catch (Exception ex) when (first is not null && !ExceptionHelper.IsCriticalFailure(ex))
            {
                throw new AggregateException(first, ex);
            }
        }

        if (first is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(first);
        }
    }

    private void WriteJson(Stream stream, bool? sessionFailed)
    {
        using var writer = new Utf8JsonWriter(stream);
        writer.WriteStartObject();
        writer.WriteNumber("schema", 1);
        writer.WriteBoolean("sharedDiagnostics", DiagnosticPolicy.Shared);
        if (_reportPairId is not null)
        {
            writer.WriteString("reportPairId", _reportPairId);
        }

        writer.WriteBoolean("completed", !_interrupted && _startupFailure is null && sessionFailed == false);
        if (_startupFailure is { } startup)
        {
            writer.WriteString("startupFailure", startup == StartupFailure.Discovery ? "discovery" : "setup");
        }

        if (sessionFailed is { } failed)
        {
            writer.WriteBoolean("sessionFailed", failed);
        }
        else
        {
            writer.WriteNull("sessionFailed");
        }

        writer.WriteStartObject("summary");
        writer.WriteNumber("total", _passed + _skipped + _failed + _errors);
        writer.WriteNumber("passed", _passed);
        writer.WriteNumber("skipped", _skipped);
        writer.WriteNumber("failed", _failed);
        writer.WriteNumber("errors", _errors);
        writer.WriteNumber("omittedFailures", _failed + _errors - _failures.Count);
        writer.WriteEndObject();
        writer.WriteStartArray("failures");
        foreach (var result in _failures)
        {
            result.Write(writer);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private sealed record Failure(
        string Outcome, string ResultUid, string? Uid, SelectionKind Selection,
        string? ExceptionType, string? Message, bool Truncated, string? File, int? Line, double? DurationMs)
    {
        private const int MessageLimit = 4096;

        public static Failure Create(
            in SharedTestResult result, string? exceptionType, string? message, TestMethodMetadata? source)
        {
            var identity = result.Identity;
            var selection = TestSelection.Kind(identity);
            var uid = selection == SelectionKind.Unavailable ? null : identity.DeferredGroupUid ?? identity.Uid;
            var outcome = result.Outcome == TestOutcome.Failed ? "failed" : "error";
            double? duration = result.WasExecuted ? result.Duration.TotalMilliseconds : null;
            var truncated = message is { Length: > MessageLimit };
            if (message is not null && truncated)
            {
                message = message[..(char.IsHighSurrogate(message[MessageLimit - 1]) ? MessageLimit - 1 : MessageLimit)];
            }

            var file = source is { LineNumber: > 0, FilePath: { Length: > 0 } path }
                && path[0] is not ('/' or '\\') && !path.Contains(':')
                && !path.Replace('\\', '/').Split('/').Contains("..") ? path : null;
            return new(outcome, identity.Uid, uid, selection, exceptionType, message, truncated,
                file, file is null ? null : source!.LineNumber - 1, duration);
        }

        public void Write(Utf8JsonWriter writer)
        {
            writer.WriteStartObject();
            writer.WriteString("outcome", Outcome);
            writer.WriteString("resultUid", ResultUid);
            writer.WriteString("uid", Uid);
            TestSelectionList.WriteSelection(writer, Selection);
            writer.WriteString("exceptionType", ExceptionType);
            writer.WriteString("message", Message);
            writer.WriteBoolean("truncated", Truncated);
            if (File is not null && Line is { } line)
            {
                writer.WriteStartObject("location");
                writer.WriteString("file", File);
                writer.WriteNumber("lineStart", line);
                writer.WriteEndObject();
            }

            if (DurationMs is { } duration)
            {
                writer.WriteNumber("durationMs", duration);
            }

            writer.WriteEndObject();
        }
    }
}
