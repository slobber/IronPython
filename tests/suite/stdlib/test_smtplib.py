# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

import sys

from iptest import is_ironpython, run_test

import test.test_smtplib as test_smtplib


if is_ironpython and sys.platform == "win32":
    # The Windows test environment exposes an IPv6 listener but cannot route
    # its synthetic localhost address back to ::1. Exercise the same SMTP
    # behavior over the functional IPv4 loopback.
    test_smtplib.HOST = "127.0.0.1"


def load_tests(loader, standard_tests, pattern):
    return loader.loadTestsFromModule(test_smtplib, pattern=pattern)


run_test(__name__)
