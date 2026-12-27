using System.Text.Json;
using Microsoft.Testing.Platform.Extensions.Messages;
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

    public void Record(TestCaseDescriptor test, IProperty state, TestResultDetails details, string? message)
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            switch (state)
            {
                case FailedTestNodeStateProperty failed:
                    _failed++;
                    Capture(test, "failed", failed.Exception, message, details);
                    break;
                case ErrorTestNodeStateProperty error:
                    _errors++;
                    Capture(test, "error", error.Exception, message, details);
                    break;
                case SkippedTestNodeStateProperty:
                    _skipped++;
                    CaptureOther(test, details, skipped: true);
                    break;
                case PassedTestNodeStateProperty:
                    _passed++;
                    CaptureOther(test, details, skipped: false);
                    break;
            }
        }
    }

    private void CaptureOther(TestCaseDescriptor test, TestResultDetails details, bool skipped)
    {
        if (_others is { Count: < MaxOtherResults })
        {
            // Never present a truncated UID that could accidentally select a different test.
            var id = test.Id.Value is { Length: <= MaxOtherUidLength } value ? value : null;
            _others.Add(new OtherResult(id, skipped, details.WasExecuted ? details.Duration.TotalMilliseconds : null));
        }
    }

    private void Capture(TestCaseDescriptor test, string outcome, Exception? error, string? message, TestResultDetails details)
    {
        if (_failures.Count < MaxFailures)
        {
            _failures.Add(Failure.Create(test, outcome, error, message, details));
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

        public static Failure Create(TestCaseDescriptor test, string outcome, Exception? error, string? message, TestResultDetails details)
        {
            var selection = TestSelection.Kind(test);
            var uid = selection == SelectionKind.Unavailable ? null : test.DeferredGroupUid ?? test.Id.Value;
            double? duration = details.WasExecuted ? details.Duration.TotalMilliseconds : null;
            if (DiagnosticPolicy.Shared)
            {
                return new(outcome, test.Id.Value, uid, selection, null, DiagnosticPolicy.Omitted, false, null, null, duration);
            }

            var truncated = message is { Length: > MessageLimit };
            if (message is not null && truncated)
            {
                message = message[..(char.IsHighSurrogate(message[MessageLimit - 1]) ? MessageLimit - 1 : MessageLimit)];
            }

            var source = test.MethodMetadata;
            var file = source is { LineNumber: > 0, FilePath: { Length: > 0 } path }
                && path[0] is not ('/' or '\\') && !path.Contains(':')
                && !path.Replace('\\', '/').Split('/').Contains("..") ? path : null;
            return new(outcome, test.Id.Value, uid, selection, error?.GetType().FullName, message, truncated,
                file, file is null ? null : source!.LineNumber - 1, duration);
        }

        public void Write(Utf8JsonWriter writer)
        {
            writer.WriteStartObject();
            writer.WriteString("outcome", Outcome);
            writer.WriteString("resultUid", ResultUid);
            writer.WriteString("uid", Uid);
            writer.WriteString("selection", Selection switch
            {
                SelectionKind.Test => "test",
                SelectionKind.KeyedRow => "keyed",
                SelectionKind.Position => "position",
                SelectionKind.DeferredGroup => "deferredGroup",
                _ => "unavailable"
            });
            writer.WriteBoolean("replayable", Selection is SelectionKind.Test or SelectionKind.KeyedRow);
            writer.WriteBoolean("positionDependent", Selection == SelectionKind.Position);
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
