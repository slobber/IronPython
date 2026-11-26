using BenchmarkDotNet.Attributes;

using IronPython.Hosting;

using Microsoft.Scripting.Hosting;

namespace IronPython.Benchmarks;

[MemoryDiagnoser]
[CategoriesColumn]
public class ExecutionBenchmarks {
    private CompiledCode _bytesIo = null!;
    private CompiledCode _functionCalls = null!;
    private CompiledCode _integerLoop = null!;
    private ScriptScope _scope = null!;
    private CompiledCode _starCalls = null!;
    private CompiledCode _stringIo = null!;

    [GlobalSetup]
    public void Setup() {
        ScriptEngine engine = Python.CreateEngine();
        _scope = engine.CreateScope();

        _functionCalls = Compile(
            engine,
            "function_calls.py",
            """
            def increment(value):
                return value + 1

            total = 0
            for value in range(200_000):
                total = increment(total)
            """);

        _starCalls = Compile(
            engine,
            "star_calls.py",
            """
            def choose(*values):
                return values[0] + values[-1]

            payload = (1, 2, 3, 4)
            total = 0
            for value in range(100_000):
                total = choose(*payload)
            """);

        _integerLoop = Compile(
            engine,
            "integer_loop.py",
            """
            total = 0
            value = 0
            while value < 500_000:
                total = (total + value) & 0xffff
                value += 1
            """);

        _bytesIo = Compile(
            engine,
            "bytes_io.py",
            """
            from _io import BytesIO

            payload = b"x" * 65_536
            stream = BytesIO()
            stream.write(payload)
            stream.seek(0)
            result = stream.read()
            """);

        _stringIo = Compile(
            engine,
            "string_io.py",
            """
            from _io import StringIO

            payload = ("value,123\r\n" * 4_096)
            stream = StringIO(newline=None)
            stream.write(payload)
            stream.seek(0)
            result = stream.read()
            """);
    }

    [Benchmark]
    [BenchmarkCategory("Execution")]
    public void FunctionCalls() => _functionCalls.Execute(_scope);

    [Benchmark]
    [BenchmarkCategory("Execution")]
    public void StarCalls() => _starCalls.Execute(_scope);

    [Benchmark]
    [BenchmarkCategory("Execution")]
    public void IntegerLoop() => _integerLoop.Execute(_scope);

    [Benchmark]
    [BenchmarkCategory("BytesStringIO")]
    public void BytesIoWriteRead() => _bytesIo.Execute(_scope);

    [Benchmark]
    [BenchmarkCategory("BytesStringIO")]
    public void StringIoWriteRead() => _stringIo.Execute(_scope);

    private static CompiledCode Compile(ScriptEngine engine, string name, string source) =>
        engine.CreateScriptSourceFromString(source, name, Microsoft.Scripting.SourceCodeKind.File).Compile()!;
}
