using System.Diagnostics;
using System.Globalization;

namespace IronPython.Benchmarks;

internal static class ColdStartRunner {
    public static int Run(string[] args) {
        string command = "pass";
        int samples = 30;
        int warmups = 5;

        for (int i = 0; i < args.Length; i++) {
            switch (args[i]) {
                case "--command":
                    command = args[++i];
                    break;
                case "--samples":
                    samples = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--warmup":
                    warmups = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                default:
                    Console.Error.WriteLine($"Unknown argument: {args[i]}");
                    return 2;
            }
        }

        string ipyPath = FindIpyAssembly();
        for (int i = 0; i < warmups; i++) {
            RunOnce(ipyPath, command);
        }

        var elapsed = new long[samples];
        for (int i = 0; i < samples; i++) {
            elapsed[i] = RunOnce(ipyPath, command);
        }

        Array.Sort(elapsed);
        Console.WriteLine($"ipy: {ipyPath}");
        Console.WriteLine($"command: {command}");
        Console.WriteLine($"samples: {samples}");
        Console.WriteLine($"p50_ms: {ToMilliseconds(Percentile(elapsed, 0.50)):F3}");
        Console.WriteLine($"p95_ms: {ToMilliseconds(Percentile(elapsed, 0.95)):F3}");
        Console.WriteLine($"mean_ms: {ToMilliseconds(elapsed.Average()):F3}");
        Console.WriteLine($"min_ms: {ToMilliseconds(elapsed[0]):F3}");
        Console.WriteLine($"max_ms: {ToMilliseconds(elapsed[^1]):F3}");
        return 0;
    }

    private static long RunOnce(string ipyPath, string command) {
        var startInfo = new ProcessStartInfo {
            FileName = FindDotNetHost(),
            WorkingDirectory = CorpusRepository.RepositoryRoot,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add(ipyPath);
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add(command);

        long start = Stopwatch.GetTimestamp();
        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start IronPython.");
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        long elapsed = Stopwatch.GetTimestamp() - start;

        if (process.ExitCode != 0) {
            throw new InvalidOperationException(
                $"IronPython exited with {process.ExitCode}.{Environment.NewLine}{output}{error}");
        }

        return elapsed;
    }

    private static long Percentile(long[] sortedValues, double percentile) {
        int index = (int)Math.Ceiling(percentile * sortedValues.Length) - 1;
        return sortedValues[Math.Clamp(index, 0, sortedValues.Length - 1)];
    }

    private static double ToMilliseconds(double timestampTicks) =>
        timestampTicks * 1_000d / Stopwatch.Frequency;

    private static string FindIpyAssembly() {
        string[] candidates = [
            Path.Combine(AppContext.BaseDirectory, "ipy.dll"),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "bin", "Release", "net10.0", "ipy.dll"),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "bin", "Release", "ipy.dll"),
        ];

        foreach (string candidate in candidates) {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(fullPath) && File.Exists(Path.ChangeExtension(fullPath, ".runtimeconfig.json"))) {
                return fullPath;
            }
        }

        throw new FileNotFoundException(
            "Could not locate ipy.dll with its runtimeconfig.json. Build IronPython.Console first.");
    }

    private static string FindDotNetHost() =>
        Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
}
