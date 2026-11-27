// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using IronPython.Hosting;
using IronPython.Runtime;
using Microsoft.Scripting.Hosting;
using NUnit.Framework;

namespace IronPython.Tests {
    [TestFixture]
    public sealed class TokenizerRuntimeTest {
        [Test]
        public void TokenizerIterProducesPythonTokenTuples() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "import _tokenize\n" +
                "lines = iter(['x = 1\\n'])\n" +
                "tokens = list(_tokenize.TokenizerIter(\n" +
                "    lines.__next__, extra_tokens=True))\n" +
                "tokenize_ok = (\n" +
                "    tokens[0] == (1, 'x', (1, 0), (1, 1), 'x = 1\\n')\n" +
                "    and tokens[1][0] == 55\n" +
                "    and tokens[2] == (2, '1', (1, 4), (1, 5), 'x = 1\\n')\n" +
                "    and tokens[-1][0] == 0\n" +
                ")\n",
                scope);

            Assert.That(scope.GetVariable<bool>("tokenize_ok"), Is.True);
        }

        [Test]
        public void TokenizerIterSplitsFormattedAndTemplateStrings() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "import _tokenize, io\n" +
                "def tokenize(source, extra=False):\n" +
                "    return list(_tokenize.TokenizerIter(\n" +
                "        io.StringIO(source).readline,\n" +
                "        extra_tokens=extra,\n" +
                "    ))\n" +
                "f_tokens = tokenize('f\\\"x={value:03}\\\"\\n', True)\n" +
                "t_tokens = tokenize('t\\\"x={value}\\\"\\n', True)\n" +
                "default_tokens = tokenize('f\\\"x={value}\\\"\\n')\n" +
                "quote = chr(39)\n" +
                "nested_source = 'f\\\"{prefix + f' + quote + '[{value}]' + quote + '}\\\"\\n'\n" +
                "nested_tokens = tokenize(nested_source, True)\n" +
                "multiline_tokens = tokenize(\n" +
                "    'f\\\"\\\"\\\"a={\\n'\n" +
                "    '    value + 1\\n'\n" +
                "    '}\\\"\\\"\\\"\\n', True)\n" +
                "tokenizer_checks = [\n" +
                "    [token[0] for token in f_tokens] == [59, 60, 55, 1, 55, 60, 55, 61, 4, 0],\n" +
                "    f_tokens[3][1] == 'value',\n" +
                "    f_tokens[5][1] == '03',\n" +
                "    [token[0] for token in t_tokens][:3] == [62, 63, 55],\n" +
                "    t_tokens[1][1] == 'x=',\n" +
                "    default_tokens[2][0] == 25,\n" +
                "    default_tokens[4][0] == 26,\n" +
                "    [token[0] for token in nested_tokens].count(59) == 2,\n" +
                "    any(token[0] == 66 for token in multiline_tokens),\n" +
                "]\n" +
                "tokenizer_shapes_ok = all(tokenizer_checks)\n",
                scope);

            Assert.That(
                scope.GetVariable<bool>("tokenizer_shapes_ok"),
                Is.True,
                string.Join(
                    ",",
                    scope.GetVariable<PythonList>("tokenizer_checks")));
        }

        [Test]
        public void TokenizerRoundTripsModernSourceAndComments() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "import io, tokenize\n" +
                "value = f'{\"{\"}'\n" +
                "source = b'# comment   \\r\\nx = 1\\r\\n'\n" +
                "tokens = list(tokenize.tokenize(\n" +
                "    io.BytesIO(source).readline))\n" +
                "roundtrip_checks = [\n" +
                "    value == '{',\n" +
                "    tokenize.untokenize(tokens) == source,\n" +
                "    tokens[1].string == '# comment',\n" +
                "    tokens[-2].string == '\\r\\n',\n" +
                "]\n" +
                "roundtrip_ok = all(roundtrip_checks)\n",
                scope);

            Assert.That(
                scope.GetVariable<bool>("roundtrip_ok"),
                Is.True,
                string.Join(
                    ",",
                    scope.GetVariable<PythonList>("roundtrip_checks")));
        }

        [Test]
        public void TokenizerSeparatesStrictAndPythonTokenModes() {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "import io, tokenize\n" +
                "permissive = list(tokenize.generate_tokens(\n" +
                "    io.StringIO('01234').readline))\n" +
                "try:\n" +
                "    list(tokenize._generate_tokens_from_c_tokenizer(\n" +
                "        io.StringIO('01234').readline))\n" +
                "except tokenize.TokenError:\n" +
                "    strict_rejected = True\n" +
                "else:\n" +
                "    strict_rejected = False\n" +
                "mode_ok = (\n" +
                "    permissive[0].string == '01234'\n" +
                "    and strict_rejected\n" +
                ")\n",
                scope);

            Assert.That(
                scope.GetVariable<bool>("mode_ok"),
                Is.True);
        }
    }
}
