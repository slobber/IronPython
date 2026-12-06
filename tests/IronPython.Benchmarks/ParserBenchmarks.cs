using BenchmarkDotNet.Attributes;

using IronPython.Compiler;
using IronPython.Compiler.Ast;
using IronPython.Hosting;
using IronPython.Runtime;

using Microsoft.Scripting;
using Microsoft.Scripting.Hosting;
using Microsoft.Scripting.Hosting.Providers;
using Microsoft.Scripting.Runtime;

namespace IronPython.Benchmarks;

[MemoryDiagnoser]
[CategoriesColumn]
public class ParserBenchmarks {
    private readonly Dictionary<string, SourceUnit> _sourceUnits = new(StringComparer.Ordinal);
    private readonly PythonOptions _parserOptions = new();
    private PythonContext _pythonContext = null!;

    [GlobalSetup]
    public void Setup() {
        ScriptEngine engine = Python.CreateEngine();
        _pythonContext = HostingHelpers.GetLanguageContext(engine) as PythonContext
            ?? throw new InvalidOperationException("Python language context was not available.");

        foreach ((string name, string source) in CorpusRepository.LoadPython34Corpus()) {
            _sourceUnits[name] = _pythonContext.CreateSnippet(source, name, SourceCodeKind.File);
        }
    }

    [Benchmark]
    [BenchmarkCategory("Parser")]
    public PythonAst ParseArgparse() => Parse("argparse.py");

    [Benchmark]
    [BenchmarkCategory("Parser")]
    public PythonAst ParseCollections() => Parse("collections.py");

    [Benchmark]
    [BenchmarkCategory("Parser")]
    public PythonAst ParseInspect() => Parse("inspect.py");

    [Benchmark]
    [BenchmarkCategory("Parser")]
    public PythonAst ParseJsonEncoder() => Parse("json_encoder.py");

    [Benchmark]
    [BenchmarkCategory("Parser")]
    public PythonAst ParseTextwrap() => Parse("textwrap.py");

    [Benchmark]
    [BenchmarkCategory("Parser")]
    public PythonAst ParseTyping() => Parse("typing.py");

    [Benchmark]
    [BenchmarkCategory("Parser")]
    public PythonAst ParseAllSyntax() => Parse("all_syntax.py");

    private PythonAst Parse(string name) {
        var options = new PythonCompilerOptions(ModuleOptions.ExecOrEvalCode);
        var context = new CompilerContext(_sourceUnits[name], options, ErrorSink.Null);
        using Parser parser = Parser.CreateParser(context, _parserOptions);
        return parser.ParseFile(makeModule: true);
    }
}
