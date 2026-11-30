# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import is_ironpython, generate_suite, run_test

import test.test_wave


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_wave, pattern=pattern)

    skip_tests = []
    if is_ironpython:
        # Managed finalization does not guarantee CPython's immediate
        # unraisable-hook timing for the deliberately-invalid writer.
        skip_tests.append(
            test.test_wave.WaveLowLevelTest("test_open_in_write_raises"))

    return generate_suite(tests, [], skip_tests)


run_test(__name__)
