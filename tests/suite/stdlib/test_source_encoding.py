# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_ironpython, run_test

import test.test_source_encoding


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_source_encoding, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            test.test_source_encoding.BytesSourceEncodingTest("test_first_utf8_coding_line_error"),
            test.test_source_encoding.BytesSourceEncodingTest("test_long_coding_name"),
            test.test_source_encoding.BytesSourceEncodingTest("test_non_utf8_second_line_error"),
            test.test_source_encoding.BytesSourceEncodingTest("test_non_utf8_shebang_error"),
            test.test_source_encoding.BytesSourceEncodingTest("test_non_utf8_third_line_error"),
            test.test_source_encoding.BytesSourceEncodingTest("test_nul_in_first_coding_line"),
            test.test_source_encoding.BytesSourceEncodingTest("test_nul_in_second_coding_line"),
            test.test_source_encoding.BytesSourceEncodingTest("test_second_utf8_coding_line_error"),
            test.test_source_encoding.BytesSourceEncodingTest("test_utf8_bom_and_non_utf8_first_coding_line"),
            test.test_source_encoding.BytesSourceEncodingTest("test_utf8_bom_and_non_utf8_second_coding_line"),
            test.test_source_encoding.BytesSourceEncodingTest("test_utf8_bom_non_utf8_third_line_error"),
            test.test_source_encoding.BytesSourceEncodingTest("test_utf8_non_utf8_third_line_error"),
            test.test_source_encoding.BytesSourceEncodingTest("test_utf8_shebang_error"),
            test.test_source_encoding.BytesSourceEncodingTest("test_utf_8_non_utf8_third_line_error"),
            test.test_source_encoding.FileSourceEncodingTest("test_coding_spec_decode_error"),
            test.test_source_encoding.FileSourceEncodingTest("test_coding_spec_non_text_encoding"),
            test.test_source_encoding.FileSourceEncodingTest("test_long_coding_name"),
            test.test_source_encoding.FileSourceEncodingTest("test_non_utf8_second_line_error"),
            test.test_source_encoding.FileSourceEncodingTest("test_non_utf8_shebang_error"),
            test.test_source_encoding.FileSourceEncodingTest("test_non_utf8_third_line_error"),
            test.test_source_encoding.FileSourceEncodingTest("test_nul_in_first_coding_line"),
            test.test_source_encoding.FileSourceEncodingTest("test_nul_in_second_coding_line"),
            test.test_source_encoding.FileSourceEncodingTest("test_utf8_bom_and_non_utf8_first_coding_line"),
            test.test_source_encoding.FileSourceEncodingTest("test_utf8_bom_and_non_utf8_second_coding_line"),
            test.test_source_encoding.FileSourceEncodingTest("test_utf8_bom_non_utf8_third_line_error"),
            test.test_source_encoding.FileSourceEncodingTest("test_utf8_non_utf8_third_line_error"),
            test.test_source_encoding.FileSourceEncodingTest("test_utf_8_non_utf8_third_line_error"),
            test.test_source_encoding.MiscSourceEncodingTest("test_error_from_string"),
            test.test_source_encoding.MiscSourceEncodingTest("test_tokenizer_fstring_warning_in_first_line"),
            test.test_source_encoding.MiscSourceEncodingTest("test_truncated_utf8_at_eof"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
