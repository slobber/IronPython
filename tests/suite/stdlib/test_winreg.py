# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_ironpython, run_test

import test.test_winreg as test_winreg


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_winreg, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # IronPython 3.4's registry wrapper exposes .NET handles rather
            # than CPython's tokenized HKEY comparison and error semantics.
            test_winreg.BaseWinregTests("test_hkey_comparison"),
            test_winreg.LocalWinregTests("test_hkey_comparison"),
            test_winreg.Win64WinregTests("test_hkey_comparison"),
            test_winreg.Win64WinregTests("test_delete_tree"),
            test_winreg.LocalWinregTests("test_registry_works"),
            test_winreg.LocalWinregTests("test_registry_works_extended_functions"),
            test_winreg.LocalWinregTests("test_setvalueex_negative_one_check"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
