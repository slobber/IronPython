// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Diagnostics;

using Microsoft.Scripting;
using Microsoft.Scripting.Utils;

using IronPython.Runtime.Operations;

namespace IronPython.Runtime {
    /// <summary>
    /// Provides a representation and parsing for the default formatting specification.  This is used
    /// by object.__format__, int.__format__, long.__format__, and float.__format__ to do the common
    /// format spec parsing.
    ///
    /// The default specification is:
    ///
    /// format_spec =  [[fill]align][sign][#][0][width][,][.precision][type]
    /// fill        =  a character other than }
    /// align       =  "&lt;" | "&gt;" | "=" | "^"
    /// sign        =  "+" | "-" | " "
    /// width       =  integer
    /// precision   =  integer
    /// type        =  "b" | "c" | "d" | "e" | "E" | "f" | "F" | "g" | "G" | "n" | "o" | "x" | "X" | "%"
    /// </summary>
    internal class StringFormatSpec {
        internal readonly char? Fill, Alignment, Sign, Type;
        internal readonly string FillText;
        internal readonly int? Width, Precision;
        internal readonly bool AlternateForm, ThousandsComma, ThousandsUnderscore;
        internal readonly bool NegativeZeroCoercion;
        internal readonly bool FractionalComma, FractionalUnderscore;
        internal readonly bool IsEmpty;

        private StringFormatSpec(char? fill, string fillText, char? alignment, char? sign, int? width, bool thousandsComma, bool thousandsUnderscore, bool negativeZeroCoercion, bool fractionalComma, bool fractionalUnderscore, int? precision, char? type, bool alternateForm, bool isEmpty) {
            Fill = fill;
            FillText = fillText;
            Alignment = alignment;
            Sign = sign;
            Width = width;
            ThousandsComma = thousandsComma;
            ThousandsUnderscore = thousandsUnderscore;
            NegativeZeroCoercion = negativeZeroCoercion;
            FractionalComma = fractionalComma;
            FractionalUnderscore = fractionalUnderscore;
            Precision = precision;
            Type = type;
            AlternateForm = alternateForm;
            IsEmpty = isEmpty;
        }

        internal string TypeRepr => (0x20 < Type && Type < 0x80) ? Type.ToString() : $"\\x{(int)Type:x}";

        /// <summary>
        /// Parses a format spec and returns a new StringFormatSpec object.
        /// </summary>
        internal static StringFormatSpec/*!*/ FromString(
            string/*!*/ formatSpec,
            string objectType = null) {
            Assert.NotNull(formatSpec);

            char? fill = null, sign = null, align = null, type = null;
            string fillText = " ";
            int? width = null, precision = null;
            bool alternateForm = false, thousandsComma = false;
            bool negativeZeroCoercion = false;
            bool thousandsUnderscore = false;
            bool fractionalComma = false, fractionalUnderscore = false;
            bool isEmpty = formatSpec.Length == 0;

            int curOffset = 0;
            // check 2nd character for alignment first, then 1st character
            if (formatSpec.Length >= 3
                && char.IsHighSurrogate(formatSpec[0])
                && char.IsLowSurrogate(formatSpec[1])
                && IsAlignment(formatSpec[2])) {
                fillText = formatSpec.Substring(0, 2);
                align = formatSpec[2];
                curOffset = 3;
            } else if (formatSpec.Length >= 2 && IsAlignment(formatSpec[1])) {
                fill = formatSpec[0];
                fillText = formatSpec.Substring(0, 1);
                align = formatSpec[1];
                curOffset = 2;
            } else if (formatSpec.Length >= 1 && IsAlignment(formatSpec[0])) {
                align = formatSpec[0];
                curOffset = 1;
            }

            // read sign
            if (curOffset != formatSpec.Length &&
                (formatSpec[curOffset] == '+' ||
                 formatSpec[curOffset] == '-' ||
                 formatSpec[curOffset] == ' ')) {
                sign = formatSpec[curOffset++];
            }

            if (curOffset != formatSpec.Length
                && formatSpec[curOffset] == 'z') {
                negativeZeroCoercion = true;
                curOffset++;
            }

            // include 0b, 0x, etc...
            if (curOffset != formatSpec.Length &&
                formatSpec[curOffset] == '#') {
                alternateForm = true;
                curOffset++;
            }

            // zero padding
            if (curOffset != formatSpec.Length &&
                formatSpec[curOffset] == '0') {
                if (curOffset + 1 < formatSpec.Length
                    && char.IsDigit(formatSpec[curOffset + 1])) {
                    if (align == null) {
                        align = '=';
                    }
                    if (fill is null && fillText == " ") {
                        fill = '0';
                        fillText = "0";
                    }
                    curOffset++;
                } else {
                    width = 0;
                    curOffset++;
                }
            }

            // read width
            if (curOffset != formatSpec.Length &&
                char.IsDigit(formatSpec[curOffset])) {
                width = ParseInt(formatSpec, ref curOffset);
            }

            // read optional comma
            if (curOffset != formatSpec.Length &&
                formatSpec[curOffset] == ',') {
                thousandsComma = true;
                curOffset++;
            }

            // read optional underscore
            if (curOffset != formatSpec.Length &&
                formatSpec[curOffset] == '_') {
                thousandsUnderscore = true;
                curOffset++;
                if (thousandsComma || curOffset != formatSpec.Length && formatSpec[curOffset] == ',') {
                    throw PythonOps.ValueError("Cannot specify both ',' and '_'.");
                }
            }

            // read precision
            if (curOffset != formatSpec.Length &&
                formatSpec[curOffset] == '.') {
                curOffset++;

                if (curOffset != formatSpec.Length
                    && char.IsDigit(formatSpec[curOffset])) {
                    try {
                        precision = ParseInt(formatSpec, ref curOffset);
                    } catch (OverflowException) {
                        throw PythonOps.ValueError("Too many decimal digits in format string");
                    }
                } else if (curOffset == formatSpec.Length
                    || formatSpec[curOffset] is not '_' and not ',') {
                    throw PythonOps.ValueError("Format specifier missing precision");
                }

                while (curOffset != formatSpec.Length
                    && formatSpec[curOffset] is '_' or ',') {
                    if (fractionalComma || fractionalUnderscore) {
                        throw PythonOps.ValueError(
                            "Cannot specify both ',' and '_'.");
                    }
                    if (formatSpec[curOffset] == ',') {
                        fractionalComma = true;
                    } else {
                        fractionalUnderscore = true;
                    }
                    curOffset++;
                }
            }

            // read type
            if (curOffset != formatSpec.Length) {
                type = formatSpec[curOffset++];

                if (thousandsComma) {
                    switch (type) {
                        // integer types
                        case 'd':
                            break;
                        // floating point types
                        case 'e':
                        case 'E':
                        case 'f':
                        case 'F':
                        case 'g':
                        case 'G':
                        case '%':
                            break;
                        default:
                            throw PythonOps.ValueError("Cannot specify ',' with '{0}'.", type);
                    }
                } else if (thousandsUnderscore) {
                    switch (type) {
                        // integer types
                        case 'b':
                        case 'd':
                        case 'o':
                        case 'x':
                        case 'X':
                            break;
                        // floating point types
                        case 'e':
                        case 'E':
                        case 'f':
                        case 'F':
                        case 'g':
                        case 'G':
                        case '%':
                            break;
                        default:
                            throw PythonOps.ValueError("Cannot specify '_' with '{0}'.", type);
                    }
                }
            }

            if (curOffset != formatSpec.Length) {
                throw InvalidFormatSpecifier(formatSpec, objectType);
            }

            if (negativeZeroCoercion
                && type is not ('e' or 'E' or 'f' or 'F' or 'g' or 'G' or '%')) {
                throw PythonOps.ValueError(
                    "Negative zero coercion (z) not allowed");
            }

            if ((fractionalComma || fractionalUnderscore)
                && type is not ('e' or 'E' or 'f' or 'F' or 'g' or 'G' or '%')) {
                throw PythonOps.ValueError(
                    "Cannot specify '{0}' with '{1}'.",
                    fractionalComma ? ',' : '_',
                    type);
            }

            return new StringFormatSpec(
                fill ?? (fillText.Length == 2 ? '\0' : null),
                fillText,
                align,
                sign,
                width,
                thousandsComma,
                thousandsUnderscore,
                negativeZeroCoercion,
                fractionalComma,
                fractionalUnderscore,
                precision,
                type,
                alternateForm,
                isEmpty
            );

            static bool IsAlignment(char c) => c is '<' or '>' or '=' or '^';
        }

        private static Exception InvalidFormatSpecifier(
            string formatSpec,
            string objectType) {
            return objectType is null
                ? PythonOps.ValueError(
                    "Invalid format specifier '{0}'",
                    formatSpec)
                : PythonOps.ValueError(
                    "Invalid format specifier '{0}' for object of type '{1}'",
                    formatSpec,
                    objectType);
        }

        internal string/*!*/ AlignText(string/*!*/ text) {
            Assert.NotNull(text);

            if (Width != null) {
                int width = Width.Value;

                if (text.Length < width) {
                    int headerLen = 0, footerLen = 0;
                    int fillLength = width - text.Length;

                    switch (Alignment) {
                        case null:
                        case '<': footerLen = fillLength; break;
                        case '=':
                        case '>': headerLen = fillLength; break;
                        case '^':
                            headerLen = footerLen = fillLength / 2;
                            if ((fillLength & 0x01) != 0) {
                                footerLen++;
                            }
                            break;
                    }

                    if (headerLen != 0) {
                        text = string.Concat(
                            Enumerable.Repeat(FillText, headerLen))
                            + text;
                    }

                    if (footerLen != 0) {
                        text += string.Concat(
                            Enumerable.Repeat(FillText, footerLen));
                    }
                }
            }
            return text;
        }

        internal string/*!*/ AlignNumericText(string/*!*/ text, bool isZero, bool isPos) {
            Assert.NotNull(text);

            char? sign = GetSign(isZero, isPos);
            string type = GetTypeString();

            if (Width != null) {
                int width = Width.Value;

                if (text.Length < width) {
                    int headerLen = 0, footerLen = 0;
                    int fillLength = width - text.Length;

                    if (sign != null) {
                        fillLength--;
                    }
                    if (type != null) {
                        fillLength -= type.Length;
                    }

                    if (Alignment != '=' && sign != null) {
                        text = sign.Value + type + text;
                        sign = null;
                        type = null;
                    }

                    switch (Alignment) {
                        case '<': footerLen = fillLength; break;
                        case '=': headerLen = fillLength; break;
                        case null:
                        case '>': headerLen = fillLength; break;
                        case '^':
                            headerLen = footerLen = fillLength / 2;
                            if ((fillLength & 0x01) != 0) {
                                footerLen++;
                            }
                            break;
                    }

                    if (headerLen != 0) {
                        string ssign = sign.HasValue ? sign.Value.ToString() : "";
                        string padding = string.Concat(
                            Enumerable.Repeat(FillText, headerLen));
                        if (FillText == " ") {
                            text = ssign + padding + type + text;
                        } else {
                            text = ssign + type + padding + text;
                        }
                    } else {
                        if (sign != null) {
                            text = sign.Value + text;
                        }
                        if (type != null) {
                            text = type + text;
                        }
                    }

                    if (footerLen != 0) {
                        text += string.Concat(
                            Enumerable.Repeat(FillText, footerLen));
                    }
                } else {
                    text = FinishText(text, sign, type);
                }
            } else {
                text = FinishText(text, sign, type);
            }


            return text;
        }

        private static string FinishText(string text, char? sign, string type) {
            if (sign != null) {
                text = sign.Value + type + text;
            } else if (type != null) {
                text = type + text;
            }
            return text;
        }

        private string GetTypeString() {
            string type = null;
            if (AlternateForm) {
                switch (Type) {
                    case 'X': type = "0X"; break;
                    case 'x': type = "0x"; break;
                    case 'o': type = "0o"; break;
                    case 'b': type = "0b"; break;
                }
            }
            return type;
        }

        private char? GetSign(bool isZero, bool isPos) {
            switch (Sign) {
                case ' ':
                    if (isPos || isZero) {
                        return ' ';
                    } else {
                        return '-';
                    }
                case '+':
                    if (isPos || isZero) {
                        return '+';
                    } else {
                        return '-';
                    }
                default:
                case '-':
                    if (!isPos && !isZero) {
                        return '-';
                    }
                    break;
            }
            return null;
        }

        private static int? ParseInt(string/*!*/ formatSpec, ref int curOffset) {
            int? value = null;
            int start = curOffset;
            do {
                curOffset++;
            } while (curOffset < formatSpec.Length && char.IsDigit(formatSpec[curOffset]));

            if (start != curOffset) {
                try {
                    value = int.Parse(formatSpec.Substring(start, curOffset - start));
                } catch (OverflowException) {
                    throw PythonOps.ValueError("Too many decimal digits in format string");
                }
            }
            return value;
        }
    }
}
