// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using IronPython.Hosting;
using Microsoft.Scripting;
using Microsoft.Scripting.Hosting;
using NUnit.Framework;

namespace IronPython.Tests {
    [TestFixture]
    public sealed class StructuralPatternMatchingTest {
        [Test]
        public void MatchesLiteralsCapturesAndGuards() {
            ScriptScope scope = Execute(
                "value = 2\n" +
                "result = None\n" +
                "match value:\n" +
                "    case 1:\n" +
                "        result = ('literal', 1)\n" +
                "    case captured if captured > 1:\n" +
                "        result = ('capture', captured)\n" +
                "matched = result == ('capture', 2)\n");

            Assert.That(scope.GetVariable<bool>("matched"), Is.True);
        }

        [Test]
        public void MatchesSequencePatternsWithCaptureAndStar() {
            ScriptScope scope = Execute(
                "match (1, 2, 3, 4):\n" +
                "    case (first, *middle, last) if first == 1 and last == 4:\n" +
                "        result = middle\n" +
                "matched = result == [2, 3]\n");

            Assert.That(scope.GetVariable<bool>("matched"), Is.True);
        }

        [Test]
        public void MatchesMappingPatternsAndRestCapture() {
            ScriptScope scope = Execute(
                "match {'kind': 'point', 'x': 1, 'y': 2}:\n" +
                "    case {'kind': 'point', 'x': x, **rest}:\n" +
                "        result = (x, rest)\n" +
                "    case _:\n" +
                "        result = 'fallback'\n" +
                "matched = result == (1, {'y': 2})\n");

            Assert.That(scope.GetVariable<bool>("matched"), Is.True);
        }

        [Test]
        public void MatchesClassPatternsWithPositionalAndKeywordArguments() {
            ScriptScope scope = Execute(
                "class Point:\n" +
                "    __match_args__ = ('x', 'y')\n" +
                "    def __init__(self, x, y):\n" +
                "        self.x = x\n" +
                "        self.y = y\n" +
                "match Point(0, 2):\n" +
                "    case Point(x=0, y=y):\n" +
                "        result = y\n" +
                "    case Point(x, y):\n" +
                "        result = x + y\n" +
                "matched = result == 2\n");

            Assert.That(scope.GetVariable<bool>("matched"), Is.True);
        }

        [Test]
        public void MatchesAlternativePatternsAndAsCapture() {
            ScriptScope scope = Execute(
                "match 2:\n" +
                "    case (0 | 1 | 2) as value:\n" +
                "        result = value\n" +
                "matched = result == 2\n");

            Assert.That(scope.GetVariable<bool>("matched"), Is.True);
        }

        [Test]
        public void MatchesBareStarAsSequenceCapture() {
            ScriptScope scope = Execute(
                "match [1, 2, 3]:\n" +
                "    case *items:\n" +
                "        result = items\n" +
                "matched = result == [1, 2, 3]\n");

            Assert.That(scope.GetVariable<bool>("matched"), Is.True);
        }

        [Test]
        public void SupportsAssignmentExpressionAsMatchSubject() {
            ScriptScope scope = Execute(
                "match captured := (1, 2):\n" +
                "    case (left, right):\n" +
                "        result = captured == (left, right)\n" +
                "matched = result\n");

            Assert.That(scope.GetVariable<bool>("matched"), Is.True);
        }

        [Test]
        public void RejectsOverlappingClassPositionalAndKeywordAttributesAtRuntime() {
            ScriptScope scope = Execute(
                "class Point:\n" +
                "    __match_args__ = ('x',)\n" +
                "    x = 1\n" +
                "try:\n" +
                "    match Point():\n" +
                "        case Point(x, x=1):\n" +
                "            pass\n" +
                "except TypeError:\n" +
                "    rejected = True\n");

            Assert.That(scope.GetVariable<bool>("rejected"), Is.True);
        }

        [Test]
        public void KeepsMatchAvailableAsAnOrdinaryName() {
            ScriptScope scope = Execute(
                "match = 3\n" +
                "def identity(value):\n" +
                "    return value\n" +
                "matched = match == identity(3)\n");

            Assert.That(scope.GetVariable<bool>("matched"), Is.True);
        }

        [Test]
        public void DoesNotLeakCapturesWhenAnEarlierSubpatternFails() {
            ScriptScope scope = Execute(
                "def classify(value):\n" +
                "    match value:\n" +
                "        case (captured, 3):\n" +
                "            return 'first'\n" +
                "        case _:\n" +
                "            try:\n" +
                "                return captured\n" +
                "            except UnboundLocalError:\n" +
                "                return 'unbound'\n" +
                "matched = classify((1, 2)) == 'unbound'\n");

            Assert.That(scope.GetVariable<bool>("matched"), Is.True);
        }

        [Test]
        public void RetainsCapturesAfterAGuardFails() {
            ScriptScope scope = Execute(
                "def classify(value):\n" +
                "    match value:\n" +
                "        case captured if captured > 10:\n" +
                "            return 'first'\n" +
                "        case _:\n" +
                "            return captured\n" +
                "matched = classify(1) == 1\n");

            Assert.That(scope.GetVariable<bool>("matched"), Is.True);
        }

        [Test]
        public void DoesNotTreatIndexableObjectsAsSequences() {
            ScriptScope scope = Execute(
                "class Lookup:\n" +
                "    def __len__(self):\n" +
                "        return 1\n" +
                "    def __getitem__(self, index):\n" +
                "        return 1\n" +
                "match Lookup():\n" +
                "    case [1]:\n" +
                "        matched = False\n" +
                "    case _:\n" +
                "        matched = True\n");

            Assert.That(scope.GetVariable<bool>("matched"), Is.True);
        }

        [TestCase("match value:\n    case f'{value}':\n        pass\n")]
        [TestCase("match value:\n    case (x, x):\n        pass\n")]
        [TestCase("match value:\n    case (1 as x) | (2 as y):\n        pass\n")]
        [TestCase("match value:\n    case captured:\n        pass\n    case _:\n        pass\n")]
        [TestCase("match value:\n    case [*head, *tail]:\n        pass\n")]
        [TestCase("match value:\n    case {1: x, True: y}:\n        pass\n")]
        public void RejectsInvalidPatterns(string source) {
            ScriptEngine engine = PythonTestEngine.Create();
            Assert.Throws<SyntaxErrorException>(
                () => engine.CreateScriptSourceFromString(source, SourceCodeKind.Statements).Compile());
        }

        private static ScriptScope Execute(string source) {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(source, scope);
            return scope;
        }
    }
}
