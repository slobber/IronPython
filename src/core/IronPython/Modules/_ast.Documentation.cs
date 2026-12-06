// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Collections.Generic;

namespace IronPython.Modules {
    internal static class AstDocumentation {
        internal static readonly string[] ModernExprOrder = {
            "BoolOp", "NamedExpr", "BinOp", "UnaryOp", "Lambda",
            "IfExp", "Dict", "Set", "ListComp", "SetComp",
            "DictComp", "GeneratorExp", "Await", "Yield",
            "YieldFrom", "Compare", "Call", "FormattedValue",
            "Interpolation", "JoinedStr", "TemplateStr", "Constant",
            "Attribute", "Subscript", "Starred", "Name", "List",
            "Tuple", "Slice",
        };

        private const string Expr =
            "expr = BoolOp(boolop op, expr* values)\n"
            + "     | NamedExpr(expr target, expr value)\n"
            + "     | BinOp(expr left, operator op, expr right)\n"
            + "     | UnaryOp(unaryop op, expr operand)\n"
            + "     | Lambda(arguments args, expr body)\n"
            + "     | IfExp(expr test, expr body, expr orelse)\n"
            + "     | Dict(expr?* keys, expr* values)\n"
            + "     | Set(expr* elts)\n"
            + "     | ListComp(expr elt, comprehension* generators)\n"
            + "     | SetComp(expr elt, comprehension* generators)\n"
            + "     | DictComp(expr key, expr? value, comprehension* generators)\n"
            + "     | GeneratorExp(expr elt, comprehension* generators)\n"
            + "     | Await(expr value)\n"
            + "     | Yield(expr? value)\n"
            + "     | YieldFrom(expr value)\n"
            + "     | Compare(expr left, cmpop* ops, expr* comparators)\n"
            + "     | Call(expr func, expr* args, keyword* keywords)\n"
            + "     | FormattedValue(expr value, int conversion, expr? format_spec)\n"
            + "     | Interpolation(expr value, constant str, int conversion, expr? format_spec)\n"
            + "     | JoinedStr(expr* values)\n"
            + "     | TemplateStr(expr* values)\n"
            + "     | Constant(constant value, string? kind)\n"
            + "     | Subscript(expr value, expr slice, expr_context ctx)\n"
            + "     | Starred(expr value, expr_context ctx)\n"
            + "     | Name(identifier id, expr_context ctx)\n"
            + "     | List(expr* elts, expr_context ctx)\n"
            + "     | Tuple(expr* elts, expr_context ctx)\n"
            + "     | Slice(expr? lower, expr? upper, expr? step)";

        private static readonly Dictionary<string, string> Documents =
            new() {
                ["expr"] = Expr,
                ["cmpop"] = "cmpop = Eq | NotEq | Lt | LtE | Gt | GtE | Is | IsNot | In | NotIn",
                ["BoolOp"] = "BoolOp(boolop op, expr* values)",
                ["NamedExpr"] = "NamedExpr(expr target, expr value)",
                ["BinOp"] = "BinOp(expr left, operator op, expr right)",
                ["UnaryOp"] = "UnaryOp(unaryop op, expr operand)",
                ["Lambda"] = "Lambda(arguments args, expr body)",
                ["IfExp"] = "IfExp(expr test, expr body, expr orelse)",
                ["Dict"] = "Dict(expr?* keys, expr* values)",
                ["Set"] = "Set(expr* elts)",
                ["ListComp"] = "ListComp(expr elt, comprehension* generators)",
                ["SetComp"] = "SetComp(expr elt, comprehension* generators)",
                ["DictComp"] = "DictComp(expr key, expr? value, comprehension* generators)",
                ["GeneratorExp"] = "GeneratorExp(expr elt, comprehension* generators)",
                ["Await"] = "Await(expr value)",
                ["Yield"] = "Yield(expr? value)",
                ["YieldFrom"] = "YieldFrom(expr value)",
                ["Compare"] = "Compare(expr left, cmpop* ops, expr* comparators)",
                ["Call"] = "Call(expr func, expr* args, keyword* keywords)",
                ["FormattedValue"] = "FormattedValue(expr value, int conversion, expr? format_spec)",
                ["Interpolation"] = "Interpolation(expr value, constant str, int conversion, expr? format_spec)",
                ["JoinedStr"] = "JoinedStr(expr* values)",
                ["TemplateStr"] = "TemplateStr(expr* values)",
                ["Constant"] = "Constant(constant value, string? kind)",
                ["Attribute"] = "Attribute(expr value, identifier attr, expr_context ctx)",
                ["Subscript"] = "Subscript(expr value, expr slice, expr_context ctx)",
                ["Starred"] = "Starred(expr value, expr_context ctx)",
                ["Name"] = "Name(identifier id, expr_context ctx)",
                ["List"] = "List(expr* elts, expr_context ctx)",
                ["Tuple"] = "Tuple(expr* elts, expr_context ctx)",
                ["Slice"] = "Slice(expr? lower, expr? upper, expr? step)",
                ["GtE"] = "GtE",
                ["withitem"] = "withitem(expr context_expr, expr? optional_vars)",
            };

        internal static string? GetDocumentation(string typeName)
            => Documents.TryGetValue(typeName, out string? result)
                ? result
                : null;

        internal static bool IsModernExprName(string typeName)
            => System.Array.IndexOf(ModernExprOrder, typeName) >= 0;

        internal static int GetModernExprOrder(string typeName)
            => System.Array.IndexOf(ModernExprOrder, typeName);
    }
}
