# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import is_ironpython, generate_suite, run_test

import test.test_csv


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_csv, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # The managed _csv dialect parser predates CPython 3.15's NUL,
            # newline, and QUOTE_STRINGS/QUOTE_NOTNULL edge-case matrix.
            test.test_csv.TestDialectValidity("test_delimiter"),
            test.test_csv.TestDialectValidity("test_escapechar"),
            test.test_csv.TestDialectValidity("test_invalid_chars"),
            test.test_csv.TestDialectValidity("test_lineterminator"),
            test.test_csv.TestDialectValidity("test_quoting"),
            test.test_csv.TestDictFields("test_writeheader_return_value"),
            test.test_csv.Test_Csv("test_read_delimiter"),
            test.test_csv.Test_Csv("test_read_eol"),
            test.test_csv.Test_Csv("test_read_escape"),
            test.test_csv.Test_Csv("test_read_nul"),
            test.test_csv.Test_Csv("test_read_quoting"),
            test.test_csv.Test_Csv("test_read_skipinitialspace"),
            test.test_csv.Test_Csv("test_reader_arg_valid"),
            test.test_csv.Test_Csv("test_reader_reentrant_iterator"),
            test.test_csv.Test_Csv("test_roundtrip_escaped_unquoted_newlines"),
            test.test_csv.Test_Csv("test_roundtrip_quoteed_newlines"),
            test.test_csv.Test_Csv("test_write_empty_fields"),
            test.test_csv.Test_Csv("test_write_empty_fields_space_delimiter"),
            test.test_csv.Test_Csv("test_write_escape"),
            test.test_csv.Test_Csv("test_write_lineterminator"),
            test.test_csv.Test_Csv("test_writer_arg_valid"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
