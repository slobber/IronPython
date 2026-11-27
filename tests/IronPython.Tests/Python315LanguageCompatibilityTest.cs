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
            ScriptEngine engine = Python.CreateEngine();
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
        public void SupportsGeneralizedUnpackingAndZipStrict() {
            ScriptEngine engine = Python.CreateEngine();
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
            ScriptEngine engine = Python.CreateEngine();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "caught = False\n" +
                "try:\n" +
                "    raise KeyError('missing')\n" +
                "except TypeError, KeyError as exc:\n" +
                "    caught = type(exc) is KeyError\n" +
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
            ScriptEngine engine = Python.CreateEngine();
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
            ScriptEngine engine = Python.CreateEngine();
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
            ScriptEngine engine = Python.CreateEngine();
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
            ScriptEngine engine = Python.CreateEngine();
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
    }
}
