// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using IronPython.Hosting;
using Microsoft.Scripting.Hosting;
using NUnit.Framework;

namespace IronPython.Tests {
    [TestFixture]
    public sealed class Python315LanguageCompatibilityTest {
        [Test]
        public void SupportsCoreModernLanguageFeatures() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "walrus = (value := 3)\n" +
                "def positional(value, /, other):\n" +
                "    return value + other\n" +
                "positional_ok = positional(1, 2) == 3\n" +
                "debug = 42\n" +
                "debug_text = f'{debug = }'\n" +
                "merged = {'a': 1} | {'b': 2}\n" +
                "updated = {'a': 1}\n" +
                "updated |= {'b': 2}\n" +
                "merged_ok = merged == {'a': 1, 'b': 2}\n" +
                "updated_ok = updated == {'a': 1, 'b': 2}\n" +
                "number = 1_000\n" +
                "items = []\n" +
                "for item in range(3):\n" +
                "    try:\n" +
                "        continue\n" +
                "    finally:\n" +
                "        items.append(item)\n" +
                "finally_ok = items == [0, 1, 2]\n",
                scope);

            Assert.Multiple(() => {
                Assert.That(scope.GetVariable<int>("walrus"), Is.EqualTo(3));
                Assert.That(scope.GetVariable<bool>("positional_ok"), Is.True);
                Assert.That(
                    scope.GetVariable<string>("debug_text"),
                    Is.EqualTo("debug = 42"));
                Assert.That(
                    scope.GetVariable<bool>("merged_ok"),
                    Is.True);
                Assert.That(
                    scope.GetVariable<bool>("updated_ok"),
                    Is.True);
                Assert.That(scope.GetVariable<int>("number"), Is.EqualTo(1000));
                Assert.That(
                    scope.GetVariable<bool>("finally_ok"),
                    Is.True);
            });
        }

        [Test]
        public void PositionalOnlyNamesRemainAvailableToKeywordDictionary() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "class Capture:\n" +
                "    def collect(self, /, **kwargs):\n" +
                "        return kwargs\n" +
                "positional_name_ok = (\n" +
                "    Capture().collect(self=42) == {'self': 42}\n" +
                ")\n",
                scope);

            Assert.That(
                scope.GetVariable<bool>("positional_name_ok"),
                Is.True);
        }

        [Test]
        public void SupportsGeneralizedUnpackingAndZipStrict() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "merged = [0, *[1, 2], 3]\n" +
                "mapping = {'a': 1, **{'b': 2}}\n" +
                "zipped = list(zip([1], [2], strict=True))\n" +
                "merged_ok = merged == [0, 1, 2, 3]\n" +
                "mapping_ok = mapping == {'a': 1, 'b': 2}\n" +
                "zipped_ok = zipped == [(1, 2)]\n" +
                "zip_error = None\n" +
                "try:\n" +
                "    list(zip([1], [2, 3], strict=True))\n" +
                "except ValueError as exc:\n" +
                "    zip_error = type(exc).__name__\n",
                scope);

            Assert.Multiple(() => {
                Assert.That(
                    scope.GetVariable<bool>("merged_ok"),
                    Is.True);
                Assert.That(
                    scope.GetVariable<bool>("mapping_ok"),
                    Is.True);
                Assert.That(
                    scope.GetVariable<bool>("zipped_ok"),
                    Is.True);
                Assert.That(
                    scope.GetVariable<string>("zip_error"),
                    Is.EqualTo("ValueError"));
            });
        }

        [Test]
        public void SupportsBracketlessExceptListsAndFrozenDict() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "caught = False\n" +
                "try:\n" +
                "    raise KeyError('missing')\n" +
                "except TypeError, KeyError:\n" +
                "    caught = True\n" +
                "frozen = frozendict({'a': 1})\n" +
                "frozen_ok = frozen == {'a': 1}\n" +
                "marker = sentinel('marker')\n" +
                "sentinel_ok = marker is not sentinel('marker')\n" +
                "import re\n" +
                "absolute_end_ok = re.fullmatch('a\\\\z', 'a') is not None\n",
                scope);

            Assert.Multiple(() => {
                Assert.That(scope.GetVariable<bool>("caught"), Is.True);
                Assert.That(scope.GetVariable<bool>("frozen_ok"), Is.True);
                Assert.That(scope.GetVariable<bool>("sentinel_ok"), Is.True);
                Assert.That(
                    scope.GetVariable<bool>("absolute_end_ok"),
                    Is.True);
            });
        }

        [Test]
        public void SupportsParenthesizedContextManagers() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "events = []\n" +
                "class CM:\n" +
                "    def __init__(self, name):\n" +
                "        self.name = name\n" +
                "    def __enter__(self):\n" +
                "        events.append('enter-' + self.name)\n" +
                "        return self.name\n" +
                "    def __exit__(self, *args):\n" +
                "        events.append('exit-' + self.name)\n" +
                "with (\n" +
                "    CM('a') as first,\n" +
                "    CM('b') as second,\n" +
                "):\n" +
                "    values = (first, second)\n" +
                "context_ok = (\n" +
                "    values == ('a', 'b')\n" +
                "    and events == ['enter-a', 'enter-b', 'exit-b', 'exit-a']\n" +
                ")\n",
                scope);

            Assert.That(scope.GetVariable<bool>("context_ok"), Is.True);
        }

        [Test]
        public void SupportsTemplateStrings() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "from string.templatelib import Template, Interpolation\n" +
                "template = t'value={1 + 1!r:03}'\n" +
                "interpolation = template.interpolations[0]\n" +
                "template_ok = (\n" +
                "    isinstance(template, Template)\n" +
                "    and template.strings == ('value=', '')\n" +
                "    and template.values == (2,)\n" +
                "    and isinstance(interpolation, Interpolation)\n" +
                "    and interpolation.expression == '1 + 1'\n" +
                "    and interpolation.conversion == 'r'\n" +
                "    and interpolation.format_spec == '03'\n" +
                ")\n",
                scope);

            Assert.That(scope.GetVariable<bool>("template_ok"), Is.True);
        }

        [Test]
        public void SupportsMetaclassIterationAndSetName() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "class Meta(type):\n" +
                "    def __iter__(cls):\n" +
                "        return iter((1, 2))\n" +
                "class Values(metaclass=Meta):\n" +
                "    pass\n" +
                "class Descriptor:\n" +
                "    def __set_name__(self, owner, name):\n" +
                "        self.owner = owner\n" +
                "        self.name = name\n" +
                "class Owner:\n" +
                "    value = Descriptor()\n" +
                "import enum\n" +
                "metaclass_ok = (\n" +
                "    list(Values) == [1, 2]\n" +
                "    and [member.name for member in enum.FlagBoundary]\n" +
                "        == ['STRICT', 'CONFORM', 'EJECT', 'KEEP']\n" +
                "    and Owner.value.owner is Owner\n" +
                "    and Owner.value.name == 'value'\n" +
                ")\n",
                scope);

            Assert.That(scope.GetVariable<bool>("metaclass_ok"), Is.True);
        }

        [Test]
        public void PreservesDictionaryInsertionOrder() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "values = {}\n" +
                "for index in range(32):\n" +
                "    values[str(index)] = index\n" +
                "values['2'] = 20\n" +
                "del values['4']\n" +
                "values['4'] = 40\n" +
                "keys = list(values)\n" +
                "dictionary_order_ok = (\n" +
                "    keys[:4] == ['0', '1', '2', '3']\n" +
                "    and keys[-1] == '4'\n" +
                "    and values['2'] == 20\n" +
                "    and values['4'] == 40\n" +
                ")\n",
                scope);

            Assert.That(
                scope.GetVariable<bool>("dictionary_order_ok"),
                Is.True);
        }

        [Test]
        public void NormalizesEncodingNames() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "from _codecs import _normalize_encoding\n" +
                "normalize_ok = (\n" +
                "    _normalize_encoding('utf_8') == 'utf_8'\n" +
                "    and _normalize_encoding('  UTF -- 8  ') == 'UTF_8'\n" +
                "    and _normalize_encoding('utf.8') == 'utf.8'\n" +
                "    and _normalize_encoding('utf...8') == 'utf...8'\n" +
                "    and _normalize_encoding('utf\u00e9\u20ac\\U0010ffff-8') == 'utf_8'\n" +
                ")\n",
                scope);

            Assert.That(scope.GetVariable<bool>("normalize_ok"), Is.True);
        }

        [Test]
        public void AstParseValidatesNormalizedIdentifiers() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "import ast\n" +
                "ascii_tree = ast.parse('value = 1')\n" +
                "unicode_tree = ast.parse('变量 = 1')\n" +
                "identifier_ok = (\n" +
                "    ascii_tree.body[0].targets[0].id == 'value'\n" +
                "    and unicode_tree.body[0].targets[0].id == '变量'\n" +
                ")\n" +
                "try:\n" +
                "    ast.parse('Ｔｒｕｅ = 1')\n" +
                "except ValueError as error:\n" +
                "    rejected_ok = str(error) == (\n" +
                "        \"identifier field can't represent 'True' constant\"\n" +
                "    )\n" +
                "else:\n" +
                "    rejected_ok = False\n",
                scope);

            Assert.That(scope.GetVariable<bool>("identifier_ok"), Is.True);
            Assert.That(scope.GetVariable<bool>("rejected_ok"), Is.True);
        }

        [Test]
        public void ExposesSubprocessStartupFlags() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "import sys\n" +
                "if sys.platform == 'win32':\n" +
                "    import subprocess\n" +
                "    subprocess_flags_ok = (\n" +
                "        subprocess.STARTF_FORCEONFEEDBACK == 0x40\n" +
                "        and subprocess.STARTF_FORCEOFFFEEDBACK == 0x80\n" +
                "    )\n" +
                "else:\n" +
                "    subprocess_flags_ok = True\n",
                scope);

            Assert.That(
                scope.GetVariable<bool>("subprocess_flags_ok"),
                Is.True);
        }

        [Test]
        public void ExposesCurrentException() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "import sys\n" +
                "no_exception = sys.exception() is None\n" +
                "try:\n" +
                "    raise ValueError('handled')\n" +
                "except ValueError as error:\n" +
                "    current_exception = sys.exception() is error\n" +
                "restored_exception = sys.exception() is None\n",
                scope);

            Assert.Multiple(() => {
                Assert.That(
                    scope.GetVariable<bool>("no_exception"),
                    Is.True);
                Assert.That(
                    scope.GetVariable<bool>("current_exception"),
                    Is.True);
                Assert.That(
                    scope.GetVariable<bool>("restored_exception"),
                    Is.True);
            });
        }

        [Test]
        public void ResolvesLocalePseudoEncoding() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "import io\n" +
                "stream = io.TextIOWrapper(io.BytesIO(b'abc'), encoding='locale')\n" +
                "locale_encoding_ok = stream.encoding != 'locale' and stream.read() == 'abc'\n",
                scope);

            Assert.That(
                scope.GetVariable<bool>("locale_encoding_ok"),
                Is.True);
        }

        [Test]
        public void ImportsClrNamespacesThroughMetaPath() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "import System\n" +
                "clr_import_ok = (\n" +
                "    System.Environment.Version.Major >= 10\n" +
                "    and System.String is not None\n" +
                "    and System.__spec__.name == 'System'\n" +
                "    and System.__loader__.__class__.__name__ == 'ClrImporter'\n" +
                ")\n",
                scope);

            Assert.That(scope.GetVariable<bool>("clr_import_ok"), Is.True);
        }

        [Test]
        public void ExposesModernFunctionAndStandardLibraryMetadata() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "import functools\n" +
                "import os\n" +
                "import sys\n" +
                "@functools.singledispatch\n" +
                "def render(value):\n" +
                "    return 'object'\n" +
                "@render.register\n" +
                "def _(value: int):\n" +
                "    return 'integer'\n" +
                "register_ok = render(1) == 'integer'\n" +
                "annotate_ok = callable(render.registry[int].__annotate__)\n" +
                "stdlib_os_ok = 'os' in sys.stdlib_module_names\n" +
                "stdlib_types_ok = 'types' in sys.stdlib_module_names\n" +
                "stdlib_path_ok = any(path.endswith('IronPython.StdLib' + os.sep + 'lib') for path in sys.path)\n",
                scope);

            Assert.Multiple(() => {
                Assert.That(scope.GetVariable<bool>("register_ok"), Is.True);
                Assert.That(scope.GetVariable<bool>("annotate_ok"), Is.True);
                Assert.That(scope.GetVariable<bool>("stdlib_os_ok"), Is.True);
                Assert.That(scope.GetVariable<bool>("stdlib_types_ok"), Is.True);
                Assert.That(scope.GetVariable<bool>("stdlib_path_ok"), Is.True);
            });
        }

        [Test]
        public void SupportsDeferredGenericAnnotationsAndTypePickling() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "import annotationlib, pickle, typing\n" +
                "def unresolved(value: typing.Annotated[missing, '']):\n" +
                "    pass\n" +
                "annotation = annotationlib.get_annotations(\n" +
                "    unresolved,\n" +
                "    format=annotationlib.Format.FORWARDREF,\n" +
                ")['value']\n" +
                "Ts = typing.TypeVarTuple('Ts')\n" +
                "packed = typing.Annotated[tuple[*Ts], 'meta']\n" +
                "union = int | str\n" +
                "tuple_alias = typing.Tuple[int, ...]\n" +
                "roundtrip_ok = (\n" +
                "    typing.get_origin(annotation) is typing.Annotated\n" +
                "    and annotation.__origin__.__class__.__name__ == 'ForwardRef'\n" +
                "    and packed.__parameters__[0].__name__ == 'Ts'\n" +
                "    and packed[int] == typing.Annotated[tuple[int], 'meta']\n" +
                "    and pickle.loads(pickle.dumps(union)) == union\n" +
                "    and pickle.loads(pickle.dumps(tuple_alias)) == tuple_alias\n" +
                ")\n",
                scope);

            Assert.That(scope.GetVariable<bool>("roundtrip_ok"), Is.True);
        }

        [Test]
        public void SupportsPep695TypeParametersAndAliases() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "class Box[T: int = bool]:\n" +
                "    value: T\n" +
                "T = 'outer'\n" +
                "type Pair[T] = tuple[T, T]\n" +
                "def identity[T](value: T) -> T:\n" +
                "    return value\n" +
                "class_parameter = Box.__type_params__[0]\n" +
                "type_parameters_ok = (\n" +
                "    class_parameter.__name__ == 'T'\n" +
                "    and class_parameter.__bound__ is int\n" +
                "    and class_parameter.__default__ is bool\n" +
                "    and repr(Box[int]) == 'Box[int]'\n" +
                "    and 'T' not in Box.__dict__\n" +
                "    and Pair.__type_params__[0].__name__ == 'T'\n" +
                "    and repr(Pair[int]) == 'Pair[int]'\n" +
                "    and Pair.__value__.__origin__ is tuple\n" +
                "    and identity.__type_params__[0].__name__ == 'T'\n" +
                "    and identity.__annotations__['return'] is identity.__type_params__[0]\n" +
                "    and T == 'outer'\n" +
                "    and identity(3) == 3\n" +
                ")\n",
                scope);

            Assert.That(
                scope.GetVariable<bool>("type_parameters_ok"),
                Is.True);
        }

        [Test]
        public void SupportsUnpackingInComprehensions() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "list_result = [*values for values in ([1, 2], [], [3])]\n" +
                "set_result = {*values for values in ([1, 2], [2, 3])}\n" +
                "dict_result = {**value for value in ({'a': 1}, {'b': 2})}\n" +
                "generator_result = list(\n" +
                "    *value for value in ([1, 2], [], [3])\n" +
                ")\n" +
                "type Recursive = dict[str, Recursive]\n" +
                "unpacking_ok = (\n" +
                "    list_result == [1, 2, 3]\n" +
                "    and set_result == {1, 2, 3}\n" +
                "    and dict_result == {'a': 1, 'b': 2}\n" +
                "    and generator_result == [1, 2, 3]\n" +
                "    and Recursive.__name__ == 'Recursive'\n" +
                ")\n",
                scope);

            Assert.That(
                scope.GetVariable<bool>("unpacking_ok"),
                Is.True);
        }

        [Test]
        public void TypeParametersAreNotInheritedOrRecursive() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "class Generic[T]:\n" +
                "    pass\n" +
                "class Plain:\n" +
                "    pass\n" +
                "class Derived(Generic):\n" +
                "    pass\n" +
                "import typing\n" +
                "type_parameters_ok = (\n" +
                "    Generic.__type_params__[0].__name__ == 'T'\n" +
                "    and Plain.__type_params__ == ()\n" +
                "    and Derived.__type_params__ == ()\n" +
                "    and type.__type_params__ == ()\n" +
                "    and not isinstance(None, typing.Iterable)\n" +
                "    and isinstance([], typing.Iterable)\n" +
                "    and issubclass(list, typing.Iterable)\n" +
                "    and not issubclass(int, typing.Iterable)\n" +
                "    and (setattr(Plain, '__type_params__', 'custom') is None)\n" +
                "    and Plain.__type_params__ == 'custom'\n" +
                ")\n",
                scope);

            Assert.That(
                scope.GetVariable<bool>("type_parameters_ok"),
                Is.True);
        }

        [Test]
        public void PopulatesClassAnnotationsForDataclasses() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "from dataclasses import dataclass, fields\n" +
                "@dataclass(frozen=True, kw_only=True)\n" +
                "class Point:\n" +
                "    x: int = 0\n" +
                "    y: int = 0\n" +
                "point = Point(x=1, y=2)\n" +
                "dataclass_ok = (\n" +
                "    point.x == 1\n" +
                "    and point.y == 2\n" +
                "    and Point.__annotations__ == {'x': int, 'y': int}\n" +
                "    and [field.name for field in fields(Point)] == ['x', 'y']\n" +
                ")\n",
                scope);

            Assert.That(
                scope.GetVariable<bool>("dataclass_ok"),
                Is.True);
        }

        [Test]
        public void SupportsModernRuntimeHelperModules() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "import _opcode, _sysconfig, _thread, time\n" +
                "timers_ok = all(\n" +
                "    isinstance(value, int) and value > 0\n" +
                "    for value in (\n" +
                "        time.time_ns(), time.perf_counter_ns(),\n" +
                "        time.process_time_ns(), time.thread_time_ns()\n" +
                "    )\n" +
                ")\n" +
                "thread_values = []\n" +
                "thread_handle = _thread._make_thread_handle(-1)\n" +
                "_thread.start_joinable_thread(\n" +
                "    lambda: thread_values.append(1),\n" +
                "    thread_handle,\n" +
                "    daemon=True,\n" +
                ")\n" +
                "thread_handle.join()\n" +
                "def code_replace_probe():\n" +
                "    return 1\n" +
                "replaced_code = code_replace_probe.__code__.replace(\n" +
                "    co_flags=code_replace_probe.__code__.co_flags | 32\n" +
                ")\n" +
                "runtime_helpers_ok = (\n" +
                "    timers_ok\n" +
                "    and thread_values == [1]\n" +
                "    and thread_handle.is_done()\n" +
                "    and _opcode.get_executor(object(), 0) is None\n" +
                "    and _sysconfig.config_vars()['VERSION'] == '3.15'\n" +
                "    and replaced_code.co_flags == 32\n" +
                "    and 'prefix'.removeprefix('pre') == 'fix'\n" +
                "    and 'suffix'.removesuffix('fix') == 'suf'\n" +
                "    and 'SOABI' in _sysconfig.config_vars()\n" +
                ")\n",
                scope);

            Assert.That(
                scope.GetVariable<bool>("runtime_helpers_ok"),
                Is.True);
        }

        [Test]
        public void SupportsExceptionGroups() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "group = ExceptionGroup(\n" +
                "    'failures', [ValueError(1), TypeError(2)]\n" +
                ")\n" +
                "base_group = BaseExceptionGroup(\n" +
                "    'base', [KeyboardInterrupt()]\n" +
                ")\n" +
                "match, rest = group.split(ValueError)\n" +
                "exception_groups_ok = (\n" +
                "    type(group) is ExceptionGroup\n" +
                "    and len(group.exceptions) == 2\n" +
                "    and str(group) == 'failures (2 sub-exceptions)'\n" +
                "    and type(base_group) is BaseExceptionGroup\n" +
                "    and match.subgroup(ValueError) is match\n" +
                "    and type(rest) is ExceptionGroup\n" +
                "    and len(rest.exceptions) == 1\n" +
                ")\n",
                scope);

            Assert.That(
                scope.GetVariable<bool>("exception_groups_ok"),
                Is.True);
        }

        [Test]
        public void SupportsExceptStarHandlers() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "handled = []\n" +
                "try:\n" +
                "    raise ExceptionGroup('group', [\n" +
                "        ValueError('value'),\n" +
                "        TypeError('type'),\n" +
                "    ])\n" +
                "except* ValueError as error:\n" +
                "    handled.append((str(error), error.exceptions))\n" +
                "except* TypeError as error:\n" +
                "    handled.append((str(error), error.exceptions))\n" +
                "except_star_ok = (\n" +
                "    len(handled) == 2\n" +
                "    and handled[0][0] == 'group (1 sub-exception)'\n" +
                "    and type(handled[0][1][0]) is ValueError\n" +
                "    and handled[1][0] == 'group (1 sub-exception)'\n" +
                "    and type(handled[1][1][0]) is TypeError\n" +
                ")\n",
                scope);

            Assert.That(scope.GetVariable<bool>("except_star_ok"), Is.True);
        }

        [Test]
        public void SupportsFutureAnnotationsAndModuleGetAttr() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "from __future__ import annotations\n" +
                "annotated: MissingType\n" +
                "annotations_ok = __annotations__['annotated'] == 'MissingType'\n" +
                "import types\n" +
                "module = types.ModuleType('dynamic')\n" +
                "module.__getattr__ = lambda name: name.upper()\n" +
                "module_getattr_ok = module.answer == 'ANSWER'\n",
                scope);

            Assert.Multiple(() => {
                Assert.That(
                    scope.GetVariable<bool>("annotations_ok"),
                    Is.True);
                Assert.That(
                    scope.GetVariable<bool>("module_getattr_ok"),
                    Is.True);
            });
        }

        [Test]
        public void ArrayUnicodeDeprecationWarningUsesCurrentRuntime() {
            PythonTestEngine.Create();
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "import array, warnings\n" +
                "with warnings.catch_warnings(record=True) as caught:\n" +
                "    warnings.simplefilter('always')\n" +
                "    array.array('u')\n" +
                "warning_count = len(caught)\n" +
                "warning_category = (\n" +
                "    caught[0].category.__name__ if caught else None\n" +
                ")\n",
                scope);

            Assert.Multiple(() => {
                Assert.That(
                    scope.GetVariable<int>("warning_count"),
                    Is.EqualTo(1));
                Assert.That(
                    scope.GetVariable<string>("warning_category"),
                    Is.EqualTo("DeprecationWarning"));
            });
        }
    }
}
