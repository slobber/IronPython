# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import is_ironpython, generate_suite, run_test

import test.test_os.test_posix


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_os.test_posix, pattern=pattern)

    skip_tests = []
    if is_ironpython:
        skip_tests = [
            # These APIs or semantics are not exposed by the CLR and .NET
            # filesystem implementation.
            test.test_os.test_posix.PosixTester('test_dup2'),
            test.test_os.test_posix.PosixTester('test_fchmod_file'),
            test.test_os.test_posix.PosixTester('test_putenv'),
            test.test_os.test_posix.PosixTester('test_rtld_constants'),
            test.test_os.test_posix.PosixTester('test_chmod_dir'),
            test.test_os.test_posix.PosixTester('test_chmod_dir_symlink'),
            test.test_os.test_posix.PosixTester('test_environ'),
            test.test_os.test_posix.PosixTester('test_link_follow_symlinks'),
            test.test_os.test_posix.PosixTester('test_listdir_bytes_like'),
            test.test_os.test_posix.PosixTester('test_nodev'),
            test.test_os.test_posix.PosixTester('test_stat'),
        ]

    return generate_suite(tests, [], skip_tests)


run_test(__name__)
