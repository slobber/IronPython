"""Python 3.4 syntax coverage for parser comparisons."""

import collections


def decorator(function):
    def wrapped(*args, **kwargs):
        return function(*args, **kwargs)
    return wrapped


def outer(value):
    captured = value

    def inner(delta=1, *, scale=2):
        nonlocal captured
        captured += delta * scale
        yield from range(captured)

    return inner


@decorator
def annotated(first: int, second: str = "value") -> str:
    return second * first


class Base:
    class_value = 3

    def method(self):
        return self.class_value


class Child(Base, metaclass=type):
    __slots__ = ("value",)

    def __init__(self, value):
        self.value = value

    def __iter__(self):
        for item in self.value:
            if item % 2:
                yield item
            else:
                continue

    @property
    def doubled(self):
        return [item * 2 for item in self.value if item]


def exercise(sequence, **options):
    mapping = {str(index): value for index, value in enumerate(sequence)}
    selected = {value for value in sequence if value > 2}
    ordered = sorted(selected, key=lambda item: (item % 3, -item))
    head, *middle, tail = ordered
    sliced = sequence[1:-1:2]
    text = ", ".join(map(str, middle))
    number = (head + tail) if tail else head

    try:
        with open(__file__, "rb") as stream:
            payload = stream.read(8)
    except OSError as error:
        raise RuntimeError("read failed") from error
    finally:
        payload = payload if "payload" in locals() else b""

    if options.get("branch") == "one":
        result = number
    elif options.get("branch") == "two":
        result = mapping.get(text)
    else:
        result = number

    return {
        "result": result,
        "sliced": sliced,
        "payload": payload,
        "count": len(ordered),
    }


instance = Child(range(12))
pipeline = outer(3)(scale=4)
imported = collections.OrderedDict()
bytes_value = bytes((index & 0xff for index in range(32)))
assert bytes_value[0] == 0
for generated in pipeline:
    imported[generated] = generated ** 2
