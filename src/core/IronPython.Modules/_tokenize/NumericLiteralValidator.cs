// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;

namespace IronPython.Modules {
    internal static class NumericLiteralValidator {
        public static bool IsValid(string text) {
            if (text.Length == 0) {
                return false;
            }

            bool imaginary = text[^1] is 'j' or 'J';
            ReadOnlySpan<char> literal = imaginary
                ? text.AsSpan(0, text.Length - 1)
                : text.AsSpan();
            if (literal.Length == 0) {
                return false;
            }

            if (literal.Length > 2 && literal[0] == '0') {
                switch (literal[1]) {
                    case 'b':
                    case 'B':
                        return !imaginary
                            && HasValidDigits(
                                literal[2..],
                                2,
                                static ch => ch is '0' or '1');
                    case 'o':
                    case 'O':
                        return !imaginary
                            && HasValidDigits(
                                literal[2..],
                                8,
                                static ch => ch is >= '0' and <= '7');
                    case 'x':
                    case 'X':
                        return !imaginary
                            && HasValidDigits(
                                literal[2..],
                                16,
                                static ch => ch is >= '0' and <= '9'
                                    or >= 'a' and <= 'f'
                                    or >= 'A' and <= 'F');
                }
            }

            return IsValidDecimal(literal);
        }

        public static bool IsLegacyLeadingZeroInteger(string text) {
            if (text.Length < 2
                || text[0] != '0'
                || text[^1] == '_') {
                return false;
            }

            bool previousUnderscore = false;
            for (int i = 1; i < text.Length; i++) {
                char ch = text[i];
                if (ch == '_') {
                    if (previousUnderscore) {
                        return false;
                    }
                    previousUnderscore = true;
                    continue;
                }
                if (!IsDecimalDigit(ch)) {
                    return false;
                }
                previousUnderscore = false;
            }
            return true;
        }

        private static bool IsValidDecimal(ReadOnlySpan<char> literal) {
            int exponentIndex = FindExponent(literal);
            if (exponentIndex >= 0
                && !HasValidExponent(literal[(exponentIndex + 1)..])) {
                return false;
            }

            ReadOnlySpan<char> mantissa = exponentIndex >= 0
                ? literal[..exponentIndex]
                : literal;
            int dotIndex = mantissa.IndexOf('.');
            if (dotIndex >= 0 && mantissa[(dotIndex + 1)..].IndexOf('.') >= 0) {
                return false;
            }

            bool hasDot = dotIndex >= 0;
            bool hasExponent = exponentIndex >= 0;
            if (hasDot) {
                ReadOnlySpan<char> integer = mantissa[..dotIndex];
                ReadOnlySpan<char> fraction = mantissa[(dotIndex + 1)..];
                return (integer.Length == 0
                        || HasValidDigits(integer, 10, IsDecimalDigit))
                    && (fraction.Length == 0
                        || HasValidDigits(fraction, 10, IsDecimalDigit))
                    && integer.Length + fraction.Length > 0;
            }

            if (!HasValidDigits(mantissa, 10, IsDecimalDigit)) {
                return false;
            }

            if (!hasExponent && HasLeadingZero(mantissa)) {
                return false;
            }

            return true;
        }

        private static int FindExponent(ReadOnlySpan<char> literal) {
            int index = literal.IndexOfAny('e', 'E');
            if (index < 0) {
                return -1;
            }

            return literal[(index + 1)..].IndexOfAny('e', 'E') < 0
                ? index
                : -2;
        }

        private static bool HasValidExponent(ReadOnlySpan<char> exponent) {
            if (exponent.Length > 0 && exponent[0] is '+' or '-') {
                exponent = exponent[1..];
            }

            return exponent.Length > 0
                && HasValidDigits(exponent, 10, IsDecimalDigit);
        }

        private static bool HasValidDigits(
            ReadOnlySpan<char> digits,
            int radix,
            Func<char, bool> isValidDigit) {
            if (digits.Length == 0) {
                return false;
            }

            bool sawDigit = false;
            bool previousUnderscore = false;
            for (int i = 0; i < digits.Length; i++) {
                char ch = digits[i];
                if (ch == '_') {
                    if (i == 0 && radix != 10) {
                        continue;
                    }
                    if (!sawDigit || previousUnderscore) {
                        return false;
                    }
                    previousUnderscore = true;
                    continue;
                }

                if (!isValidDigit(ch)) {
                    return false;
                }
                sawDigit = true;
                previousUnderscore = false;
            }

            return sawDigit && !previousUnderscore;
        }

        private static bool HasLeadingZero(ReadOnlySpan<char> integer) {
            bool sawZero = false;
            foreach (char ch in integer) {
                if (ch == '_') {
                    continue;
                }
                if (!sawZero) {
                    sawZero = ch == '0';
                    if (!sawZero) {
                        return false;
                    }
                    continue;
                }
                if (ch != '0') {
                    return true;
                }
            }

            return false;
        }

        private static bool IsDecimalDigit(char ch)
            => ch is >= '0' and <= '9';
    }
}
