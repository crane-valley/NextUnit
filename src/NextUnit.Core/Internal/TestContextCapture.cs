using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using NextUnit.Core;

namespace NextUnit.Internal;

internal sealed class TestContextCapture : ITestContext
{
    private readonly object _artifactsLock = new();
    private ConcurrentDictionary<string, object?>? _stateBag;
    private List<Artifact>? _artifacts;
    private readonly CancellationToken _attemptToken;
    private CancellationToken _disposalToken;
    private bool _disposing;

    public TestContextCapture(
        string testName,
        string className,
        string assemblyName,
        string fullyQualifiedName,
        IReadOnlyList<string> categories,
        IReadOnlyList<string> tags,
        object?[]? arguments,
        int? timeoutMs,
        int? repeatIndex,
        int retryAttempt,
        CancellationToken cancellationToken,
        ITestOutput output)
    {
        TestName = testName;
        ClassName = className;
        AssemblyName = assemblyName;
        FullyQualifiedName = fullyQualifiedName;
        Categories = categories;
        Tags = tags;
        Arguments = arguments;
        TimeoutMs = timeoutMs;
        RepeatIndex = repeatIndex;
        RetryAttempt = retryAttempt;
        _attemptToken = cancellationToken;
        Output = output;
    }

    public string TestName { get; }

    public string ClassName { get; }

    public string AssemblyName { get; }

    public string FullyQualifiedName { get; }

    public IReadOnlyList<string> Categories { get; }

    public IReadOnlyList<string> Tags { get; }

    public object?[]? Arguments { get; }

    public int? TimeoutMs { get; }

    public int? RepeatIndex { get; }

    public int RetryAttempt { get; }

    public CancellationToken CancellationToken =>
        Volatile.Read(ref _disposing) ? _disposalToken : _attemptToken;

    internal void BeginDisposal(CancellationToken runToken)
    {
        // Earlier registrations belong to the body and must not fire against a half-disposed instance.
        _disposalToken = _attemptToken.IsCancellationRequested && !runToken.IsCancellationRequested ? _attemptToken : runToken;
        Volatile.Write(ref _disposing, true);
    }

    public ITestOutput Output { get; }

    public IDictionary<string, object?> StateBag =>
        System.Threading.LazyInitializer.EnsureInitialized(ref _stateBag, static () => new ConcurrentDictionary<string, object?>());

    public IReadOnlyList<Artifact> Artifacts
    {
        get
        {
            lock (_artifactsLock)
            {
                return _artifacts is null ? Array.Empty<Artifact>() : _artifacts.ToArray();
            }
        }
    }

    public void AttachArtifact(string filePath, string? description = null)
    {
        AttachArtifact(new Artifact { FilePath = filePath, Description = description });
    }

    public void AttachArtifact(Artifact artifact)
    {
        if (!File.Exists(artifact.FilePath))
        {
            throw new FileNotFoundException("Artifact file not found", artifact.FilePath);
        }

        var resolved = new Artifact
        {
            FilePath = Path.GetFullPath(artifact.FilePath),
            Description = artifact.Description,
            MimeType = artifact.MimeType ?? GetMimeType(artifact.FilePath)
        };

        lock (_artifactsLock)
        {
            (_artifacts ??= new List<Artifact>()).Add(resolved);
        }
    }

    private static readonly Dictionary<string, string> _mimeTypeMappings = new(StringComparer.OrdinalIgnoreCase)
    {
        { ".txt", "text/plain" },
        { ".log", "text/plain" },
        { ".html", "text/html" },
        { ".htm", "text/html" },
        { ".json", "application/json" },
        { ".xml", "application/xml" },
        { ".png", "image/png" },
        { ".jpg", "image/jpeg" },
        { ".jpeg", "image/jpeg" },
        { ".gif", "image/gif" },
        { ".bmp", "image/bmp" },
        { ".webp", "image/webp" },
        { ".svg", "image/svg+xml" },
        { ".mp4", "video/mp4" },
        { ".webm", "video/webm" },
        { ".pdf", "application/pdf" },
        { ".zip", "application/zip" },
    };

    private static string GetMimeType(string filePath)
    {
        var ext = Path.GetExtension(filePath);
        return _mimeTypeMappings.TryGetValue(ext, out var mimeType)
            ? mimeType
            : "application/octet-stream";
    }
}

internal sealed class NullTestContext : ITestContext
{
    public static readonly NullTestContext Instance = new();

    private static readonly IReadOnlyList<string> _emptyStringList = Array.Empty<string>();
    private static readonly IReadOnlyList<Artifact> _emptyArtifactList = Array.Empty<Artifact>();
    private static readonly IDictionary<string, object?> _emptyStateBag =
        new ReadOnlyDictionary<string, object?>(new Dictionary<string, object?>());

    private NullTestContext() { }

    public string TestName => "";

    public string ClassName => "";

    public string AssemblyName => "";

    public string FullyQualifiedName => "";

    public IReadOnlyList<string> Categories => _emptyStringList;

    public IReadOnlyList<string> Tags => _emptyStringList;

    public object?[]? Arguments => null;

    public int? TimeoutMs => null;

    public int? RepeatIndex => null;

    public int RetryAttempt => 1;

    public CancellationToken CancellationToken => CancellationToken.None;

    public ITestOutput Output => NullTestOutput.Instance;

    public IDictionary<string, object?> StateBag => _emptyStateBag;

    public IReadOnlyList<Artifact> Artifacts => _emptyArtifactList;

    public void AttachArtifact(string filePath, string? description = null)
    {
    }

    public void AttachArtifact(Artifact artifact)
    {
    }
}
