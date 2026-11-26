using BenchmarkDotNet.Attributes;

using IronPython.Hosting;

using Microsoft.Scripting;
using Microsoft.Scripting.Hosting;

namespace IronPython.Benchmarks;

[MemoryDiagnoser]
[CategoriesColumn]
public class CompilationBenchmarks {
    private ScriptSource _allSyntax = null!;
    private ScriptSource _argparse = null!;

    [GlobalSetup]
    public void Setup() {
        ScriptEngine engine = Python.CreateEngine();
        IReadOnlyDictionary<string, string> corpus = CorpusRepository.LoadPython34Corpus();
        _allSyntax = engine.CreateScriptSourceFromString(
            corpus["all_syntax.py"],
            "all_syntax.py",
            SourceCodeKind.File);
        _argparse = engine.CreateScriptSourceFromString(
            corpus["argparse.py"],
            "argparse.py",
            SourceCodeKind.File);
    }

    [Benchmark]
    [BenchmarkCategory("Compile")]
    public CompiledCode CompileAllSyntax() => _allSyntax.Compile()!;

    [Benchmark]
    [BenchmarkCategory("Compile")]
    public CompiledCode CompileArgparse() => _argparse.Compile()!;
}
