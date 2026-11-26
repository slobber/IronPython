using IronPython.Benchmarks;
using IronPython.Compiler;
using IronPython.Hosting;
using IronPython.Runtime;

using Microsoft.Scripting;
using Microsoft.Scripting.Hosting;
using Microsoft.Scripting.Hosting.Providers;
using Microsoft.Scripting.Runtime;

internal static class CorpusSmoke {
    public static int Run() {
        IReadOnlyDictionary<string, string> corpus = CorpusRepository.LoadPython34Corpus();
        PythonContext pythonContext =
            (PythonContext)HostingHelpers.GetLanguageContext(Python.CreateEngine());

        foreach ((string name, string source) in corpus.OrderBy(pair => pair.Key, StringComparer.Ordinal)) {
            SourceUnit sourceUnit = pythonContext.CreateSnippet(source, name, SourceCodeKind.File);
            var options = new PythonCompilerOptions(ModuleOptions.ExecOrEvalCode);
            var context = new CompilerContext(sourceUnit, options, ErrorSink.Null);
            using Parser parser = Parser.CreateParser(context, new PythonOptions());
            parser.ParseFile(makeModule: true);
            Console.WriteLine($"{name}: {source.Length:N0} chars");
        }
        return 0;
    }
}
