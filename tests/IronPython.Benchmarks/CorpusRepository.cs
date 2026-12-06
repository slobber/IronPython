using System.Diagnostics;
using System.Text;

namespace IronPython.Benchmarks;

internal static class CorpusRepository {
    private static readonly (string Name, string TagPath)[] PinnedPython34Files = [
        ("argparse.py", "Src/StdLib/Lib/argparse.py"),
        ("collections.py", "Src/StdLib/Lib/collections/__init__.py"),
        ("inspect.py", "Src/StdLib/Lib/inspect.py"),
        ("json_encoder.py", "Src/StdLib/Lib/json/encoder.py"),
        ("textwrap.py", "Src/StdLib/Lib/textwrap.py"),
        ("typing.py", "Src/StdLib/Lib/typing.py"),
    ];

    internal const string Python34Tag = "v3.4.2";

    internal static string RepositoryRoot { get; } = FindRepositoryRoot();

    internal static IReadOnlyDictionary<string, string> LoadPython34Corpus() {
        var corpus = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach ((string name, string tagPath) in PinnedPython34Files) {
            corpus[name] = GitShow($"{Python34Tag}:{tagPath}");
        }

        corpus["all_syntax.py"] = File.ReadAllText(
            Path.Combine(RepositoryRoot, "tests", "IronPython.Benchmarks", "Corpus", "all_syntax.py"),
            Encoding.UTF8);

        return corpus;
    }

    private static string GitShow(string objectName) {
        var startInfo = new ProcessStartInfo {
            FileName = "git",
            WorkingDirectory = RepositoryRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("show");
        startInfo.ArgumentList.Add(objectName);

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start git.");
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();

        if (process.ExitCode != 0) {
            throw new InvalidOperationException($"git show {objectName} failed: {error}");
        }

        return output;
    }

    private static string FindRepositoryRoot() {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null) {
            if (File.Exists(Path.Combine(directory.FullName, "IronPython.slnx"))) {
                return directory.FullName;
            }
            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate the IronPython repository root.");
    }
}
