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

    private CompiledCode _astParseAllSyntax = null!;
    private CompiledCode _astParseArgparse = null!;
    private CompiledCode _astParseInspect = null!;
    private CompiledCode _compileAllSyntax = null!;
    private CompiledCode _compileArgparse = null!;
    private CompiledCode _compileInspect = null!;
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
        IReadOnlyDictionary<string, string> corpus =
            CorpusRepository.LoadPython34Corpus();
        _scope.SetVariable("argparse_source", corpus["argparse.py"]);
        _scope.SetVariable("all_syntax_source", corpus["all_syntax.py"]);
        _scope.SetVariable("inspect_source", corpus["inspect.py"]);

        _astParseArgparse = CompileAstParse(
            engine,
            "public_ast_parse_argparse.py",
            "argparse_source",
            "argparse.py");
        _astParseAllSyntax = CompileAstParse(
            engine,
            "public_ast_parse_all_syntax.py",
            "all_syntax_source",
            "all_syntax.py");
        _astParseInspect = CompileAstParse(
            engine,
            "public_ast_parse_inspect.py",
            "inspect_source",
            "inspect.py");
        _compileArgparse = Compile(
            engine,
            "public_compile_argparse.py",
            "code = compile(argparse_source, 'argparse.py', 'exec')");
        _compileAllSyntax = Compile(
            engine,
            "public_compile_all_syntax.py",
            "code = compile(all_syntax_source, 'all_syntax.py', 'exec')");
        _compileInspect = Compile(
            engine,
            "public_compile_inspect.py",
            "code = compile(inspect_source, 'inspect.py', 'exec')");
        _workload = Compile(
            engine,
            "public_workload.py",
            FunctionCallWorkload);
    }

    [Benchmark]
    [BenchmarkCategory("PublicApi")]
    public void AstParseArgparse() => _astParseArgparse.Execute(_scope);

    [Benchmark]
    [BenchmarkCategory("PublicApi")]
    public void AstParseAllSyntax() => _astParseAllSyntax.Execute(_scope);

    [Benchmark]
    [BenchmarkCategory("PublicApi")]
    public void AstParseInspect() => _astParseInspect.Execute(_scope);

    [Benchmark]
    [BenchmarkCategory("PublicApi")]
    public void CompileArgparse() => _compileArgparse.Execute(_scope);

    [Benchmark]
    [BenchmarkCategory("PublicApi")]
    public void CompileAllSyntax() => _compileAllSyntax.Execute(_scope);

    [Benchmark]
    [BenchmarkCategory("PublicApi")]
    public void CompileInspect() => _compileInspect.Execute(_scope);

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

    private static CompiledCode CompileAstParse(
        ScriptEngine engine,
        string name,
        string variable,
        string filename) =>
        Compile(
            engine,
            name,
            "import ast\n"
                + $"tree = ast.parse({variable}, '{filename}')");
}
