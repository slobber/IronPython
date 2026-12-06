using BenchmarkDotNet.Running;

namespace IronPython.Benchmarks;

internal static class Program {
    public static int Main(string[] args) {
        if (args.Length != 0 && args[0] == "cold-start") {
            return ColdStartRunner.Run(args[1..]);
        }

        if (args.Length != 0 && args[0] == "corpus-smoke") {
            return CorpusSmoke.Run();
        }

        if (args.Length != 0 && args[0] == "parser-profile") {
            return ParserProfileRunner.Run(args[1..]);
        }

        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
        return 0;
    }
}
