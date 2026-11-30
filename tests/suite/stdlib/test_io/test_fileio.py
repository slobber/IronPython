# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

import unittest

from iptest import run_test


class _StraceUnavailable(unittest.TestCase):
    @unittest.skip("test module requires strace and subprocess support")
    def test_fileio_requires_strace(self):
        pass


def load_tests(loader, standard_tests, pattern):
    try:
        import test.test_io.test_fileio as test_fileio
    except unittest.SkipTest:
        return loader.loadTestsFromTestCase(_StraceUnavailable)

    return loader.loadTestsFromModule(test_fileio, pattern=pattern)


run_test(__name__)
