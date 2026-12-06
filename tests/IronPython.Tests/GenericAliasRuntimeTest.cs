// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using IronPython.Hosting;
using Microsoft.Scripting.Hosting;
using NUnit.Framework;

namespace IronPython.Tests {
    [TestFixture]
    public sealed class GenericAliasRuntimeTest {
        [Test]
        public void CreatesAndCallsBuiltinGenericAlias() {
            ScriptScope scope = Execute(
                "from types import GenericAlias\n" +
                "alias = list[int]\n" +
                "alias_ok = (\n" +
                "    isinstance(alias, GenericAlias)\n" +
                "    and alias.__origin__ is list\n" +
                "    and alias.__args__ == (int,)\n" +
                ")\n" +
                "instance_ok = alias([1, 2]) == [1, 2]\n");

            Assert.That(scope.GetVariable<bool>("alias_ok"), Is.True);
            Assert.That(scope.GetVariable<bool>("instance_ok"), Is.True);
        }

        [Test]
        public void CreatesUnionType() {
            ScriptScope scope = Execute(
                "import types\n" +
                "union = int | str\n" +
                "union_ok = (\n" +
                "    type(union) is types.UnionType\n" +
                "    and union.__args__ == (int, str)\n" +
                "    and repr(union) == 'int | str'\n" +
                ")\n");

            Assert.That(scope.GetVariable<bool>("union_ok"), Is.True);
        }

        [Test]
        public void SubscriptsAbstractCollectionTypes() {
            ScriptScope scope = Execute(
                "from collections.abc import Callable, Iterator\n" +
                "iterator = Iterator[None]\n" +
                "callback = Callable[[], object]\n" +
                "aliases_ok = (\n" +
                "    iterator.__args__ == (None,)\n" +
                "    and callback.__args__ == (object,)\n" +
                ")\n");

            Assert.That(scope.GetVariable<bool>("aliases_ok"), Is.True);
        }

        private static ScriptScope Execute(string source) {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(source, scope);
            return scope;
        }
    }
}
