# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

##
## Run selected tests from test_ssl from StdLib
##

import sys

from iptest import is_ironpython, generate_suite, run_test, is_mono, is_osx, is_posix

import test.test_ssl

def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_ssl, pattern=pattern)

    if is_ironpython:
        failing_tests = [
            test.test_ssl.BasicSocketTests('test_enum_crls'), # AssertionError: [] is not true
            test.test_ssl.BasicSocketTests('test_get_default_verify_paths'), # AttributeError: 'module' object has no attribute 'get_default_verify_paths'
            test.test_ssl.BasicSocketTests('test_parse_cert'), # KeyError: OCSP
            test.test_ssl.BasicSocketTests('test_parse_cert_CVE_2013_4238'), # AssertionError: Tuples differ
            test.test_ssl.BasicSocketTests('test_parse_cert_CVE_2019_5010'), # AssertionError
            test.test_ssl.ContextTests('test_cert_store_stats'), # AttributeError: 'SSLContext' object has no attribute 'cert_store_stats'
            test.test_ssl.ContextTests('test_ciphers'), # AssertionError: SSLError not raised
            test.test_ssl.ContextTests('test_get_ca_certs'), # AssertionError: Lists differ
            test.test_ssl.ContextTests('test_load_cert_chain'), # AssertionError: OSError not raised
            test.test_ssl.ContextTests('test_load_default_certs_env_windows'), # AttributeError: 'SSLContext' object has no attribute 'cert_store_stats'
            test.test_ssl.ContextTests('test_load_dh_params'), # AttributeError: 'SSLContext' object has no attribute 'load_dh_params'
            test.test_ssl.ContextTests('test_load_verify_cadata'), # AttributeError: 'SSLContext' object has no attribute 'cert_store_stats'
            test.test_ssl.ContextTests('test_load_verify_locations'), # AssertionError: "PEM lib" does not match ...
            test.test_ssl.ContextTests('test_options'), # AssertionError: -2097150977 != 50331648
            test.test_ssl.ContextTests('test_session_stats'), # AttributeError: 'SSLContext' object has no attribute 'session_stats'
            test.test_ssl.SSLErrorTests('test_lib_reason'), # AttributeError: 'SSLContext' object has no attribute 'load_dh_params'
            test.test_ssl.SSLErrorTests('test_str'), # AssertionError: '[Errno 1] foo' != 'foo'
            test.test_ssl.ThreadedTests('test_dh_params'), # AttributeError: 'SSLContext' object has no attribute 'load_dh_params'
            test.test_ssl.ThreadedTests('test_sni_callback'), # AttributeError: 'SSLContext' object has no attribute 'set_servername_callback'
            test.test_ssl.ThreadedTests('test_sni_callback_alert'), # AttributeError: 'SSLContext' object has no attribute 'set_servername_callback'
            test.test_ssl.ThreadedTests('test_sni_callback_raising'), # AttributeError: 'SSLContext' object has no attribute 'set_servername_callback'
            test.test_ssl.ThreadedTests('test_sni_callback_wrong_return_type'), # AttributeError: 'SSLContext' object has no attribute 'set_servername_callback'
        ]
        # IronPython uses .NET SslStream rather than CPython's OpenSSL bindings.
        # Keep host implementation differences at test-method granularity.
        failing_tests += [
            test.test_ssl.BasicSocketTests('test_constants'),
            test.test_ssl.BasicSocketTests('test_dealloc_warn'),
            test.test_ssl.BasicSocketTests('test_enum_certificates'),
            test.test_ssl.BasicSocketTests('test_openssl111_deprecations'),
            test.test_ssl.BasicSocketTests('test_openssl_version'),
            test.test_ssl.BasicSocketTests('test_options'),
            test.test_ssl.BasicSocketTests('test_read_write_zero'),
            test.test_ssl.BasicSocketTests('test_ssl_types'),
            test.test_ssl.BasicSocketTests('test_unknown_channel_binding'),
            test.test_ssl.ContextTests('test__create_stdlib_context'),
            test.test_ssl.ContextTests('test__create_stdlib_context_check_hostname'),
            test.test_ssl.ContextTests('test_check_hostname'),
            test.test_ssl.ContextTests('test_context_custom_class'),
            test.test_ssl.ContextTests('test_create_default_context'),
            test.test_ssl.ContextTests('test_delete_attributes'),
            test.test_ssl.ContextTests('test_delete_sslobject_attributes'),
            test.test_ssl.ContextTests('test_get_ciphers'),
            test.test_ssl.ContextTests('test_min_max_version'),
            test.test_ssl.ContextTests('test_num_tickest'),
            test.test_ssl.ContextTests('test_set_client_sigalgs'),
            test.test_ssl.ContextTests('test_set_groups'),
            test.test_ssl.ContextTests('test_set_server_sigalgs'),
            test.test_ssl.ContextTests('test_sni_callback_on_dead_references'),
            test.test_ssl.ContextTests('test_sni_callback_race'),
            test.test_ssl.ContextTests('test_verify_flags'),
            test.test_ssl.SSLErrorTests('test_bad_server_hostname'),
            test.test_ssl.SSLObjectTests('test_check_hostname_requires_server_hostname'),
            test.test_ssl.SSLObjectTests('test_distrusted_spki'),
            test.test_ssl.SSLObjectTests('test_server_side_bad_params'),
            test.test_ssl.SSLObjectTests('test_sni_callback_context_released_and_callback_raises'),
            test.test_ssl.SSLObjectTests('test_sni_callback_context_released_before_second_client_hello'),
            test.test_ssl.SSLObjectTests('test_unwrap'),
            test.test_ssl.SimpleBackgroundTests('test_transport_eof'),
            test.test_ssl.TestEnumerations('test_options'),
            test.test_ssl.TestPreHandshakeClose('test_https_client_non_tls_response_ignored'),
            test.test_ssl.TestPreHandshakeClose('test_preauth_data_to_tls_client'),
            test.test_ssl.TestPreHandshakeClose('test_preauth_data_to_tls_server'),
            test.test_ssl.TestSSLDebug('test_msg_callback'),
            test.test_ssl.TestSSLDebug('test_msg_callback_deadlock_bpo43577'),
            test.test_ssl.TestSSLDebug('test_msg_callback_exception'),
            test.test_ssl.TestSSLDebug('test_msg_callback_tls12'),
            test.test_ssl.ThreadedTests('test_check_hostname_idn'),
            test.test_ssl.ThreadedTests('test_client_sigalgs'),
            test.test_ssl.ThreadedTests('test_client_sigalgs_mismatch'),
            test.test_ssl.ThreadedTests('test_crl_check'),
            test.test_ssl.ThreadedTests('test_dual_rsa_ecc'),
            test.test_ssl.ThreadedTests('test_ecc_cert'),
            test.test_ssl.ThreadedTests('test_ecdh_curve'),
            test.test_ssl.ThreadedTests('test_got_eof'),
            test.test_ssl.ThreadedTests('test_groups'),
            test.test_ssl.ThreadedTests('test_legacy_server_connect'),
            test.test_ssl.ThreadedTests('test_min_max_version_mismatch'),
            test.test_ssl.ThreadedTests('test_min_max_version_tlsv1_1'),
            test.test_ssl.ThreadedTests('test_min_max_version_tlsv1_2'),
            test.test_ssl.ThreadedTests('test_no_legacy_server_connect'),
            test.test_ssl.ThreadedTests('test_server_sigalgs'),
            test.test_ssl.ThreadedTests('test_server_sigalgs_mismatch'),
            test.test_ssl.ThreadedTests('test_ssl_cert_verify_error'),
            test.test_ssl.ThreadedTests('test_thread_recv_while_main_thread_sends'),
            test.test_ssl.ThreadedTests('test_tls_unique_channel_binding'),
        ]
        if sys.version_info < (3, 6):
            failing_tests += [
                test.test_ssl.NetworkedTests('test_ciphers'), # AssertionError: SSLError not raised
                test.test_ssl.NetworkedTests('test_connect'), # AssertionError: {} != None
                test.test_ssl.NetworkedTests('test_connect_capath'), # ssl.SSLError: [Errno 'errors while validating certificate chain: '] RemoteCertificateChainErrors
                test.test_ssl.NetworkedTests('test_connect_with_context'), # AssertionError: {} != None
                test.test_ssl.NetworkedTests('test_context_setget'), # AttributeError: can't assign to read-only property context of type '_SSLSocket'
                test.test_ssl.NetworkedTests('test_get_ca_certs_capath'), # AttributeError: 'SSLContext' object has no attribute 'get_ca_certs'
                test.test_ssl.NetworkedTests('test_non_blocking_connect_ex'), # OSError: [Errno -2146232800] The operation is not allowed on a non-blocking Socket.
                test.test_ssl.ThreadedTests('test_empty_cert'), # NotImplementedError: keyfile
                test.test_ssl.ThreadedTests('test_malformed_cert'), # NotImplementedError: keyfile
                test.test_ssl.ThreadedTests('test_malformed_key'), # NotImplementedError: keyfile
                test.test_ssl.ThreadedTests('test_recv_send'), # NotImplementedError: keyfile
            ]
            if is_posix:
                failing_tests += [
                    test.test_ssl.NetworkedTests('test_makefile_close'), # OSError: [Errno 9] Bad file descriptor
                ]
            if is_mono and is_osx:
                failing_tests += [
                    test.test_ssl.NetworkedTests('test_connect_cadata'), # # https://github.com/IronLanguages/ironpython3/issues/1523
                    test.test_ssl.NetworkedTests('test_connect_ex'), # https://github.com/IronLanguages/ironpython3/issues/1523
                    test.test_ssl.NetworkedTests('test_get_server_certificate'), # https://github.com/IronLanguages/ironpython3/issues/1523
                ]
        if sys.version_info >= (3, 6):
            failing_tests += [
                test.test_ssl.BasicSocketTests('test_parse_all_sans'), # AssertionError
            ]
        if is_posix:
            failing_tests += [
                test.test_ssl.ContextTests('test_load_default_certs_env'), # 'SSLContext' object has no attribute 'cert_store_stats'
            ]

        skip_tests = [
            test.test_ssl.ThreadedTests('test_asyncore_server'), # blocking
            test.test_ssl.ThreadedTests('test_check_hostname'),
            test.test_ssl.ThreadedTests('test_compression'),
            test.test_ssl.ThreadedTests('test_default_ecdh_curve'),
            test.test_ssl.ThreadedTests('test_echo'),
            test.test_ssl.ThreadedTests('test_getpeercert'), # blocking
            test.test_ssl.ThreadedTests('test_protocol_sslv3'),
            test.test_ssl.ThreadedTests('test_protocol_tlsv1'),
            test.test_ssl.ThreadedTests('test_protocol_tlsv1_1'),
            test.test_ssl.ThreadedTests('test_protocol_tlsv1_2'),
            test.test_ssl.ThreadedTests('test_read_write_after_close_raises_valuerror'), # blocking
            test.test_ssl.ThreadedTests('test_server_accept'),
            test.test_ssl.ThreadedTests('test_socketserver'),
            test.test_ssl.ThreadedTests('test_starttls'), # blocking
        ]
        if sys.version_info < (3, 6):
            skip_tests += [
                test.test_ssl.NetworkedTests('test_connect_ex_error'), # slow
                test.test_ssl.SSLErrorTests('test_subclass'), # blocking
                test.test_ssl.ThreadedTests('test_handshake_timeout'), # blocking
            ]
        if sys.version_info >= (3, 6):
            skip_tests += [
                test.test_ssl.SSLErrorTests('test_subclass'), # hangs indefinitely: wrapped SSLSocket resets timeout to None
                test.test_ssl.SimpleBackgroundTests('test_bio_handshake'),
                test.test_ssl.SimpleBackgroundTests('test_bio_read_write_data'),
                test.test_ssl.SimpleBackgroundTests('test_ciphers'),
                test.test_ssl.SimpleBackgroundTests('test_connect'),
                test.test_ssl.SimpleBackgroundTests('test_connect_cadata'),
                test.test_ssl.SimpleBackgroundTests('test_connect_capath'),
                test.test_ssl.SimpleBackgroundTests('test_connect_ex'),
                test.test_ssl.SimpleBackgroundTests('test_connect_fail'),
                test.test_ssl.SimpleBackgroundTests('test_connect_with_context'),
                test.test_ssl.SimpleBackgroundTests('test_connect_with_context_fail'),
                test.test_ssl.SimpleBackgroundTests('test_context_setget'),
                test.test_ssl.SimpleBackgroundTests('test_get_ca_certs_capath'),
                test.test_ssl.SimpleBackgroundTests('test_get_server_certificate'),
                test.test_ssl.SimpleBackgroundTests('test_get_server_certificate_fail'),
                test.test_ssl.SimpleBackgroundTests('test_makefile_close'),
                test.test_ssl.SimpleBackgroundTests('test_non_blocking_connect_ex'),
                test.test_ssl.SimpleBackgroundTests('test_non_blocking_handshake'),
                test.test_ssl.ThreadedTests('test_alpn_protocols'),
                test.test_ssl.ThreadedTests('test_handshake_timeout'), # hangs indefinitely: wrapped SSLSocket resets timeout to None
                test.test_ssl.ThreadedTests('test_no_shared_ciphers'),
                test.test_ssl.ThreadedTests('test_nonblocking_send'),
                test.test_ssl.ThreadedTests('test_npn_protocols'),
                test.test_ssl.ThreadedTests('test_recv_send'), # NotImplementedError: keyfile
                test.test_ssl.ThreadedTests('test_recv_zero'),
                test.test_ssl.ThreadedTests('test_selected_alpn_protocol'),
                test.test_ssl.ThreadedTests('test_selected_alpn_protocol_if_server_uses_alpn'),
                test.test_ssl.ThreadedTests('test_sendfile'),
                test.test_ssl.ThreadedTests('test_session'),
                test.test_ssl.ThreadedTests('test_session_handling'),
                test.test_ssl.ThreadedTests('test_shared_ciphers'),
                test.test_ssl.ThreadedTests('test_version_basic'),
            ]
        network_timeout_tests = [
            test.test_ssl.SimpleBackgroundTests("test_get_server_certificate_sni"),
            test.test_ssl.SimpleBackgroundTests("test_get_server_certificate_timeout"),
            test.test_ssl.ThreadedTests("test_PROTOCOL_TLS"),
            test.test_ssl.ThreadedTests("test_recv_into_buffer_protocol_len"),
        ]
        if is_posix:
            skip_tests += network_timeout_tests
            skip_tests += [
                # .NET SslStream reports certificate-chain rejection, but the
                # threaded fixture can also observe a connection timeout.
                # Its outcome is therefore not stable enough for expectedFailure.
                test.test_ssl.ThreadedTests("test_wrong_cert_tls12"),
            ]
        else:
            failing_tests += network_timeout_tests + [
                test.test_ssl.ThreadedTests("test_wrong_cert_tls12"),
            ]

        return generate_suite(tests, failing_tests, skip_tests)

    else:
        return tests

run_test(__name__)
