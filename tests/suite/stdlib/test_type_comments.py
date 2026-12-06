# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import generate_suite, is_ironpython, run_test

import test.test_type_comments as test_type_comments


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_type_comments, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            test_type_comments.TypeCommentTests("test_func_type_input"),
            test_type_comments.TypeCommentTests("test_asynccomp"),
            test_type_comments.TypeCommentTests("test_asyncdef"),
            test_type_comments.TypeCommentTests("test_forstmt"),
            test_type_comments.TypeCommentTests("test_funcdef"),
            test_type_comments.TypeCommentTests("test_ignores"),
            test_type_comments.TypeCommentTests("test_inappropriate_type_comments"),
            test_type_comments.TypeCommentTests("test_longargs"),
            test_type_comments.TypeCommentTests("test_matmul"),
            test_type_comments.TypeCommentTests("test_nonasciidef"),
            test_type_comments.TypeCommentTests("test_parenthesized_withstmt"),
            test_type_comments.TypeCommentTests("test_redundantdef"),
            test_type_comments.TypeCommentTests("test_underscorednumber"),
            test_type_comments.TypeCommentTests("test_vardecl"),
            test_type_comments.TypeCommentTests("test_withstmt"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
