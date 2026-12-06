# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from test.support import has_subprocess_support

from iptest import generate_suite, is_posix, run_test

import test.test_uuid


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_uuid, pattern=pattern)
    skip_tests = []
    if not has_subprocess_support:
        skip_tests = [
            test.test_uuid.TestInternalsWithoutExtModule("test_arp_getnode"),
            test.test_uuid.TestInternalsWithoutExtModule("test_ifconfig_getnode"),
            test.test_uuid.TestInternalsWithoutExtModule("test_netstat_getnode"),
        ]
    if is_posix:
        # IronPython's managed subprocess support does not implement
        # _posixsubprocess.fork_exec, which this introspection helper invokes.
        skip_tests.append(
            test.test_uuid.TestInternalsWithoutExtModule("test_ip_getnode"))
    return generate_suite(tests, [], skip_tests)


run_test(__name__)
