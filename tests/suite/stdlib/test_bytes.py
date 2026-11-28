# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

import unittest

from iptest import run_test

try:
    import test.test_bytes
except unittest.SkipTest as exc:
    print(f"skipped - {exc}")
    raise SystemExit(0)


def load_tests(loader, standard_tests, pattern):
    return loader.loadTestsFromModule(test.test_bytes, pattern=pattern)


run_test(__name__)
