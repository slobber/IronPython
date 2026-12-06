# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

##
## Run selected tests from test_hashlib from StdLib
##

import sys

from iptest import is_ironpython, is_osx, generate_suite, run_test

import test.test_hashlib

def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_hashlib, pattern=pattern)

    if is_ironpython:
        failing_tests = []
        if sys.version_info >= (3, 6):
            failing_tests += [
                test.test_hashlib.HashLibTestCase('test_blake2b'), # NotImplementedError: BLAKE2 tree hashing parameters are not supported
                test.test_hashlib.HashLibTestCase('test_blake2s'), # NotImplementedError: BLAKE2 tree hashing parameters are not supported
                test.test_hashlib.HashLibTestCase('test_case_blake2b_all_parameters'), # NotImplementedError: BLAKE2 tree hashing parameters are not supported
                test.test_hashlib.HashLibTestCase('test_case_blake2s_all_parameters'), # NotImplementedError: BLAKE2 tree hashing parameters are not supported
            ]

        failing_tests = [
            test.test_hashlib.HashLibTestCase('test_blake2b'),
            test.test_hashlib.HashLibTestCase('test_blake2s'),
            test.test_hashlib.HashLibTestCase('test_case_blake2b_all_parameters'),
            test.test_hashlib.HashLibTestCase('test_case_blake2s_all_parameters'),
            test.test_hashlib.HashLibTestCase('test_clinic_signature'),
            test.test_hashlib.HashLibTestCase('test_clinic_signature_errors'),
            test.test_hashlib.HashLibTestCase('test_readonly_types'),
            test.test_hashlib.HashLibTestCase('test_shakes_invalid_digest_length'),
        ]

        skip_tests = []
        if is_osx:
            # urllib's macOS proxy detection imports CPython's native
            # _scproxy before fetching the external hash vector files.
            skip_tests += [
                test.test_hashlib.HashLibTestCase("test_blake2b_vectors"),
                test.test_hashlib.HashLibTestCase("test_blake2s_vectors"),
                test.test_hashlib.HashLibTestCase("test_case_sha3_224_vector"),
                test.test_hashlib.HashLibTestCase("test_case_sha3_256_vector"),
                test.test_hashlib.HashLibTestCase("test_case_sha3_384_vector"),
                test.test_hashlib.HashLibTestCase("test_case_sha3_512_vector"),
                test.test_hashlib.HashLibTestCase("test_case_shake128_vector"),
                test.test_hashlib.HashLibTestCase("test_case_shake256_vector"),
            ]

        return generate_suite(tests, failing_tests, skip_tests)

    else:
        return tests

run_test(__name__)
