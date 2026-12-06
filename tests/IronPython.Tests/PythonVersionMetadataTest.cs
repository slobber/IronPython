// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using System;
using IronPython.Hosting;
using Microsoft.Scripting.Hosting;
using NUnit.Framework;

namespace IronPython.Tests {
    [TestFixture]
    public sealed class PythonVersionMetadataTest {
        [Test]
        public void SeparatesLanguageAndProductVersions() {
            ScriptEngine engine = Python.CreateEngine();
            ScriptScope scope = engine.CreateScope();
            engine.Execute(
                "import sys\n" +
                "language_ok = (" +
                "sys.version_info[:3] == (3, 15, 2) and " +
                "sys.version_info.releaselevel == 'final' and " +
                "sys.version_info.serial == 0)\n" +
                "implementation_ok = (" +
                "sys.implementation.name == 'ironpython' and " +
                "sys.implementation.version.releaselevel == 'alpha' and " +
                "sys.implementation.version.serial == 1)\n",
                scope);

            Assert.Multiple(() => {
                Assert.That(engine.LanguageVersion, Is.EqualTo(new Version(3, 15, 2)));
                Assert.That(scope.GetVariable<bool>("language_ok"), Is.True);
                Assert.That(scope.GetVariable<bool>("implementation_ok"), Is.True);
            });
        }
    }
}
