// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;

using IronPython.Runtime;

namespace IronPython.Modules {
    public static partial class _ast {
        internal static void SetAliasLocation(
            alias alias,
            int start,
            int end) {
            if (_conversionGlobalParent is null
                || start < 0
                || end < start) {
                return;
            }

            alias.SetSourceSpan(start, end);
        }

        internal static int FindAsNameEnd(
            int searchStart,
            int statementEnd,
            string asname) {
            if (_conversionSource is null
                || searchStart < 0
                || statementEnd > _conversionSource.Length) {
                return -1;
            }

            int asIndex = _conversionSource.IndexOf(
                "as",
                searchStart,
                statementEnd - searchStart,
                StringComparison.Ordinal);
            if (asIndex < 0) {
                return -1;
            }

            int nameStart = asIndex + 2;
            while (nameStart < statementEnd
                && char.IsWhiteSpace(_conversionSource[nameStart])) {
                nameStart++;
            }
            return Math.Min(
                statementEnd,
                nameStart + asname.Length);
        }

        internal static int FindAliasStart(
            int searchStart,
            int statementEnd,
            string name) {
            if (_conversionSource is null) {
                return -1;
            }
            return _conversionSource.IndexOf(
                name,
                searchStart,
                statementEnd - searchStart,
                StringComparison.Ordinal);
        }

        internal static void SetAliasesFromSource(
            PythonList aliases,
            int searchStart,
            int statementEnd) {
            for (int i = 0; i < aliases.Count; i++) {
                alias alias = (alias)aliases[i]!;
                string name = alias.name ?? string.Empty;
                int start = FindAliasStart(
                    searchStart,
                    statementEnd,
                    name);
                if (start < 0) {
                    continue;
                }

                int end = alias.asname is null
                    ? start + name.Length
                    : FindAsNameEnd(
                        start + name.Length,
                        statementEnd,
                        alias.asname);
                if (end < 0) {
                    end = start + name.Length;
                }
                SetAliasLocation(alias, start, end);
                searchStart = end;
            }
        }
    }
}
