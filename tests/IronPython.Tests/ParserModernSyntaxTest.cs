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
            ScriptEngine engine = PythonTestEngine.Create();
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
            ScriptEngine engine = PythonTestEngine.Create();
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
            ScriptEngine engine = PythonTestEngine.Create();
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
            ScriptEngine engine = PythonTestEngine.Create();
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
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "nested = f'{str('nested')}'\n" +
                "nested_ok = nested == 'nested'\n",
                scope);

            Assert.That(scope.GetVariable<bool>("nested_ok"), Is.True);
        }

        [Test]
        public void ParsesBackslashInsideFStringExpressionString() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "value = f\"{'a\\tb'}\"\n" +
                "backslash_ok = value == 'a\\tb'\n",
                scope);

            Assert.That(scope.GetVariable<bool>("backslash_ok"), Is.True);
        }

        [Test]
        public void ExposesMatchAndPep695NodesInPublicAst() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "import ast\n" +
                "match_tree = ast.parse(\n" +
                "    'match value:\\n'\n" +
                "    '    case [head, *tail] if head:\\n'\n" +
                "    '        pass\\n'\n" +
                ")\n" +
                "match_node = match_tree.body[0]\n" +
                "sequence = match_node.cases[0].pattern\n" +
                "alias = ast.parse(\n" +
                "    'type Pair[T: int = bool] = tuple[T, T]'\n" +
                ").body[0]\n" +
                "box = ast.parse('class Box[T]: pass').body[0]\n" +
                "value = [1, 2, 3]\n" +
                "exec(compile(match_tree, '<match>', 'exec'))\n" +
                "exec(compile(ast.parse(\n" +
                "    'type Pair[T: int = bool] = tuple[T, T]'\n" +
                "), '<alias>', 'exec'))\n" +
                "generic_tree = ast.parse(\n" +
                "    'class Box[T]: pass\\n'\n" +
                "    'def identity[T](value: T) -> T:\\n'\n" +
                "    '    return value\\n'\n" +
                ")\n" +
                "exec(compile(generic_tree, '<generic>', 'exec'))\n" +
                "public_ast_ok = (\n" +
                "    isinstance(match_node, ast.Match)\n" +
                "    and isinstance(sequence, ast.MatchSequence)\n" +
                "    and isinstance(sequence.patterns[0], ast.MatchAs)\n" +
                "    and sequence.patterns[0].name == 'head'\n" +
                "    and isinstance(sequence.patterns[1], ast.MatchStar)\n" +
                "    and sequence.patterns[1].name == 'tail'\n" +
                "    and isinstance(alias, ast.TypeAlias)\n" +
                "    and isinstance(alias.type_params[0], ast.TypeVar)\n" +
                "    and alias.type_params[0].name == 'T'\n" +
                "    and len(box.type_params) == 1\n" +
                "    and all(node.end_lineno is not None\n" +
                "            for node in ast.walk(match_tree)\n" +
                "            if 'end_lineno' in node._attributes)\n" +
                "    and Pair.__type_params__[0].__name__ == 'T'\n" +
                "    and Box.__type_params__[0].__name__ == 'T'\n" +
                "    and identity.__type_params__[0].__name__ == 'T'\n" +
                ")\n",
                scope);

            Assert.That(
                scope.GetVariable<bool>("public_ast_ok"),
                Is.True);
        }

        [Test]
        public void ExposesTemplateStringsInPublicAst() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "import ast\n" +
                "tree = ast.parse(\"t'Hello {name}'\", mode='eval')\n" +
                "template = tree.body\n" +
                "name = 'world'\n" +
                "rendered = eval(compile(tree, '<template>', 'eval'))\n" +
                "template_ast_ok = (\n" +
                "    isinstance(template, ast.TemplateStr)\n" +
                "    and isinstance(template.values[0], ast.Constant)\n" +
                "    and isinstance(template.values[1], ast.Interpolation)\n" +
                "    and template.values[1].conversion == -1\n" +
                "    and rendered.strings == ('Hello ', '')\n" +
                "    and template.values[0].value == 'Hello '\n" +
                ")\n",
                scope);

            Assert.That(scope.GetVariable<bool>("template_ast_ok"), Is.True);
        }

        [Test]
        public void ExposesExceptStarAsTryStarInPublicAst() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "import ast\n" +
                "tree = ast.parse(\n" +
                "    'try:\\n'\n" +
                "    '    pass\\n'\n" +
                "    'except* ValueError:\\n'\n" +
                "    '    pass\\n'\n" +
                ")\n" +
                "statement = tree.body[0]\n" +
                "exec(compile(tree, '<try-star>', 'exec'))\n" +
                "try_star_ok = (\n" +
                "    isinstance(statement, ast.TryStar)\n" +
                "    and len(statement.handlers) == 1\n" +
                "    and isinstance(statement.handlers[0], ast.ExceptHandler)\n" +
                ")\n",
                scope);

            Assert.That(scope.GetVariable<bool>("try_star_ok"), Is.True);
        }
    }
}
