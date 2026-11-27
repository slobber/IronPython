// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using IronPython.Hosting;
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
                "    and tokens[1][0] == 22\n" +
                "    and tokens[2] == (2, '1', (1, 4), (1, 5), 'x = 1\\n')\n" +
                "    and tokens[-1][0] == 0\n" +
                ")\n",
                scope);

            Assert.That(scope.GetVariable<bool>("tokenize_ok"), Is.True);
        }
    }
}
