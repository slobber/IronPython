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
        public class FunctionType : expr {
            public FunctionType() {
                _fields = PythonTuple.MakeTuple(
                    nameof(argtypes),
                    nameof(returns));
                argtypes = new PythonList();
                returns = null!;
            }

            public FunctionType(
                [NotNone] PythonList argtypes,
                [NotNone] expr returns)
                : this() {
                this.argtypes = argtypes;
                this.returns = returns;
            }

            public PythonList argtypes { get; set; }

            public expr returns { get; set; }

            internal override CompilerExpression Revert()
                => throw PythonOps.ValueError(
                    "FunctionType AST nodes cannot be compiled");
        }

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
                    if (expression.Strings[index].Length > 0) {
                        Constant text = new(expression.Strings[index]);
                        values.Add(text);
                    }
                    if (index < expression.Interpolations.Length) {
                        Interpolation interpolation = new(expression.Interpolations[index]);
                        values.Add(interpolation);
                    }
                }
                ApplyTemplateStringLocations(expression, this);
            }

            public PythonList values { get; set; }

            internal override CompilerExpression Revert() {
                var strings = new System.Collections.Generic.List<string> {
                    string.Empty
                };
                var interpolations =
                    new System.Collections.Generic.List<
                        CompilerTemplateInterpolation>();
                for (int index = 0; index < values.Count; index++) {
                    if (values[index] is Constant text
                        && text.value is string value) {
                        strings[^1] += value;
                    } else if (values[index] is Interpolation interpolation) {
                        interpolations.Add(
                            interpolation.RevertInterpolation());
                        strings.Add(string.Empty);
                    } else {
                        throw PythonOps.TypeError(
                            "TemplateStr.values[{0}] must be a string Constant or Interpolation",
                            index);
                    }
                }

                return new CompilerTemplateStringExpression(
                    strings.ToArray(),
                    interpolations.ToArray());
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
                [Optional] object? str,
                [Optional] int? conversion,
                [Optional] expr? format_spec) : this() {
                this.value = value;
                this.str = str;
                this.conversion = conversion ?? -1;
                this.format_spec = format_spec;
            }

            internal Interpolation(CompilerTemplateInterpolation interpolation) : this() {
                value = Convert(interpolation.Value);
                str = interpolation.Expression;
                conversion = interpolation.Conversion is { Length: 1 }
                    ? interpolation.Conversion[0]
                    : -1;
                format_spec = interpolation.FormatSpec is null
                    ? null
                    : Convert(interpolation.FormatSpec);
            }

            public expr value { get; set; } = null!;

            public object? str { get; set; }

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
                    str as string ?? string.Empty,
                    converted,
                    format_spec?.Revert());
            }
        }
    }
}
