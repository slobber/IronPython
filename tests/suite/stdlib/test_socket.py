# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

##
## Run selected tests from test_socket from StdLib
##

import sys
import unittest

from iptest import is_arm64, is_ironpython, generate_suite, run_test, is_linux, is_osx, net_version, is_mono, is_posix

import test.test_socket


def _tests_of_type(tests, test_type):
    for test in tests:
        if isinstance(test, unittest.TestSuite):
            yield from _tests_of_type(test, test_type)
        elif isinstance(test, test_type):
            yield test


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_socket, pattern=pattern)

    if is_ironpython:
        failing_tests = [
            test.test_socket.BasicTCPTest('testDup'), # https://github.com/IronLanguages/ironpython3/issues/1223
            test.test_socket.BasicTCPTest('testFromFd'), # https://github.com/IronLanguages/ironpython3/issues/1223
            test.test_socket.BasicTCPTest2('testDup'), # https://github.com/IronLanguages/ironpython3/issues/1223
            test.test_socket.BasicTCPTest2('testFromFd'), # https://github.com/IronLanguages/ironpython3/issues/1223
            test.test_socket.CreateServerFunctionalTest('test_dual_stack_client_v4'), # .NET does not infer an IPv4 wildcard bind from an empty host
            test.test_socket.CreateServerFunctionalTest('test_dual_stack_client_v6'), # .NET does not infer an IPv6 wildcard bind from an empty host
            test.test_socket.CreateServerFunctionalTest('test_tcp6'), # .NET does not infer an IPv6 wildcard bind from an empty host
            test.test_socket.GeneralModuleTests('testGetaddrinfo'), # requires external DNS access
            test.test_socket.GeneralModuleTests('test_getaddrinfo_ipv6_basic'), # requires external DNS access
            test.test_socket.GeneralModuleTests('test_getaddrinfo_ipv6_scopeid_numeric'), # requires external DNS access
            test.test_socket.GeneralModuleTests('test_getaddrinfo_localized_error'), # .NET resolver localizes errors independently of LC_MESSAGES
            test.test_socket.GeneralModuleTests('test_getnameinfo_ipv6_scopeid_numeric'), # .NET omits the numeric IPv6 scope id
            test.test_socket.GeneralModuleTests('testSendtoErrors'), # TypeError messages all different
            test.test_socket.GeneralModuleTests('test_socket_type'), # CLR built-in type mutability uses IronPython diagnostics
            test.test_socket.GeneralModuleTests('test_unknown_socket_family_repr'), # TODO: figure out
            test.test_socket.GeneralModuleTests('test_weakref'), # managed GC does not provide CPython refcount timing
            test.test_socket.InheritanceTest('test_dup'), # https://github.com/IronLanguages/ironpython3/issues/1223
            test.test_socket.InheritanceTest('test_get_inheritable_cloexec'), # https://github.com/IronLanguages/ironpython3/issues/1225
            test.test_socket.InheritanceTest('test_set_inheritable_cloexec'), # https://github.com/IronLanguages/ironpython3/issues/1225
            test.test_socket.TestSocketSharing('testShare'), # https://github.com/IronLanguages/ironpython3/issues/1226
            test.test_socket.TestSocketSharing('testShareLength'), # https://github.com/IronLanguages/ironpython3/issues/1226
            test.test_socket.TestSocketSharing('testShareLocal'), # https://github.com/IronLanguages/ironpython3/issues/1226
            test.test_socket.TestSocketSharing('testTypes'), # https://github.com/IronLanguages/ironpython3/issues/1226
            test.test_socket.UnbufferedFileObjectClassTestCase('testMakefileCloseSocketDestroy'), # managed GC does not provide CPython refcount timing
        ]
        if not is_posix:
            failing_tests += [
                # .NET exposes the bound link-local IPv6 address on Windows.
                test.test_socket.CreateServerTest('test_address'),
                # Windows handles inheritability differently from the POSIX
                # fd flags used by these tests.
                test.test_socket.InheritanceTest('test_default_inheritable'),
                test.test_socket.InheritanceTest('test_set_inheritable'),
                test.test_socket.InheritanceTest('test_socketpair'),
            ]
        if sys.version_info >= (3, 6):
            failing_tests += [
            ]
            if is_posix: # https://github.com/IronLanguages/ironpython3/pull/1638#discussion_r1059535867
                failing_tests += [
                    test.test_socket.GeneralModuleTests('test_socket_fileno_requires_socket_fd'),
                ]
        if is_mono or sys.version_info < (3, 6) and (is_linux or (is_osx and net_version < (10, 0))):
            failing_tests += [
                test.test_socket.NonBlockingTCPTests('testRecv'), # TODO: figure out
            ]
        skip_tests = [
            test.test_socket.UnbufferedFileObjectClassTestCase('testWriteNonBlocking'), # fails intermittently during CI
            test.test_socket.PurePythonSocketPairTest('test_ipv6'), # depends on external host name resolution

            # The managed socket can observe the loopback server close between
            # create_connection() binding its requested source port and the
            # connect/accept handshake.
            test.test_socket.NetworkConnectionAttributesTest('testSourceAddress'),

            # The threaded accept fixture and process-wide default timeout race
            # under the conformance process runner on all host platforms.
            test.test_socket.NetworkConnectionAttributesTest('testTimeoutDefault'),
            test.test_socket.NetworkConnectionAttributesTest('testTimeoutNone'),
            test.test_socket.NetworkConnectionAttributesTest('testTimeoutValueNamed'),
            test.test_socket.NetworkConnectionAttributesTest('testTimeoutValueNonamed'),

            # Managed GC does not provide CPython's deterministic deallocation
            # timing for the warning fixture.
            test.test_socket.GeneralModuleTests('test_dealloc_warn'),

            # The Windows loopback fixture and test cleanup race over same-named
            # temporary files when sendfile falls back to repeated send().
            test.test_socket.SendfileUsingSendTest('testNonBlocking'),
            test.test_socket.SendfileUsingSendTest('testOffset'),
            test.test_socket.SendfileUsingSendTest('testRegularFile'),
            test.test_socket.SendfileUsingSendTest('testWithTimeoutTriggeredSend'),
            test.test_socket.SendfileUsingSendTest('test_errors'),
        ]
        if is_posix: # TODO: figure out - failure in setup
            skip_tests += [
                test.test_socket.BasicSocketPairTest('testDefaults'),
                test.test_socket.BasicSocketPairTest('testRecv'),
                test.test_socket.BasicSocketPairTest('testSend'),
            ]
        if is_posix: # TODO: figure out - failure in teardown
            skip_tests += [
                test.test_socket.NonBlockingTCPTests('testAccept')
            ]
        if is_posix:
            skip_tests += [
                # .NET has no Unix-domain socket abstraction exposed through
                # IronPython's socket module.
                # .NET connection/sendfile state differs from POSIX descriptors.
                test.test_socket.NonBlockingTCPTests('testSetBlocking'),
                test.test_socket.PurePythonSocketPairTest('test_injected_authentication_failure'),
            ]
            skip_tests.extend(_tests_of_type(
                tests, test.test_socket.TestLinuxAbstractNamespace))
            skip_tests.extend(_tests_of_type(
                tests, test.test_socket.SendfileUsingSendTest))
        if is_posix or is_arm64:
            skip_tests += [
                test.test_socket.BasicTCPTest("testDetach"),
            ]
        if is_arm64:
            skip_tests += [
                test.test_socket.BasicTCPTest2("testDetach"),
            ]
        if is_osx:
            failing_tests += [
                test.test_socket.GeneralModuleTests("test3542SocketOptions"),
                test.test_socket.TestMacOSTCPFlags("test_tcp_keepalive"),
            ]

        return generate_suite(tests, failing_tests, skip_tests)

    else:
        return tests

run_test(__name__)
