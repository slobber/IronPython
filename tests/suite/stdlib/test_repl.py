# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

import unittest

from iptest import generate_suite, run_test

from test import support


class _SubprocessUnavailable(unittest.TestCase):
    @unittest.skip("test module requires POSIX subprocess support")
    def test_repl_requires_subprocess(self):
        pass


def load_tests(loader, standard_tests, pattern):
    if not support.has_subprocess_support:
        return loader.loadTestsFromTestCase(_SubprocessUnavailable)

    import test.test_repl
    tests = loader.loadTestsFromModule(test.test_repl, pattern=pattern)
    return generate_suite(tests, [], [])


run_test(__name__)
