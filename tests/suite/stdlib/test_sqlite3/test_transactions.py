##
## Run CPython's sqlite3 transaction tests with exact IronPython waivers.
##

import os
import time
from itertools import count

from iptest import generate_suite, is_ironpython, run_test

import test.test_sqlite3.test_transactions as _test


def load_tests(loader, standard_tests, pattern):
    if is_ironpython:
        # SQLite child modules share a fixed TESTFN otherwise. Managed SQLite
        # can release a closed database slightly after close() returns, so give
        # transaction tests a process-unique file when windows overlap in CI.
        _test.TESTFN = f"@test_sqlite3_transactions_{os.getpid()}"
        _original_unlink = _test.unlink
        _original_setup = _test.TransactionTests.setUp
        _file_counter = count()

        def _unlink_with_retry(path, *args, **kwargs):
            for attempt in range(20):
                try:
                    return _original_unlink(path, *args, **kwargs)
                except PermissionError:
                    if attempt == 19:
                        raise
                    time.sleep(0.05)

        _test.unlink = _unlink_with_retry

        def _set_up_with_unique_testfn(self):
            _test.TESTFN = (
                f"@test_sqlite3_transactions_{os.getpid()}_{next(_file_counter)}")
            _original_setup(self)

        _test.TransactionTests.setUp = _set_up_with_unique_testfn

    tests = loader.loadTestsFromModule(_test, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # Built-in property deletion is handled by IronPython's type
            # binder before the SQLite descriptor can customize the message.
            _test.AutocommitAttribute("test_autocommit_delete"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
