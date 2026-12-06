// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using IronPython.Hosting;
using Microsoft.Scripting.Hosting;
using NUnit.Framework;

namespace IronPython.Tests {
    [TestFixture]
    public sealed class LazyImportRuntimeTest {
        [Test]
        public void ImportsModuleOnlyWhenValueIsUsed() {
            ScriptScope scope = Execute(
                "import sys\n" +
                "module_name = 'colorsys'\n" +
                "lazy import colorsys; not_loaded = module_name not in sys.modules\n" +
                "rgb = colorsys.hsv_to_rgb(0, 1, 1)\n" +
                "loaded = module_name in sys.modules\n");

            Assert.That(scope.GetVariable<bool>("not_loaded"), Is.True);
            Assert.That(scope.GetVariable<bool>("loaded"), Is.True);
        }

        [Test]
        public void ImportsFromMemberOnlyWhenValueIsUsed() {
            ScriptScope scope = Execute(
                "import sys\n" +
                "module_name = 'colorsys'\n" +
                "lazy from colorsys import hsv_to_rgb\n" +
                "not_loaded = module_name not in sys.modules\n" +
                "rgb = hsv_to_rgb(0, 1, 1)\n" +
                "loaded = module_name in sys.modules\n");

            Assert.That(scope.GetVariable<bool>("not_loaded"), Is.True);
            Assert.That(scope.GetVariable<bool>("loaded"), Is.True);
        }

        private static ScriptScope Execute(string source) {
            ScriptEngine engine = PythonTestEngine.Create();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(source, scope);
            return scope;
        }
    }
}
