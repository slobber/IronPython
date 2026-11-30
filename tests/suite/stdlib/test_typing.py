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
            # Python 3.15 typing coverage still relies on CPython's native
            # _typing type-parameter and alias object representation.
            _existing_case(test.test_typing, 'CollectionsCallableTests', 'test_concatenate'),
            _existing_case(test.test_typing, 'CollectionsCallableTests', 'test_paramspec'),
            _existing_case(test.test_typing, 'CollectionsCallableTests', 'test_repr'),
            _existing_case(test.test_typing, 'CollectionsCallableTests', 'test_var_substitution'),
            _existing_case(test.test_typing, 'GenericTests', 'test_generic_init_subclass_not_called_error'),
            _existing_case(test.test_typing, 'GetTypeHintsTests', 'test_stringified_typeddict'),
            _existing_case(test.test_typing, 'GetUtilitiesTestCase', 'test_get_args'),
            _existing_case(test.test_typing, 'NamedTupleTests', 'test_generic_pep695'),
            _existing_case(test.test_typing, 'NoTypeCheckTests', 'test_no_type_check_nested_types'),
            _existing_case(test.test_typing, 'ParamSpecTests', 'test_paramspec_in_nested_generics'),
            _existing_case(test.test_typing, 'ParamSpecTests', 'test_stringized'),
            _existing_case(test.test_typing, 'ProtocolTests', 'test_implicit_issubclass_between_two_protocols'),
            _existing_case(test.test_typing, 'ProtocolTests', 'test_protocol_parameter_order'),
            _existing_case(test.test_typing, 'TypeAliasTests', 'test_stringized_usage'),
            _existing_case(test.test_typing, 'TypedDictTests', 'test_combine_qualifiers'),
            _existing_case(test.test_typing, 'TypedDictTests', 'test_get_type_hints'),
            _existing_case(test.test_typing, 'TypedDictTests', 'test_get_type_hints_generic'),
            _existing_case(test.test_typing, 'TypedDictTests', 'test_pep695_generic_typeddict'),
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
