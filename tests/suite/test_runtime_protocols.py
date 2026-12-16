# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the Apache 2.0 License.
# See the LICENSE file in the project root for more information.

import asyncio
import csv
import datetime
import gc
import io
import json
import os
import re
import sys
import tempfile
from pathlib import Path
import unittest
import weakref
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


class BuiltinCacheTests(unittest.TestCase):
    def test_profile_uses_current_receiver(self):
        def invoke(read):
            return read()

        def profile(frame, event, arg):
            if event in ("c_call", "c_return") and getattr(arg, "__name__", None) == "read":
                if arg.__self__ is first or arg.__self__ is second:
                    events.append((event, arg.__self__))

        events = []
        with io.BufferedReader(io.BytesIO(b"a")) as first, io.BufferedReader(io.BytesIO(b"b")) as second:
            previous = sys.getprofile()
            try:
                sys.setprofile(profile)
                for stream in (first, second):
                    invoke(stream.read)
            finally:
                sys.setprofile(previous)
            self.assertEqual(events, [("c_call", first), ("c_return", first),
                                      ("c_call", second), ("c_return", second)])

    def test_cached_read_does_not_retain_first_receiver(self):
        def invoke(read):
            return read()

        def probe():
            with io.BufferedReader(io.BytesIO(b"abc")) as stream:
                self.assertEqual(invoke(stream.read), b"abc")
                return weakref.ref(stream)

        refs = [probe() for _ in range(4)]
        gc.collect()
        gc.collect()
        self.assertTrue(all(ref() is None for ref in refs))


class JsonAccelerationTests(unittest.TestCase):
    def test_exact_escapes(self):
        text = 'a"\\\b\f\n\r\t\x00\x1f\x7f\u4e2d\U0001f680\ud800z'
        prefix = r'a\"\\\b\f\n\r\t\u0000\u001f'
        for ascii_only, tail in [(True, r'\u007f\u4e2d\ud83d\ude80\ud800z'),
                                 (False, '\x7f\u4e2d\U0001f680\ud800z')]:
            quoted = '"' + prefix + tail + '"'
            self.assertEqual(json.dumps(text, ensure_ascii=ascii_only), quoted)
            self.assertEqual(json.dumps({text: text}, ensure_ascii=ascii_only),
                             '{' + quoted + ': ' + quoted + '}')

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


class AsyncRuntimeTests(unittest.TestCase):
    def test_shared_future(self):
        async def exercise():
            future = asyncio.get_running_loop().create_future()

            async def read(index):
                return index, await future

            tasks = [asyncio.create_task(read(i)) for i in range(8)]
            await asyncio.sleep(0)
            future.set_result(17)
            values = await asyncio.wait_for(asyncio.gather(*tasks), timeout=5)
            self.assertEqual(values, [(i, 17) for i in range(8)])
            self.assertFalse(hasattr(future, "__ironpython_future_state__"))

        asyncio.run(exercise())

    def test_nested_cancel_and_timeout(self):
        events = []

        async def inner():
            try:
                await asyncio.sleep(30)
            finally:
                events.append("inner")

        async def outer():
            try:
                await inner()
            finally:
                events.append("outer")

        async def exercise():
            task = asyncio.create_task(outer())
            await asyncio.sleep(0)
            task.cancel("cancel batch")
            with self.assertRaises(asyncio.CancelledError) as caught:
                await task
            self.assertEqual(caught.exception.args, ("cancel batch",))
            self.assertEqual(events, ["inner", "outer"])
            events.clear()
            with self.assertRaises(TimeoutError):
                async with asyncio.timeout(0.01):
                    await outer()
            self.assertEqual(events, ["inner", "outer"])
            self.assertEqual(asyncio.current_task().cancelling(), 0)

        asyncio.run(exercise())

    def test_nested_fault_and_coroutine_reuse(self):
        async def fail():
            await asyncio.sleep(0)
            raise ValueError("inner fault")

        async def exercise():
            coro = fail()
            with self.assertRaisesRegex(ValueError, "inner fault"):
                await coro
            with self.assertRaises(RuntimeError):
                await coro

        asyncio.run(exercise())


class ManagedLibraryTests(unittest.TestCase):
    def test_csv_runs_and_field_limits(self):
        old = csv.field_size_limit(4096)
        try:
            row = ["a" * 4096, 'a,\n"b"\0', "c\\d"]
            output = io.StringIO(newline="")
            count = csv.writer(output, lineterminator="\r").writerow(row)
            self.assertEqual(count, len(output.getvalue()))
            output.seek(0)
            self.assertEqual(next(csv.reader(output)), row)
            with self.assertRaises(csv.Error):
                next(csv.reader(['"' + "a" * 4097 + '"']))
            self.assertEqual(next(csv.reader([',1,"1"'], quoting=csv.QUOTE_STRINGS)), [None, 1.0, "1"])
        finally:
            csv.field_size_limit(old)

    def test_regex_cache(self):
        pattern = re.compile("sensor-[0-9]+")
        self.assertIs(re.compile("sensor-[0-9]+"), pattern)
        re.purge()
        self.assertIsNot(re.compile("sensor-[0-9]+"), pattern)
        self.assertTrue(pattern.fullmatch("sensor-23"))

    def test_datetime_precision(self):
        value = datetime.datetime(2024, 2, 29, 13, 4, 2, 123999, tzinfo=datetime.timezone.utc)
        self.assertEqual(value.isoformat(timespec="milliseconds"), "2024-02-29T13:04:02.123+00:00")
        self.assertEqual(value.isoformat(" ", "microseconds"), "2024-02-29 13:04:02.123999+00:00")
        self.assertEqual(datetime.date.fromordinal(value.toordinal()), value.date())
        with self.assertRaises(ValueError):
            value.isoformat(timespec="days")

    def test_json_byte_encodings(self):
        text = '[{"key":"\u4e2d","id":4294967297}]'
        for codec in ("utf-8", "utf-8-sig", "utf-16", "utf-32"):
            self.assertEqual(json.loads(text.encode(codec)), json.loads(text))
        self.assertEqual(json.loads(b"[1]", parse_int=str), ["1"])
        self.assertEqual(json.loads(bytearray(b"[true]")), [True])
        with self.assertRaises(UnicodeDecodeError):
            json.loads(b'["\xff"]')
        with self.assertRaises(json.JSONDecodeError):
            json.loads(b'[]{}')

    def test_json_keys_across_rows(self):
        data = br'[{"a":1,"b":2},{"\u0061":3,"b":4},{"b":5,"a":6},{"a":7,"a":8}]'
        rows = json.loads(data)
        self.assertEqual(rows, [{"a": 1, "b": 2}, {"a": 3, "b": 4}, {"b": 5, "a": 6}, {"a": 8}])
        self.assertIs(next(iter(rows[0])), next(iter(rows[1])))

    @unittest.skipUnless(sys.platform == "win32" and sys.implementation.name == "ironpython",
                         "requires Windows .NET file APIs")
    def test_windows_link_predicates(self):
        from System.IO import Directory, File
        from System import UnauthorizedAccessException

        with tempfile.TemporaryDirectory() as directory:
            base = Path(directory)
            target = base / "target"
            target.mkdir()
            link = base / "link"
            broken = base / "missing"
            try:
                Directory.CreateSymbolicLink(str(link), str(target))
            except UnauthorizedAccessException:
                self.skipTest("symbolic link creation requires developer mode or privilege")
            try:
                self.assertTrue(link.is_symlink())
                self.assertFalse(link.is_junction())
                self.assertTrue(link.is_dir())
                self.assertFalse(link.is_dir(follow_symlinks=False))
                File.CreateSymbolicLink(str(broken), str(base / "absent"))
                try:
                    self.assertTrue(os.path.lexists(broken))
                    self.assertFalse(broken.exists())
                    self.assertTrue(broken.is_symlink())
                    self.assertFalse(broken.is_file())
                    self.assertFalse(broken.is_file(follow_symlinks=False))
                    with self.assertRaises(FileNotFoundError):
                        broken.stat()
                finally:
                    File.Delete(str(broken))
            finally:
                Directory.Delete(str(link))

    def test_path_predicates(self):
        with tempfile.TemporaryDirectory() as directory:
            base = Path(directory)
            path = base / "item"
            self.assertFalse(path.exists())
            self.assertFalse(path.is_symlink())
            self.assertFalse(path.is_junction())
            with (base / "item").open("wb") as stream:
                stream.write(b"ok")
            self.assertTrue(base.is_dir())
            self.assertTrue(path.exists())
            self.assertTrue(path.is_file())
            self.assertEqual(path.read_bytes(), b"ok")
            path.unlink()
            self.assertFalse(path.exists())


if __name__ == "__main__":
    unittest.main()
