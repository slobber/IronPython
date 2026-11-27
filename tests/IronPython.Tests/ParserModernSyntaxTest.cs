// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using IronPython.Hosting;
using Microsoft.Scripting.Hosting;
using NUnit.Framework;

namespace IronPython.Tests {
    [TestFixture]
    public sealed class ParserModernSyntaxTest {
        [Test]
        public void ParsesArbitraryDecoratorExpression() {
            ScriptEngine engine = Python.CreateEngine();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "def identity(value):\n" +
                "    return value\n" +
                "@False or identity\n" +
                "def decorated():\n" +
                "    return 42\n" +
                "decorated_ok = decorated() == 42\n",
                scope);

            Assert.That(
                scope.GetVariable<bool>("decorated_ok"),
                Is.True);
        }

        [Test]
        public void ParsesStarredSubscript() {
            ScriptEngine engine = Python.CreateEngine();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "class Capture:\n" +
                "    def __getitem__(self, item):\n" +
                "        return item\n" +
                "subscript_result = Capture()[*[1], *[2]]\n" +
                "subscript_ok = subscript_result == (1, 2)\n",
                scope);

            Assert.That(
                scope.GetVariable<bool>("subscript_ok"),
                Is.True);
        }

        [Test]
        public void ParsesStarredTypeAnnotation() {
            ScriptEngine engine = Python.CreateEngine();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "type_pack = (int,)\n" +
                "def typed(*args: *type_pack):\n" +
                "    pass\n" +
                "annotation = typed.__annotations__['args']\n" +
                "annotation_ok = annotation is int\n",
                scope);

            Assert.That(
                scope.GetVariable<bool>("annotation_ok"),
                Is.True);
        }

        [Test]
        public void ParsesStarredForIterable() {
            ScriptEngine engine = Python.CreateEngine();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "items = []\n" +
                "for item in *[1], *[2]:\n" +
                "    items.append(item)\n" +
                "for_ok = items == [1, 2]\n",
                scope);

            Assert.That(
                scope.GetVariable<bool>("for_ok"),
                Is.True);
        }

        [Test]
        public void ParsesSameQuoteStringInsideFStringExpression() {
            ScriptEngine engine = Python.CreateEngine();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "nested = f'{str('nested')}'\n" +
                "nested_ok = nested == 'nested'\n",
                scope);

            Assert.That(scope.GetVariable<bool>("nested_ok"), Is.True);
        }

        [Test]
        public void ParsesBackslashInsideFStringExpressionString() {
            ScriptEngine engine = Python.CreateEngine();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "value = f\"{'a\\tb'}\"\n" +
                "backslash_ok = value == 'a\\tb'\n",
                scope);

            Assert.That(scope.GetVariable<bool>("backslash_ok"), Is.True);
        }
    }
}
