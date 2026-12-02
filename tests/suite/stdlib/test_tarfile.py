# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

##
## Run selected tests from test_tarfile from StdLib
##

import sys

from iptest import is_ironpython, generate_suite, run_test, is_exfat, is_posix, is_windows

import test.test_tarfile

def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_tarfile, pattern=pattern)

    if is_ironpython:
        failing_tests = [
            test.test_tarfile.MiscReadTest('test_bytes_name_attribute'), # AssertionError: '...' is not an instance of <class 'bytes'>
            test.test_tarfile.GzipMiscReadTest('test_bytes_name_attribute'), # AssertionError: '...' is not an instance of <class 'bytes'>
            test.test_tarfile.Bz2MiscReadTest('test_bytes_name_attribute'), # AssertionError: '...' is not an instance of <class 'bytes'>
            test.test_tarfile.CommandLineTest('test_list_command'), # AssertionError: PYTHONIOENCODING is ignored
            test.test_tarfile.CommandLineTest('test_list_command_verbose'), # AssertionError: PYTHONIOENCODING is ignored
        ]

        skip_tests = [
            # The managed mkdir implementation does not normalize a 101-character
            # directory name with a trailing separator the way CPython does.
            test.test_tarfile.GNUReadTest('test_longname_directory'),
            test.test_tarfile.PaxReadTest('test_longname_directory'),
        ]

        # These fixtures create a 31-level nested tree for every tar variant.
        # The managed test process spends the dominant module runtime traversing
        # paths and can starve hosted runners before teardown.
        long_path_methods = (
            'test_extractall_none_gid',
            'test_extractall_none_gname',
            'test_extractall_none_mode',
            'test_extractall_none_mtime',
            'test_extractall_none_ownership',
            'test_extractall_none_uid',
            'test_extractall_none_uname',
        )
        for cls in (
                test.test_tarfile.NoneInfoExtractTests_Data,
                test.test_tarfile.NoneInfoExtractTests_Default,
                test.test_tarfile.NoneInfoExtractTests_FullyTrusted,
                test.test_tarfile.NoneInfoExtractTests_Tar):
            skip_tests += [cls(method) for method in long_path_methods]

        hardlink_tests = [
            test.test_tarfile.WriteTest('test_link_size'), # AssertionError: 3 != 0 (os.stat().st_nlink is 0)
            test.test_tarfile.GzipWriteTest('test_link_size'), # AssertionError: 3 != 0
            test.test_tarfile.Bz2WriteTest('test_link_size'), # AssertionError: 3 != 0
            test.test_tarfile.HardlinkTest('test_add_hardlink'), # AssertionError: b'0' != b'1' : add file as hardlink failed
        ]

        skip_tests += [
            # .NET filesystem permission handling does not preserve the
            # archive's POSIX mode bits in the same way as CPython.
            test.test_tarfile.MiscReadTest('test_extract_directory'),
            test.test_tarfile.MiscReadTest('test_extractall'),
            test.test_tarfile.GzipMiscReadTest('test_extract_directory'),
            test.test_tarfile.GzipMiscReadTest('test_extractall'),
            test.test_tarfile.Bz2MiscReadTest('test_extract_directory'),
            test.test_tarfile.Bz2MiscReadTest('test_extractall'),
        ]
        if is_posix:
            skip_tests += [
                # .NET file modes do not follow the CPython test's POSIX umask
                # expectation for the stream-writer fixtures.
                test.test_tarfile.StreamWriteTest('test_file_mode'),
                test.test_tarfile.GzipStreamWriteTest('test_file_mode'),
                test.test_tarfile.Bz2StreamWriteTest('test_file_mode'),
                test.test_tarfile.LzmaStreamWriteTest('test_file_mode'),
                test.test_tarfile.ZstdStreamWriteTest('test_file_mode'),
                # Extraction through an absolute symlink follows managed
                # filesystem and link-resolution behavior rather than CPython's
                # POSIX path model.
                test.test_tarfile.TestExtractionFilters('test_absolute_symlink'),
                test.test_tarfile.TestExtractionFilters('test_exfiltration_via_symlink'),
                # Self-referential symlink fixtures can enter an unbounded
                # managed realpath walk.
                test.test_tarfile.TestExtractionFilters('test_parent_symlink'),
                test.test_tarfile.TestExtractionFilters('test_parent_symlink2'),
                # The fixture requires CPython's os.pathconf_names metadata.
                test.test_tarfile.TestExtractionFilters('test_realpath_limit_attack'),
                # Chmod-through-symlink resolution can enter an unbounded managed
                # path walk in the hosted runner filesystem.
                test.test_tarfile.TestExtractionFilters('test_chmod_outside_dir'),
                # IronPython's UTF-16 strings and managed paths do not expose
                # CPython's surrogate-encoded native byte path failures.
                test.test_tarfile.TestExtractionFilters('test_extract_unencodable'),
                test.test_tarfile.TestExtractionFilters('test_filter_unencodable'),
            ]

        if is_windows and is_exfat():
            skip_tests += hardlink_tests + [
                # OSError: [WinError 1] Incorrect function (no hard links on exFAT)
                test.test_tarfile.HardlinkTest('test_add_twice'),
                test.test_tarfile.HardlinkTest('test_dereference_hardlink'),
            ]

            if sys.version_info >= (3, 6):
                skip_tests += [
                    # AssertionError: 1041808784.0 != 1041808783
                    test.test_tarfile.Bz2MiscReadTest('test_extract_pathlike_name'),
                    test.test_tarfile.Bz2MiscReadTest('test_extractall_pathlike_name'),
                    test.test_tarfile.GzipMiscReadTest('test_extract_pathlike_name'),
                    test.test_tarfile.GzipMiscReadTest('test_extractall_pathlike_name'),
                    test.test_tarfile.MiscReadTest('test_extract_pathlike_name'),
                    test.test_tarfile.MiscReadTest('test_extractall_pathlike_name'),
                ]
        elif is_windows:
            failing_tests += hardlink_tests

        return generate_suite(tests, failing_tests, skip_tests)

    else:
        return tests

run_test(__name__)
