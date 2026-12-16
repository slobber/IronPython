"""Run with ipy eng/scripts/benchmark_runtime.py from the checkout root."""
from System import GC

import csv
import datetime
import io
import json
from pathlib import Path
import re
from statistics import median
from time import perf_counter


def measure(name, operation):
    expected = operation()
    samples = []
    allocations = []
    for _ in range(25):
        before = GC.GetAllocatedBytesForCurrentThread()
        started = perf_counter()
        result = operation()
        samples.append((perf_counter() - started) * 1000)
        allocations.append(GC.GetAllocatedBytesForCurrentThread() - before)
        assert result == expected
    print(f"{name}: {median(samples[10:]):.3f} ms {median(allocations[10:])} bytes")


def main():
    text = ('93,"north, building 4",temperature-probe-0000123,18.25\r\n' * 5000)
    patterns = [f"sensor-{i:03d}:[0-9]+" for i in range(160)]
    instant = datetime.datetime(2024, 2, 29, 17, 25, 10, 123456)
    payload = json.dumps([{"id": 2**40 + i, "label": "测点", "value": i / 8}
                          for i in range(5000)], ensure_ascii=False).encode()
    rows = [{"id": 2**40 + i, "label": '测点 "A"\n', "count": -i} for i in range(5000)]
    paths = [Path("src"), Path("README.md"), Path("missing-runtime-probe")] * 500
    measure("csv rows", lambda: list(csv.reader(io.StringIO(text))))
    measure("regex 160 patterns", lambda: sum(re.search(p, "sensor-037:123") is not None
                                               for _ in range(10) for p in patterns))
    measure("datetime iso", lambda: [instant.isoformat() for _ in range(5000)])
    measure("date ordinal", lambda: [instant.toordinal() for _ in range(5000)])
    measure("json bytes", lambda: json.loads(payload))
    measure("json dumps ascii", lambda: json.dumps(rows))
    measure("json dumps unicode", lambda: json.dumps(rows, ensure_ascii=False))
    measure("pathlib exists", lambda: [p.exists() for p in paths])
    measure("pathlib is_file", lambda: [p.is_file() for p in paths])


if __name__ == "__main__":
    main()
