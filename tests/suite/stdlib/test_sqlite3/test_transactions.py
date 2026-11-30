##
## Run CPython's sqlite3 transaction tests with exact IronPython waivers.
##

from iptest import generate_suite, is_ironpython, run_test

import test.test_sqlite3.test_transactions as _test


def load_tests(loader, standard_tests, pattern):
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
