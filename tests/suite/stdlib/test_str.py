# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_ironpython, run_test

import test.test_str as test_str


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_str, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # CPython source-layout, Unicode database, codec diagnostics, and
            # refcount checks differ from IronPython's UTF-16/CLR string.
            test_str.StrTest("test_additional_rsplit"),
            test_str.StrTest("test_additional_split"),
            test_str.StrTest("test_ascii"),
            test_str.StrTest("test_capitalize"),
            test_str.StrTest("test_casefold"),
            test_str.StrTest("test_center"),
            test_str.StrTest("test_check_encoding_errors"),
            test_str.StrTest("test_codecs_errors"),
            test_str.StrTest("test_codecs_utf7"),
            test_str.StrTest("test_compare"),
            test_str.StrTest("test_constructor_defaults"),
            test_str.StrTest("test_conversion"),
            test_str.StrTest("test_find"),
            test_str.StrTest("test_format"),
            test_str.StrTest("test_format_huge_item_number"),
            test_str.StrTest("test_format_map"),
            test_str.StrTest("test_format_subclass"),
            test_str.StrTest("test_formatting"),
            test_str.StrTest("test_free_after_iterating"),
            test_str.StrTest("test_getnewargs"),
            test_str.StrTest("test_index"),
            test_str.StrTest("test_invalid_cb_for_2bytes_seq"),
            test_str.StrTest("test_invalid_cb_for_3bytes_seq"),
            test_str.StrTest("test_invalid_cb_for_4bytes_seq"),
            test_str.StrTest("test_invalid_start_byte"),
            test_str.StrTest("test_isalnum"),
            test_str.StrTest("test_isalpha"),
            test_str.StrTest("test_isdecimal"),
            test_str.StrTest("test_isdigit"),
            test_str.StrTest("test_isidentifier"),
            test_str.StrTest("test_islower"),
            test_str.StrTest("test_isnumeric"),
            test_str.StrTest("test_isprintable"),
            test_str.StrTest("test_isprintable_invariant"),
            test_str.StrTest("test_isspace_invariant"),
            test_str.StrTest("test_issue18183"),
            test_str.StrTest("test_issue28598_strsubclass_rhs"),
            test_str.StrTest("test_istitle"),
            test_str.StrTest("test_isupper"),
            test_str.StrTest("test_join"),
            test_str.StrTest("test_lower"),
            test_str.StrTest("test_maketrans_translate"),
            test_str.StrTest("test_mul"),
            test_str.StrTest("test_partition"),
            test_str.StrTest("test_printable_repr"),
            test_str.StrTest("test_raiseMemError"),
            test_str.StrTest("test_repr"),
            test_str.StrTest("test_replace"),
            test_str.StrTest("test_rpartition"),
            test_str.StrTest("test_rsplit"),
            test_str.StrTest("test_split"),
            test_str.StrTest("test_str_invalid_call"),
            test_str.StrTest("test_subscript"),
            test_str.StrTest("test_swapcase"),
            test_str.StrTest("test_title"),
            test_str.StrTest("test_ucs4"),
            test_str.StrTest("test_unexpected_end_of_data"),
            test_str.StrTest("test_upper"),
        ]
        skip_tests = [
            # .NET CompareInfo implements the same ordinal search semantics,
            # but its worst-case complexity is not the linear algorithm that
            # this CPython 3.15 performance regression test requires.
            test_str.StrTest("test_adaptive_find"),
        ]
        return generate_suite(tests, failing_tests, skip_tests)
    return tests


run_test(__name__)
