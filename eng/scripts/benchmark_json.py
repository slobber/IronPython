"""Run with ipy eng/scripts/benchmark_json.py using the bundled test package."""
from statistics import median
from test.support.import_helper import import_fresh_module
from time import perf_counter


def measure(operation, payload):
    for _ in range(3):
        operation(payload)
    samples = []
    for _ in range(9):
        start = perf_counter()
        operation(payload)
        samples.append((perf_counter() - start) * 1000)
    return median(samples)


def main():
    pure = import_fresh_module("json", blocked=["_json"])
    fast = import_fresh_module("json", fresh=["_json"])
    assert pure.scanner.c_make_scanner is None and fast.scanner.c_make_scanner
    assert pure.encoder.c_make_encoder is None and fast.encoder.c_make_encoder
    for label, rows in (
        ("telemetry", [{"id": i, "label": "Device-" + str(i), "active": True,
                        "value": i * 0.125, "flags": [0, None, "ok"]} for i in range(1000)]),
        ("orders", [{"id": 2**48 + i, "customer": "\u5ba2\u6237" + str(i),
                     "lines": [{"qty": 2, "price": 99.5}]} for i in range(1000)]),
    ):
        text = pure.dumps(rows)
        assert fast.dumps(rows) == text
        assert pure.loads(text) == fast.loads(text) == rows
        print(label, len(text), "bytes")
        for name, payload in (("loads", text), ("dumps", rows)):
            baseline = measure(getattr(pure, name), payload)
            accelerated = measure(getattr(fast, name), payload)
            print(f"{name}: pure {baseline:.3f} ms, accelerated {accelerated:.3f} ms, {baseline/accelerated:.2f}x")


if __name__ == "__main__":
    main()
