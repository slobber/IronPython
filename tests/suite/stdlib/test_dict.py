# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

##
## Run selected tests from test_dict from StdLib
##

import sys

from iptest import is_ironpython, generate_suite, run_test, is_mono

import test.test_dict

def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_dict, pattern=pattern)

    if is_ironpython:
        failing_tests = [
            test.test_dict.DictTest('test_equal_operator_modifying_operand'),
            test.test_dict.DictTest('test_errors_in_view_containment_check'),
            test.test_dict.DictTest('test_instance_dict_getattr_str_subclass'),
            test.test_dict.DictTest('test_merge_and_mutate'),
            test.test_dict.DictTest('test_oob_indexing_dictiter_iternextitem'),
            test.test_dict.DictTest('test_setdefault_atomic'),
            test.test_dict.DictTest('test_container_iterator'), # managed GC cycle timing
            test.test_dict.DictTest('test_free_after_iterating'), # managed GC finalization
            test.test_dict.DictTest('test_split_table_update_with_str_subclass'), # CPython split-table layout
            test.test_dict.DictTest('test_update_type_error'), # CPython exception notes and wording
            test.test_dict.DictTest('test_reversed_dict_keys_changed_during_iteration'), # CPython table-position diagnostics
            test.test_dict.DictTest('test_unhashable_key'), # CPython dict-specific key error wording
            test.test_dict.FrozenDictTests('test_hash'), # .NET tuple hashing reports the outer tuple for nested unhashable values
        ]

        skip_tests = []
        if is_mono:
            skip_tests += [
                    test.test_dict.DictTest('test_container_iterator'), # https://github.com/IronLanguages/ironpython3/issues/544
            ]
            if sys.version_info >= (3, 6):
                skip_tests += [
                    test.test_dict.DictTest('test_free_after_iterating') # AssertionError
                ]

        return generate_suite(tests, failing_tests, skip_tests)

    else:
        return tests

run_test(__name__)
