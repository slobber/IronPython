// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using IronPython.Runtime;
using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

using Microsoft.Scripting.Runtime;

namespace IronPython.Modules {
    public static partial class PythonRegex {
        [PythonType]
        public sealed class Scanner {
            private readonly CodeContext _context;
            private readonly List<LexiconEntry> _entries = [];

            public Scanner(CodeContext context, [NotNone] object lexicon, int flags = 0) {
                _context = context;
                this.lexicon = lexicon;

                var phrases = new List<object>();
                System.Collections.IEnumerator enumerator = PythonOps.GetEnumerator(lexicon);
                while (enumerator.MoveNext()) {
                    object pair = enumerator.Current;
                    object phrase = PythonOps.GetIndex(context, pair, 0);
                    object? action = PythonOps.GetIndex(context, pair, 1);
                    Pattern pattern = GetPattern(context, phrase, flags);
                    if (pattern._re.GetGroupNumbers().Length != 1) {
                        throw PythonOps.ValueError("Cannot use capturing groups in re.Scanner");
                    }
                    phrases.Add(phrase);
                    _entries.Add(new LexiconEntry(pattern, action));
                }

                scanner = GetPattern(context, CombinePhrases(phrases), flags);
            }

            public object lexicon { get; }

            public Pattern scanner { get; }

            public Match? match { get; private set; }

            public PythonTuple scan([NotNone] object @string) {
                var result = new PythonList();
                int position = 0;
                int length = GetInputLength(@string);

                while (position < length) {
                    Match? found = null;
                    object? action = null;
                    foreach (LexiconEntry entry in _entries) {
                        Match? candidate = entry.Pattern.match(@string, position);
                        if (candidate is not null) {
                            found = candidate;
                            action = entry.Action;
                            break;
                        }
                    }

                    if (found is null || found.end() == position) {
                        break;
                    }

                    object token = Slice(@string, position, found.end() - position);
                    position = found.end();
                    match = found;
                    if (PythonOps.IsCallable(_context, action)) {
                        action = PythonCalls.Call(_context, action!, this, token);
                    }
                    if (action is not null) {
                        result.append(action);
                    }
                }

                return PythonTuple.MakeTuple(result, Slice(@string, position, length - position));
            }

            private static object CombinePhrases(List<object> phrases) {
                if (phrases.Count == 0) {
                    return string.Empty;
                }

                string combined = string.Join("|", phrases.Select(static phrase => $"(?:{GetPhraseText(phrase)})"));
                return phrases[0] is Bytes ? Bytes.Make(Encoding.Latin1.GetBytes(combined)) : combined;
            }

            private static string GetPhraseText(object phrase) {
                return phrase switch {
                    string value => value,
                    ExtensibleString value => value.Value,
                    Bytes value => value.MakeString(),
                    _ => throw PythonOps.TypeError("first argument must be string or compiled pattern"),
                };
            }

            private static int GetInputLength(object input) {
                return input switch {
                    string value => value.Length,
                    Bytes value => value.Count,
                    _ => throw PythonOps.TypeError("expected string or bytes-like object"),
                };
            }

            private static object Slice(object input, int start, int length) {
                return input switch {
                    string value => value.Substring(start, length),
                    Bytes value => new Bytes(value.AsSpan().Slice(start, length).ToArray()),
                    _ => throw PythonOps.TypeError("expected string or bytes-like object"),
                };
            }

            private readonly record struct LexiconEntry(Pattern Pattern, object? Action);
        }
    }
}
