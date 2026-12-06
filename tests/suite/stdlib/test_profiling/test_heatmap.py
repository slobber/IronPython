# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

from test.support import has_subprocess_support

from iptest import generate_suite, run_test

from test.test_profiling import test_heatmap


def load_tests(loader, standard_tests, pattern):
    tests = loader.loadTestsFromModule(test_heatmap, pattern=pattern)
    skip_tests = []
    if not has_subprocess_support:
        skip_tests = [
            test_heatmap.TestHeatmapCollectorExport(
                "test_export_index_contains_file_references"),
            test_heatmap.TestHeatmapCollectorSetStats(
                "test_set_stats_accepts_kwargs"),
            test_heatmap.TestHeatmapCollectorSetStats(
                "test_set_stats_includes_system_info"),
            test_heatmap.TestHeatmapCollectorSetStats(
                "test_set_stats_stores_all_parameters"),
            test_heatmap.TestHeatmapCollectorSetStats(
                "test_set_stats_with_none_error_rate"),
        ]
    return generate_suite(tests, [], skip_tests)


run_test(__name__)
