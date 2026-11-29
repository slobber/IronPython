# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

##
## Run selected tests from test_grammar from StdLib
##

from iptest import is_ironpython, generate_suite, run_test

import test.test_grammar

def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_grammar, pattern=pattern)

    if is_ironpython:
        failing_tests = [
            test.test_grammar.GrammarTests('test_comparison_is_literal'),
            test.test_grammar.GrammarTests('test_var_annot_basic_semantics'),
            test.test_grammar.GrammarTests('test_var_annot_rhs'),
            test.test_grammar.GrammarTests('test_var_annot_simple_exec'),
            test.test_grammar.GrammarTests('test_var_annot_syntax_errors'),
            test.test_grammar.GrammarTests('test_warn_missed_comma'),
            test.test_grammar.GrammarTests('test_yield_in_comprehensions'),
            test.test_grammar.TokenTests('test_bad_numerical_literals'),
            test.test_grammar.TokenTests('test_bytes_prefixes'),
            test.test_grammar.TokenTests('test_end_of_numerical_literals'),
            test.test_grammar.TokenTests('test_max_level'),
            test.test_grammar.TokenTests('test_string_prefixes'),
            test.test_grammar.TokenTests('test_underscore_literals'),
        ]
        failing_tests = [
            test for test in failing_tests
            if hasattr(type(test), test._testMethodName)
        ]
        skip_tests = []
        return generate_suite(tests, failing_tests, skip_tests)

    else:
        return tests

run_test(__name__)
