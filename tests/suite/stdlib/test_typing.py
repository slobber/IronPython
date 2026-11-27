# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

##
## Run selected tests from test_typing from StdLib
##

import sys

from iptest import is_ironpython, generate_suite, run_test, is_netcoreapp

import test.test_typing

def _existing_case(module, case_name, test_name):
    case_type = getattr(module, case_name, None)
    if case_type is None or not hasattr(case_type, test_name):
        return None
    return case_type(test_name)

def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_typing, pattern=pattern)

    if is_ironpython:
        failing_tests = [
            _existing_case(test.test_typing, 'GenericTests', 'test_generic_hashes'), # https://github.com/IronLanguages/ironpython3/issues/30
            _existing_case(test.test_typing, 'GenericTests', 'test_repr_2'), # https://github.com/IronLanguages/ironpython3/issues/30
            _existing_case(test.test_typing, 'GenericTests', 'test_parameterized_slots_dict'), # TypeError: slots must be one string or a list of strings
            _existing_case(test.test_typing, 'GenericTests', 'test_type_erasure_special'), # TypeError: Parameterized Tuple cannot be used with isinstance().
            _existing_case(test.test_typing, 'IOTests', 'test_io_submodule'), # ImportError: Cannot import name __name__
            _existing_case(test.test_typing, 'RETests', 'test_basics'), # TypeError: issubclass(): _TypeAlias is not a class nor a tuple of classes
            _existing_case(test.test_typing, 'RETests', 'test_cannot_subclass'), # AssertionError
            _existing_case(test.test_typing, 'RETests', 'test_re_submodule'), # ImportError: Cannot import name __name__

            # TypeError: Parameterized generics cannot be used with class or instance checks
            _existing_case(test.test_typing, 'CollectionsAbcTests', 'test_chainmap_instantiation'),
            _existing_case(test.test_typing, 'CollectionsAbcTests', 'test_counter_instantiation'),
            _existing_case(test.test_typing, 'CollectionsAbcTests', 'test_defaultdict_instantiation'),
            _existing_case(test.test_typing, 'CollectionsAbcTests', 'test_deque_instantiation'),
            _existing_case(test.test_typing, 'CollectionsAbcTests', 'test_subclassing'),
            _existing_case(test.test_typing, 'GenericTests', 'test_copy_generic_instances'),
            _existing_case(test.test_typing, 'GenericTests', 'test_naive_runtime_checks'),
            _existing_case(test.test_typing, 'GenericTests', 'test_parameterized_slots'),
            _existing_case(test.test_typing, 'GenericTests', 'test_subscripted_generics_as_proxies'),
            _existing_case(test.test_typing, 'GenericTests', 'test_substitution_helper'),
            _existing_case(test.test_typing, 'GenericTests', 'test_type_erasure'),
        ]
        if sys.version_info >= (3, 6):
            failing_tests += [
                _existing_case(test.test_typing, 'GenericTests', 'test_init_subclass'), # AttributeError: 'GenericMeta' object has no attribute 'attr'
                _existing_case(test.test_typing, 'GetTypeHintsTests', 'test_get_type_hints_ClassVar'), # AssertionError
                _existing_case(test.test_typing, 'GetTypeHintsTests', 'test_get_type_hints_classes'), # AssertionError
                _existing_case(test.test_typing, 'GetTypeHintsTests', 'test_get_type_hints_modules'), # AssertionError
                _existing_case(test.test_typing, 'NamedTupleTests', 'test_annotation_usage'), # TypeError: __new__() takes exactly 1 argument (3 given)
                _existing_case(test.test_typing, 'NamedTupleTests', 'test_annotation_usage_with_default'), # TypeError: __new__() takes exactly 1 argument (2 given)
                _existing_case(test.test_typing, 'NamedTupleTests', 'test_annotation_usage_with_methods'), # TypeError: __new__() takes exactly 1 argument (2 given)
            ]
            if is_netcoreapp:
                failing_tests += [
                    _existing_case(test.test_typing, 'CollectionsAbcTests', 'test_awaitable'), # https://github.com/IronLanguages/ironpython3/issues/2054
                ]

        skip_tests = []
        if sys.version_info >= (3, 6):
            skip_tests += [
                _existing_case(test.test_typing, 'NamedTupleTests', 'test_namedtuple_keyword_usage'), # AssertionError
            ]


        def is_present(case):
            return hasattr(type(case), case._testMethodName)

        failing_tests = [
            case for case in failing_tests
            if case is not None and is_present(case)
        ]
        skip_tests = [
            case for case in skip_tests
            if case is not None and is_present(case)
        ]
        return generate_suite(tests, failing_tests, skip_tests)

    else:
        return tests

run_test(__name__)
