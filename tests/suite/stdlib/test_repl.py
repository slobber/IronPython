##
## Run CPython's REPL tests with exact managed-runtime waivers.
##

from iptest import generate_suite, is_ironpython, run_test

import test.test_repl as _test


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(_test, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # Top-level await is compiled into managed coroutine state. The
            # sync path and asyncio REPL lifecycle work, but this contextvar
            # await case still reaches an unreduced DLR await node.
            _test.TestAsyncioREPL("test_toplevel_contextvars_async"),

            # IronPython's interactive console owns source tracking outside
            # CPython's linecache/bytecode source-range machinery.
            _test.TestInteractiveInterpreter("test_interactive_source_is_in_linecache"),
            _test.TestInteractiveInterpreter("test_interactive_traceback_reporting"),
            _test.TestInteractiveInterpreter("test_interactive_traceback_reporting_multiple_input"),
            _test.TestInteractiveInterpreter("test_pythonstartup_error_reporting"),
            _test.TestInteractiveInterpreter("test_runsource_show_syntax_error_location"),
            _test.TestInteractiveModeSyntaxErrors("test_interactive_syntax_error_correct_line"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
