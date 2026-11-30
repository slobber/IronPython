# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

import sys
import unittest

from iptest import is_ironpython, generate_suite, run_test

import test.test_json.test_tool


def _tests_of_type(tests, test_type):
    for test in tests:
        if isinstance(test, unittest.TestSuite):
            yield from _tests_of_type(test, test_type)
        elif isinstance(test, test_type):
            yield test


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_json.test_tool, pattern=pattern)

    failing_tests = []
    if is_ironpython and sys.platform != "win32":
        # The json.tool tests launch child interpreters through
        # _posixsubprocess.fork_exec, which IronPython does not implement.
        failing_tests.extend(_tests_of_type(tests, test.test_json.test_tool.TestMain))
        failing_tests.extend(_tests_of_type(tests, test.test_json.test_tool.TestTool))
        # These two tests continue after the failed subprocess launch and
        # report a second, unrelated missing-output error during cleanup.
        skip_tests = [
            test.test_json.test_tool.TestMain('test_ensure_ascii_default'),
            test.test_json.test_tool.TestMain('test_no_ensure_ascii_flag'),
            test.test_json.test_tool.TestTool('test_ensure_ascii_default'),
            test.test_json.test_tool.TestTool('test_no_ensure_ascii_flag'),
        ]
    else:
        skip_tests = []

    return generate_suite(tests, failing_tests, skip_tests)


run_test(__name__)
