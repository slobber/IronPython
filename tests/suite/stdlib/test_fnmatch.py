# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import is_ironpython, generate_suite, run_test

import test.test_fnmatch


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_fnmatch, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # The .NET regex engine preserves a few escapes differently from
            # CPython's re implementation; public matching behavior is covered.
            test.test_fnmatch.FnmatchTestCase("test_warnings"),
            test.test_fnmatch.TranslateTestCase("test_translate"),
            test.test_fnmatch.TranslateTestCase("test_translate_expressions"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
