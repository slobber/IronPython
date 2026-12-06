// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

namespace IronPython.Compiler.Ast {
    public sealed class MatchCase : Node {
        public MatchCase(Pattern pattern, Expression? guard, Statement body) {
            Pattern = pattern;
            Guard = guard;
            Body = body;
        }

        public Pattern Pattern { get; }

        public Expression? Guard { get; }

        public Statement Body { get; }

        public int HeaderIndex { get; set; }

        public override void Walk(PythonWalker walker) {
            if (walker.Walk(this)) {
                Pattern.Walk(walker);
                Guard?.Walk(walker);
                Body.Walk(walker);
            }
            walker.PostWalk(this);
        }
    }
}
