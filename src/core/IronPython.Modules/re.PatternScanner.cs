// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using IronPython.Runtime;
using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

using Microsoft.Scripting.Runtime;

namespace IronPython.Modules {
    public static partial class PythonRegex {
        public partial class Pattern {
            public ScannerView scanner(
                CodeContext context,
                [NotNone] object @string,
                int pos = 0,
                int endpos = -1) {
                string input = ValidateString(@string);
                return new ScannerView(
                    this,
                    @string,
                    FixPosition(input, pos),
                    endpos < 0 ? input.Length : FixPosition(input, endpos));
            }

            [PythonType]
            public sealed class ScannerView {
                private readonly Pattern _pattern;
                private readonly object _string;
                private readonly int _endPos;
                private int _position;

                internal ScannerView(Pattern pattern, object @string, int pos, int endpos) {
                    _pattern = pattern;
                    _string = @string;
                    _position = pos;
                    _endPos = endpos;
                }

                public object pattern => _pattern.pattern;

                public Match? match() {
                    Match? match = _pattern.match(_string, _position, _endPos);
                    if (match is not null) {
                        _position = match.end();
                    }
                    return match;
                }

                public Match? search() {
                    Match? match = _pattern.search(_string, _position, _endPos);
                    if (match is not null) {
                        _position = match.end();
                    }
                    return match;
                }
            }
        }
    }
}
