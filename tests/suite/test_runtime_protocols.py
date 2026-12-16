# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

import json
import unittest
from collections.abc import Sequence


class CoroutineCloseTests(unittest.TestCase):
    def test_close_before_start(self):
        calls = []

        async def job():
            calls.append("ran")

        coro = job()
        coro.close()
        coro.close()
        with self.assertRaises(RuntimeError):
            coro.send(None)
        with self.assertRaises(RuntimeError):
            coro.throw(ValueError())
        self.assertEqual(calls, [])

    def test_close_suspended(self):
        calls = []

        class Wait:
            def __await__(self):
                try:
                    yield "paused"
                finally:
                    calls.append("inner")

        async def job():
            try:
                await Wait()
            finally:
                calls.append("cleanup")

        coro = job()
        self.assertEqual(coro.send(None), "paused")
        coro.close()
        coro.close()
        self.assertEqual(calls, ["inner", "cleanup"])
        with self.assertRaises(RuntimeError):
            coro.send(None)

    def test_throw_then_suspend_again(self):
        class Wait:
            def __await__(self):
                yield "paused"

        async def job():
            try:
                await Wait()
            except ValueError:
                await Wait()

        coro = job()
        self.assertEqual(coro.send(None), "paused")
        self.assertEqual(coro.throw(ValueError("retry")), "paused")
        coro.close()

    def test_completed_cannot_restart(self):
        async def job():
            return 42

        coro = job()
        with self.assertRaises(StopIteration) as result:
            coro.send(None)
        self.assertEqual(result.exception.value, 42)
        with self.assertRaises(RuntimeError):
            coro.send(None)


class PatternProtocolTests(unittest.TestCase):
    def test_unrelated_class_names(self):
        for name in ("Mapping", "MutableMapping", "Sequence", "MutableSequence"):
            match type(name, (), {})():
                case {} | [*_]:
                    self.fail(name)

    def test_mapping_get(self):
        calls = []

        class Event(dict):
            def __contains__(self, key):
                raise AssertionError("unexpected membership test")

            def __getitem__(self, key):
                raise AssertionError("unexpected indexing")

            def get(self, key, missing):
                calls.append(key)
                return super().get(key, missing)

        match Event(id=None):
            case {"unknown": _}:
                self.fail("missing key matched")
            case {"id": value}:
                self.assertIsNone(value)
            case _:
                self.fail("present key not matched")
        self.assertEqual(calls, ["unknown", "id"])

    def test_sequence_without_slice(self):
        class Rows(Sequence):
            def __len__(self):
                return 4

            def __getitem__(self, index):
                if not isinstance(index, int):
                    raise TypeError
                return range(4)[index]

        match Rows():
            case [0, *middle, 3]:
                self.assertEqual(middle, [1, 2])
            case _:
                self.fail("sequence did not match")


class JsonAccelerationTests(unittest.TestCase):
    def test_roundtrip(self):
        data = [{"id": 2**48, "label": "\u4e2d\U0001f680", "flags": [True, False, None],
                 "values": [-0.0, 1.25, -2**63], "escaped": '"\\\b\f\n\r\t\x00\x7f'}]
        for ascii_only in (False, True):
            encoded = json.dumps(data, ensure_ascii=ascii_only)
            self.assertEqual(json.loads(encoded), data)
            self.assertEqual(json.loads(encoded.encode()), data)
            self.assertEqual(json.JSONDecoder().raw_decode(" " + encoded + " trailing", 1),
                             (data, len(encoded) + 1))

    def test_fallback(self):
        calls = []
        source = '[{"id":1,"id":2}, NaN, ' + str(2**100) + ']'
        result = json.loads(source, object_pairs_hook=list, parse_constant=calls.append)
        self.assertEqual(result, [[("id", 1), ("id", 2)], None, 2**100])
        self.assertEqual(calls, ["NaN"])
        self.assertEqual(json.loads("[" + str(2**100) + "]"), [2**100])
        self.assertEqual(json.loads('["\\ud800"]'), ["\ud800"])
        with self.assertRaises(json.JSONDecodeError) as error:
            json.loads('{"a": 1, "b": ]')
        self.assertEqual(error.exception.pos, 14)

    def test_encoder_callbacks(self):
        obj = object()
        calls = []
        self.assertEqual(json.dumps([1, obj], default=calls.append), '[1, null]')
        self.assertEqual(calls, [obj])
        with self.assertRaises(ValueError):
            json.dumps([float("nan")], allow_nan=False)
        circular = []
        circular.append(circular)
        with self.assertRaises(ValueError):
            json.dumps(circular)


if __name__ == "__main__":
    unittest.main()
