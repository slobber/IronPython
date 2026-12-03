using BenchmarkDotNet.Attributes;

using IronPython.Hosting;

using Microsoft.Scripting;
using Microsoft.Scripting.Hosting;

namespace IronPython.Benchmarks;

[MemoryDiagnoser]
[CategoriesColumn]
public class PublicApiBenchmarks {
    private const string FunctionCallWorkload = """
        def increment(value):
            return value + 1

        total = 0
        for value in range(200_000):
            total = increment(total)
        """;

    private CompiledCode _astParse = null!;
    private CompiledCode _compile = null!;
    private ScriptScope _scope = null!;
    private CompiledCode _workload = null!;

    [GlobalSetup]
    public void Setup() {
        ScriptEngine engine = Python.CreateEngine();
        engine.SetSearchPaths(
            new[] {
                Path.Combine(
                    CorpusRepository.RepositoryRoot,
                    "src",
                    "core",
                    "IronPython.StdLib",
                    "lib"),
                Path.Combine(
                    CorpusRepository.RepositoryRoot,
                    "src",
                    "core",
                    "IronPython",
                    "Lib"),
            });
        _scope = engine.CreateScope();
        _scope.SetVariable(
            "source",
            CorpusRepository.LoadPython34Corpus()["argparse.py"]);

        _astParse = Compile(
            engine,
            "public_ast_parse.py",
            "import ast\n"
                + "tree = ast.parse(source, 'argparse.py')");
        _compile = Compile(
            engine,
            "public_compile.py",
            "code = compile(source, 'argparse.py', 'exec')");
        _workload = Compile(
            engine,
            "public_workload.py",
            FunctionCallWorkload);
    }

    [Benchmark]
    [BenchmarkCategory("PublicApi")]
    public void AstParseArgparse() => _astParse.Execute(_scope);

    [Benchmark]
    [BenchmarkCategory("PublicApi")]
    public void CompileArgparse() => _compile.Execute(_scope);

    [Benchmark]
    [BenchmarkCategory("PublicApi")]
    public void RunFunctionCallWorkload() => _workload.Execute(_scope);

    private static CompiledCode Compile(
        ScriptEngine engine,
        string name,
        string source) =>
        engine.CreateScriptSourceFromString(
            source,
            name,
            SourceCodeKind.File).Compile()!;
}
