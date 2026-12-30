using System.Text.Json;
using NextUnit.Internal;

namespace NextUnit.Platform;

internal sealed class TestSelectionList(string path)
{
    private readonly record struct Entry(string Uid, SelectionKind Kind, bool Skipped);

    private Entry[]? _cases;
    private int _requests;

    // Count attempts because an interrupted second request may already have published nodes.
    public void BeginDiscovery() => Interlocked.Increment(ref _requests);

    public void Record(IReadOnlyList<TestCaseDescriptor> cases, CancellationToken cancellationToken = default)
    {
        // Saving can outlive discovery. Keep only the fields written to the selection list.
        var entries = new Entry[cases.Count];
        for (var i = 0; i < entries.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var test = cases[i];
            entries[i] = new Entry(test.Id.Value, TestSelection.Kind(test), test.IsSkipped);
        }
        Volatile.Write(ref _cases, entries);
    }

    public void Save(CancellationToken cancellationToken)
    {
        var requests = Volatile.Read(ref _requests);
        var cases = Interlocked.Exchange(ref _cases, null);
        if (requests == 1 && cases is null)
        {
            // Discovery already failed or was canceled. Preserve the original failure.
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (requests != 1 || cases is null)
        {
            throw new InvalidOperationException("A selection list requires exactly one completed discovery request.");
        }

        ReportFile.Write(path, stream =>
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            using var writer = new Utf8JsonWriter(stream);
            writer.WriteStartObject();
            writer.WriteNumber("schema", 1);
            writer.WriteBoolean("sharedDiagnostics", DiagnosticPolicy.Shared);
            writer.WriteStartArray("tests");
            foreach (var test in cases)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var uid = test.Uid;
                if (!TestSelection.IsUsableUid(uid) || !seen.Add(uid))
                {
                    throw new InvalidOperationException($"Invalid or duplicate discovery UID at zero-based index {seen.Count}.");
                }

                var kind = test.Kind;
                writer.WriteStartObject();
                writer.WriteString("uid", uid);
                WriteSelection(writer, kind, test.Skipped);
                writer.WriteBoolean("skipped", test.Skipped);
                writer.WriteBoolean("runtimeRequired", kind == SelectionKind.DeferredGroup);
                writer.WriteEndObject();
                if (writer.BytesPending >= 16 * 1024)
                {
                    writer.Flush();
                }
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
            cancellationToken.ThrowIfCancellationRequested();
        });
    }

    public static void WriteSelection(Utf8JsonWriter writer, SelectionKind kind, bool skipped = false)
    {
        writer.WriteString("selection", kind switch
        {
            SelectionKind.Test => "test",
            SelectionKind.KeyedRow => "keyed",
            SelectionKind.Position => "position",
            SelectionKind.DeferredGroup => "deferredGroup",
            _ => "unavailable"
        });
        writer.WriteBoolean("replayable", !skipped && kind is SelectionKind.Test or SelectionKind.KeyedRow);
        writer.WriteBoolean("positionDependent", kind == SelectionKind.Position);
    }
}
