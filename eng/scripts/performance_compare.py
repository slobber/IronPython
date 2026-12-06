#!/usr/bin/env python3
"""Small cross-version IronPython workload used by GitHub Actions."""

import ast
import sys
import time


INTEGER_LOOP = """\
total = 0
value = 0
while value < 500000:
    total = (total + value) & 0xffff
    value += 1
"""

FUNCTION_CALLS = """\
def increment(value):
    return value + 1

total = 0
for value in range(200000):
    total = increment(total)
"""


def read_option(name, default=None):
    try:
        index = sys.argv.index(name)
    except ValueError:
        return default
    if index + 1 >= len(sys.argv):
        raise ValueError("missing value for " + name)
    return sys.argv[index + 1]


def median(values):
    ordered = sorted(values)
    middle = len(ordered) // 2
    if len(ordered) % 2:
        return ordered[middle]
    return (ordered[middle - 1] + ordered[middle]) / 2.0


def elapsed_ms(operation, iterations, warmups, batch_size=1):
    for _ in range(warmups * batch_size):
        operation()
    samples = []
    for _ in range(iterations):
        start = time.perf_counter()
        for _ in range(batch_size):
            operation()
        samples.append(
            (time.perf_counter() - start) * 1000.0 / batch_size)
    return median(samples)


def measure_ast_parse(source, iterations, warmups, batch_size):
    def parse_source():
        ast.parse(source, "argparse.py")

    return elapsed_ms(parse_source, iterations, warmups, batch_size)


def measure_compile(source, iterations, warmups, batch_size):
    def compile_source():
        compile(source, "argparse.py", "exec")

    return elapsed_ms(compile_source, iterations, warmups, batch_size)


def measure_execution(source, iterations, warmups):
    code = compile(source, "workload.py", "exec")
    scope = {}

    def execute():
        exec(code, scope)

    return elapsed_ms(execute, iterations, warmups)


def report(name, value):
    print("RESULT\t%s\t%.3f" % (name, value))


def main():
    corpus_path = read_option("--corpus")
    if corpus_path is None:
        raise ValueError("--corpus is required")
    iterations = int(read_option("--iterations", "7"))
    warmups = int(read_option("--warmups", "20"))
    batch_size = int(read_option("--batch-size", "5"))

    with open(corpus_path, "r", encoding="utf-8") as stream:
        corpus = stream.read()

    if "--single-compile" in sys.argv:
        start = time.perf_counter()
        compile(corpus, "argparse.py", "exec")
        report(
            "cold_compile_argparse",
            (time.perf_counter() - start) * 1000.0)
        return 0

    report(
        "ast_parse_argparse",
        measure_ast_parse(corpus, iterations, warmups, batch_size))
    report(
        "compile_argparse",
        measure_compile(corpus, iterations, warmups, batch_size))
    report("integer_loop", measure_execution(INTEGER_LOOP, iterations, warmups))
    report("function_calls", measure_execution(FUNCTION_CALLS, iterations, warmups))
    print("META\tpython\t%s" % sys.version.replace("\n", " "))
    return 0


if __name__ == "__main__":
    sys.exit(main())
