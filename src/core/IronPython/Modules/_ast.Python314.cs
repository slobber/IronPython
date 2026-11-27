// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable
#pragma warning disable IPY01

using System;
using System.Runtime.InteropServices;

using IronPython.Runtime;
using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

using Microsoft.Scripting;
using Microsoft.Scripting.Utils;

using CompilerExpression = IronPython.Compiler.Ast.Expression;
using CompilerTemplateInterpolation = IronPython.Compiler.Ast.TemplateInterpolation;
using CompilerTemplateStringExpression = IronPython.Compiler.Ast.TemplateStringExpression;

namespace IronPython.Modules {
    public static partial class _ast {
        [PythonType]
        public class TryStar : Try {
            public TryStar() {
            }

            public TryStar(
                PythonList body,
                PythonList handlers,
                PythonList orelse,
                PythonList finalbody,
                [Optional] int? lineno,
                [Optional] int? col_offset)
                : base(body, handlers, orelse, finalbody, lineno, col_offset) {
            }

            internal TryStar(IronPython.Compiler.Ast.TryStatement statement)
                : base(statement) {
            }

            protected override bool IsStarNode => true;
        }

        [PythonType]
        public class TemplateStr : expr {
            public TemplateStr() {
                _fields = PythonTuple.MakeTuple(nameof(values));
                values = new PythonList();
            }

            public TemplateStr([NotNone] PythonList values) : this() {
                this.values = values;
            }

            internal TemplateStr(CompilerTemplateStringExpression expression) : this() {
                for (int index = 0; index < expression.Strings.Length; index++) {
                    Constant text = new(expression.Strings[index]);
                    text.SetSourceLocation(expression);
                    values.Add(text);
                    if (index < expression.Interpolations.Length) {
                        Interpolation interpolation = new(expression.Interpolations[index]);
                        interpolation.SetSourceLocation(expression);
                        values.Add(interpolation);
                    }
                }
            }

            public PythonList values { get; set; }

            internal override CompilerExpression Revert() {
                if (values.Count == 0 || values.Count % 2 == 0) {
                    throw PythonOps.ValueError(
                        "TemplateStr.values must contain text and interpolation nodes");
                }

                int interpolationCount = (values.Count - 1) / 2;
                string[] strings = new string[interpolationCount + 1];
                CompilerTemplateInterpolation[] interpolations =
                    new CompilerTemplateInterpolation[interpolationCount];
                for (int index = 0; index < strings.Length; index++) {
                    if (values[index * 2] is not Constant text
                        || text.value is not string value) {
                        throw PythonOps.TypeError(
                            "TemplateStr.values[{0}] must be a string Constant",
                            index * 2);
                    }
                    strings[index] = value;
                    if (index < interpolationCount) {
                        if (values[index * 2 + 1] is not Interpolation interpolation) {
                            throw PythonOps.TypeError(
                                "TemplateStr.values[{0}] must be an Interpolation",
                                index * 2 + 1);
                        }
                        interpolations[index] = interpolation.RevertInterpolation();
                    }
                }

                return new CompilerTemplateStringExpression(strings, interpolations);
            }
        }

        [PythonType]
        public class Interpolation : expr {
            public Interpolation() {
                _fields = PythonTuple.MakeTuple(
                    nameof(value),
                    nameof(str),
                    nameof(conversion),
                    nameof(format_spec));
                conversion = -1;
            }

            public Interpolation(
                [NotNone] expr value,
                [Optional] expr? str,
                [Optional] int? conversion,
                [Optional] expr? format_spec) : this() {
                this.value = value;
                this.str = str;
                this.conversion = conversion ?? -1;
                this.format_spec = format_spec;
            }

            internal Interpolation(CompilerTemplateInterpolation interpolation) : this() {
                value = Convert(interpolation.Value);
                str = new Constant(interpolation.Expression);
                conversion = interpolation.Conversion is { Length: 1 }
                    ? interpolation.Conversion[0]
                    : -1;
                format_spec = interpolation.FormatSpec is null
                    ? null
                    : Convert(interpolation.FormatSpec);
            }

            public expr value { get; set; } = null!;

            public expr? str { get; set; }

            public int conversion { get; set; }

            public expr? format_spec { get; set; }

            internal CompilerTemplateInterpolation RevertInterpolation() {
                string? converted = conversion switch {
                    -1 => null,
                    >= char.MinValue and <= char.MaxValue =>
                        ((char)conversion).ToString(),
                    _ => throw PythonOps.ValueError(
                        "Interpolation.conversion must be -1 or a character")
                };
                return new CompilerTemplateInterpolation(
                    value.Revert(),
                    (str as Constant)?.value as string ?? string.Empty,
                    converted,
                    format_spec?.Revert());
            }
        }
    }
}
