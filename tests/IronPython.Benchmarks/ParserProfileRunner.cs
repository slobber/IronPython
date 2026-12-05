using System.Diagnostics;

using IronPython.Compiler;
using IronPython.Hosting;
using IronPython.Runtime;

using Microsoft.Scripting;
using Microsoft.Scripting.Hosting.Providers;
using Microsoft.Scripting.Runtime;

namespace IronPython.Benchmarks;

internal static class ParserProfileRunner {
    public static int Run(string[] args) {
        string corpusName = args.Length == 0 ? "all_syntax.py" : args[0];
        int iterations = args.Length < 2
            ? 1_000
            : int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture);

        IReadOnlyDictionary<string, string> corpus =
            CorpusRepository.LoadPython34Corpus();
        if (!corpus.TryGetValue(corpusName, out string? source)) {
            Console.Error.WriteLine($"Unknown corpus file: {corpusName}");
            return 2;
        }

        PythonContext pythonContext =
            (PythonContext)HostingHelpers.GetLanguageContext(
                Python.CreateEngine());
        var parserOptions = new PythonOptions();
        SourceUnit sourceUnit = pythonContext.CreateSnippet(
            source,
            corpusName,
            SourceCodeKind.File);

        for (int i = 0; i < Math.Min(iterations, 10); i++) {
            Parse(sourceUnit, parserOptions);
        }

        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < iterations; i++) {
            Parse(sourceUnit, parserOptions);
        }
        double elapsedMs =
            Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        Console.WriteLine(
            $"{corpusName}: {iterations} parses in {elapsedMs:F1} ms " +
            $"({elapsedMs / iterations:F3} ms/op)");
        return 0;
    }

    private static void Parse(
        SourceUnit sourceUnit,
        PythonOptions parserOptions) {
        var options =
            new PythonCompilerOptions(ModuleOptions.ExecOrEvalCode);
        var context = new CompilerContext(
            sourceUnit,
            options,
            ErrorSink.Null);
        using Parser parser = Parser.CreateParser(
            context,
            parserOptions);
        parser.ParseFile(makeModule: true);
    }
}
