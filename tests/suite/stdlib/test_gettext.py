# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from iptest import is_ironpython, generate_suite, run_test

import test.test_gettext


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test.test_gettext, pattern=pattern)
    if is_ironpython:
        failing_tests = [
            # partial() appends a managed invocation frame, so warnings.warn()
            # cannot report the originating test line through stacklevel.
            test.test_gettext.GNUTranslationsClassPluralFormsTestCase(
                "test_plural_context_forms"),
            test.test_gettext.GNUTranslationsClassPluralFormsTestCase(
                "test_plural_context_forms_null_translations"),
            test.test_gettext.GNUTranslationsClassPluralFormsTestCase(
                "test_plural_wrong_context_forms"),
            test.test_gettext.GNUTranslationsPluralFormsTestCase(
                "test_plural_context_forms"),
            test.test_gettext.GNUTranslationsPluralFormsTestCase(
                "test_plural_wrong_context_forms"),
            test.test_gettext.GNUTranslationsWithDomainPluralFormsTestCase(
                "test_plural_context_forms"),
            test.test_gettext.GNUTranslationsWithDomainPluralFormsTestCase(
                "test_plural_context_forms_wrong_domain"),
            test.test_gettext.GNUTranslationsWithDomainPluralFormsTestCase(
                "test_plural_forms"),
            test.test_gettext.GNUTranslationsWithDomainPluralFormsTestCase(
                "test_plural_forms_wrong_domain"),
            test.test_gettext.GNUTranslationsWithDomainPluralFormsTestCase(
                "test_plural_wrong_context_forms"),
        ]
        return generate_suite(tests, failing_tests, [])
    return tests


run_test(__name__)
