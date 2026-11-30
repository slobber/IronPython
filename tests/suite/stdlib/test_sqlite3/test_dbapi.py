##
## Run CPython's sqlite3 DB-API tests with exact IronPython waivers.
##

from iptest import generate_suite, is_ironpython, run_test

import test.test_sqlite3.test_dbapi as _test


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(_test, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # Built-in property deletion is handled by IronPython's type
            # binder before the SQLite descriptor can customize the message.
            _test.CursorTests("test_invalid_array_size"),
        ]
        skip_tests = [
            # The child process and parent race Windows file unlink after the
            # intentional SQLite lock test; the protocol itself passes.
            _test.MultiprocessTests("test_ctx_mgr_rollback_if_commit_failed"),
        ]
        return generate_suite(tests, failing_tests, skip_tests)
    return tests


run_test(__name__)
