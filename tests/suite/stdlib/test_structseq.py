# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_ironpython, run_test

import test.test_structseq as test_structseq


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_structseq, pattern=pattern)
    if is_ironpython:
        skip_tests = [
            # CLR extension types are immutable; IronPython 3.4 has no
            # equivalent path for mutating a structseq type dictionary.
            test_structseq.StructSeqTest("test_reference_cycle"),
        ]
        return generate_suite(tests, [], skip_tests)
    return tests


run_test(__name__)
