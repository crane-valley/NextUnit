using System.Runtime.InteropServices;
using BenchmarkDotNet.Attributes;
using BenchmarkSupport;

namespace Tests.Benchmark;

[BenchmarkCategory("Runtime")]
public class RuntimeBenchmarks : BenchmarkBase
{
    private static readonly HashSet<string> _validRuntimeIdentifiers = new HashSet<string>
    {
        "win-x64", "win-x86", "win-arm64",
        "linux-x64", "linux-arm64", "linux-arm",
        "osx-x64", "osx-arm64"
    };

    private string _nextUnitAotPath = "";
    private string _tUnitAotPath = "";
    private string? _nextUnitPath;
    private string? _tUnitPath;
    private string? _nunitPath;
    private string? _msTestPath;
    private string? _xUnitPath;

    [GlobalSetup]
    public async Task SetupAsync()
    {
        // Validate and cache executable paths
        var exeName = GetExecutableFileName();

        // Regular builds
        _nextUnitPath = GetExecutablePath("NEXTUNIT", exeName);
        _tUnitPath = GetExecutablePath("TUNIT", exeName);
        _nunitPath = GetExecutablePath("NUNIT", exeName);
        _msTestPath = GetExecutablePath("MSTEST", exeName);
        _xUnitPath = GetExecutablePath("XUNIT", exeName);

        // Incremental builds prevent stale binaries from being measured after package or source changes.
        await BuildExecutableAsync("NEXTUNIT", _nextUnitPath);
        await BuildExecutableAsync("TUNIT", _tUnitPath);
        await BuildExecutableAsync("NUNIT", _nunitPath);
        await BuildExecutableAsync("MSTEST", _msTestPath);
        await BuildExecutableAsync("XUNIT", _xUnitPath);

        await RunTestProcessAsync(_nextUnitPath);
        await RunTestProcessAsync(_tUnitPath);
        await RunTestProcessAsync(_nunitPath);
        await RunTestProcessAsync(_msTestPath);
        await RunTestProcessAsync(_xUnitPath);

        if (!IncludeAot)
        {
            return;
        }

        var rid = GetRuntimeIdentifier();
        _nextUnitAotPath = GetAotExecutablePath("NEXTUNIT", rid, exeName);
        _tUnitAotPath = GetAotExecutablePath("TUNIT", rid, exeName);
        foreach (var (framework, executablePath) in new[]
        {
            ("NEXTUNIT", _nextUnitAotPath),
            ("TUNIT", _tUnitAotPath)
        })
        {
            await BuildAotAsync(framework, executablePath, rid);
            await RunTestProcessAsync(executablePath);
        }
    }

    internal static bool IncludeAot => string.Equals(
        Environment.GetEnvironmentVariable("AUTOBUILD_AOT"), "true", StringComparison.OrdinalIgnoreCase);

    private string GetRuntimeIdentifier()
    {
        // Determine the runtime identifier based on the current platform
        string rid;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            rid = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X64 => "win-x64",
                Architecture.Arm64 => "win-arm64",
                Architecture.X86 => "win-x86",
                _ => throw new PlatformNotSupportedException($"Unsupported Windows architecture: {RuntimeInformation.ProcessArchitecture}")
            };
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            rid = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X64 => "linux-x64",
                Architecture.Arm64 => "linux-arm64",
                Architecture.Arm => "linux-arm",
                _ => throw new PlatformNotSupportedException($"Unsupported Linux architecture: {RuntimeInformation.ProcessArchitecture}")
            };
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            rid = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X64 => "osx-x64",
                Architecture.Arm64 => "osx-arm64",
                _ => throw new PlatformNotSupportedException($"Unsupported macOS architecture: {RuntimeInformation.ProcessArchitecture}")
            };
        }
        else
        {
            throw new PlatformNotSupportedException($"Unsupported operating system: {RuntimeInformation.OSDescription}");
        }

        // Validate against whitelist as an extra safety measure
        if (!_validRuntimeIdentifiers.Contains(rid))
        {
            throw new PlatformNotSupportedException($"Runtime identifier '{rid}' is not in the validated whitelist.");
        }

        return rid;
    }

    private string GetExecutablePath(string framework, string exeName)
    {
        ValidateExecutableName(exeName);
        var binPath = Path.Join(UnifiedPath, "bin", $"Release-{framework}", Framework);
        return Path.Join(binPath, exeName);
    }

    private static string GetAotExecutablePath(string framework, string rid, string exeName)
    {
        ValidateExecutableName(exeName);
        var publishPath = Path.Join(UnifiedPath, "bin", $"Release-{framework}", Framework, rid, "publish");
        return Path.Join(publishPath, exeName);
    }

    private static void ValidateExecutableName(string exeName)
    {
        if (exeName.IndexOfAny(Path.GetInvalidFileNameChars()) != -1 ||
            exeName.Contains(Path.DirectorySeparatorChar) ||
            exeName.Contains(Path.AltDirectorySeparatorChar))
        {
            throw new ArgumentException($"Invalid exeName value: '{exeName}'. Only a simple filename is allowed.");
        }
    }

    private async Task BuildExecutableAsync(string framework, string executablePath)
    {
        Console.WriteLine($"Building {framework} executable at {executablePath}...");

        var exitCode = await RunDotNetAsync(
            "build",
            "-c",
            "Release",
            $"-p:TestFramework={framework}",
            "--framework",
            Framework,
            "--verbosity",
            "quiet");
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"{framework} build failed with exit code {exitCode}.");
        }

        if (!File.Exists(executablePath))
        {
            throw new InvalidOperationException($"{framework} executable not found at {executablePath} after build.");
        }
    }

    private static async Task BuildAotAsync(string framework, string executablePath, string rid)
    {
        Console.WriteLine($"Building {framework} Native AOT executable...");

        var exitCode = await RunDotNetAsync(
            "publish",
            "-c",
            "Release",
            $"-p:TestFramework={framework}",
            "-p:Aot=true",
            "-r",
            rid,
            "--framework",
            Framework,
            "--verbosity",
            "quiet");
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"{framework} AOT publish failed with exit code {exitCode}.");
        }
        else if (!File.Exists(executablePath))
        {
            throw new InvalidOperationException($"{framework} AOT executable not found at {executablePath} after publish.");
        }
    }

    private static async Task<int> RunDotNetAsync(params string[] arguments)
    {
        var startInfo = new System.Diagnostics.ProcessStartInfo("dotnet")
        {
            WorkingDirectory = UnifiedPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = System.Diagnostics.Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start dotnet.");
        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();

        await process.WaitForExitAsync();
        Console.Write(await standardOutput);
        Console.Error.Write(await standardError);
        return process.ExitCode;
    }

    private static async Task RunTestProcessAsync(string executablePath)
    {
        var startInfo = new System.Diagnostics.ProcessStartInfo(executablePath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("--no-progress");
        startInfo.ArgumentList.Add("--no-ansi");
        TestRunSummary.Configure(startInfo);

        using var process = System.Diagnostics.Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start {executablePath}.");
        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();

        await process.WaitForExitAsync();
        var output = await standardOutput;
        var error = await standardError;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Test process exited with code {process.ExitCode}: {executablePath}{Environment.NewLine}{output}{error}");
        }

        TestRunSummary.Verify(output, 127);
    }

    [Benchmark]
    [BenchmarkCategory("Runtime", "AOT")]
    public async Task NextUnitAOTAsync()
    {
        await RunTestProcessAsync(_nextUnitAotPath);
    }

    [Benchmark]
    [BenchmarkCategory("Runtime", "AOT")]
    public async Task TUnitAOTAsync()
    {
        await RunTestProcessAsync(_tUnitAotPath);
    }

    [Benchmark(Baseline = true)]
    public async Task NextUnitAsync()
    {
        await RunTestProcessAsync(_nextUnitPath!);
    }

    [Benchmark]
    public async Task TUnitAsync()
    {
        await RunTestProcessAsync(_tUnitPath!);
    }

    [Benchmark]
    public async Task NUnitAsync()
    {
        await RunTestProcessAsync(_nunitPath!);
    }

    [Benchmark]
    public async Task MSTestAsync()
    {
        await RunTestProcessAsync(_msTestPath!);
    }

    [Benchmark]
    public async Task XUnitAsync()
    {
        await RunTestProcessAsync(_xUnitPath!);
    }
}
