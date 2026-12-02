// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

using IronPython.Modules;
using IronPython.Runtime.Exceptions;
using IronPython.Runtime.Types;

using Microsoft.Scripting;
using Microsoft.Scripting.Runtime;
using Microsoft.Scripting.Utils;

namespace IronPython.Runtime.Operations {
    public class ExtensibleComplex : Extensible<Complex> {
        public ExtensibleComplex() : base(default) { }
        public ExtensibleComplex(double real) : base(MathUtils.MakeReal(real)) { }
        public ExtensibleComplex(double real, double imag) : base(new Complex(real, imag)) { }
    }

    public static partial class ComplexOps {
        [ClassMethod]
        public static object from_number(CodeContext context, PythonType cls, object value) {
            if (value is string
                || value is Bytes
                || value is ByteArray
                || value is Extensible<string>) {
                throw PythonOps.TypeError("from_number() argument must be a number");
            }

            if (value is Complex number) {
                if (cls == TypeCache.Complex) {
                    return value.GetType() == typeof(Complex)
                        ? value
                        : new Complex(number.Real, number.Imaginary);
                }
                return cls.CreateInstance(context, number.Real, number.Imaginary);
            }

            bool isNumber = value is int
                or BigInteger
                or double
                or float
                or decimal
                || PythonOps.TryGetBoundAttr(value, "__complex__", out _)
                || PythonOps.TryGetBoundAttr(value, "__float__", out _)
                || PythonOps.TryGetBoundAttr(value, "__index__", out _);
            if (!isNumber) {
                throw PythonOps.TypeError("from_number() argument must be a number");
            }

            return __new__(context, cls, value);
        }

        [StaticExtensionMethod]
        public static object __new__(CodeContext context, PythonType cls) {
            if (cls == TypeCache.Complex) return new Complex();
            return cls.CreateInstance(context);
        }

        [StaticExtensionMethod]
        public static object __new__(
            CodeContext context,
            PythonType cls,
            object? realValue,
            [Optional] object? imagValue) {
            object? real = realValue;
            object? imag = imagValue;
            return Create(context, cls, real, imag, hasKeywordArguments: false);
        }

        [StaticExtensionMethod]
        public static object __new__(
            CodeContext context,
            PythonType cls,
            [ParamDictionary] IDictionary<object, object> keywordArguments,
            params object?[] positionalArguments) {
            if (positionalArguments.Length > 2) {
                throw PythonOps.TypeError(
                    "complex() takes at most 2 arguments ({0} given)",
                    positionalArguments.Length);
            }

            object? real = positionalArguments.Length > 0
                ? positionalArguments[0]
                : Missing.Value;
            object? imag = positionalArguments.Length > 1
                ? positionalArguments[1]
                : Missing.Value;

            foreach (KeyValuePair<object, object> argument in keywordArguments) {
                string name = argument.Key as string
                    ?? throw PythonOps.TypeError(
                        "complex() keywords must be strings");
                switch (name) {
                    case "real":
                        if (real is not Missing) {
                            throw PythonOps.TypeError(
                                "complex() got multiple values for argument 'real'");
                        }
                        real = argument.Value;
                        break;
                    case "imag":
                        if (imag is not Missing) {
                            throw PythonOps.TypeError(
                                "complex() got multiple values for argument 'imag'");
                        }
                        imag = argument.Value;
                        break;
                    default:
                        throw PythonOps.TypeError(
                            "complex() got an unexpected keyword argument '{0}'",
                            name);
                }
            }

            if (real is Missing) {
                real = 0;
            }

            return Create(
                context,
                cls,
                real,
                imag,
                hasKeywordArguments: keywordArguments.Count > 0);
        }

        private static object Create(
            CodeContext context,
            PythonType cls,
            object? real,
            object? imag,
            bool hasKeywordArguments) {

            // Fast-track for a single argument when type(arg) is complex and no subclasses are involved.
            if (!hasKeywordArguments
                && real is Complex
                && imag is Missing
                && cls == TypeCache.Complex) {
                return real;
            }

            if (imag is Missing) {
                if (real is string s) return ParseComplex(s);
                if (real is Extensible<string> es) return ParseComplex(es.Value);
            }
            else if (real is not string
                && real is not Extensible<string>
                && imag is not null
                && imag is not Complex
                && imag is not Extensible<Complex>
                && !DoubleOps.TryToFloat(context, imag, out _)) {
                throw PythonOps.TypeError(
                    "complex() argument 'imag' must be a real number, not {0}",
                    PythonOps.GetPythonTypeName(imag));
            }

            Complex real2;
            bool real_is_entirely_real = false;
            bool real_is_complex = false;
            if (real is Complex z) {
                real2 = z;
                real_is_complex = true;
            } else if (real is Extensible<Complex> storedComplex
                && !DynamicHelpers.GetPythonType(real)
                    .GetMemberDictionary(context, false)
                    .ContainsKey("__complex__")) {
                // A complex subclass without its own __complex__ keeps the
                // stored complex value even if it overrides __float__.
                real2 = storedComplex.Value;
                real_is_complex = true;
            } else if (!TryInvokeComplex(context, real, out real2)) {
                if (real is Extensible<Complex> ez) {
                    real2 = ez.Value;
                    real_is_complex = true;
                } else if (DoubleOps.TryToFloat(context, real, out double res)) {
                    real2 = res;
                    real_is_entirely_real = true;  // to preserve zero-sign of imag
                } else {
                    throw ComplexArgumentTypeError(real, imag);
                }
            } else {
                real_is_complex = true;
            }

            double real3, imag3;
            if (imag is Missing) {
                if (hasKeywordArguments
                    && real_is_complex
                    && !HasRealNumberProtocol(real)) {
                    WarnComplexArgument(context, "real", real);
                }

                real3 = real2.Real;
                imag3 = real2.Imaginary;
            } else {
                Complex imag2;
                if (imag is Complex z2) {
                    imag2 = z2;
                    // surprisingly, no TryInvokeComplex here
                } else if (imag is Extensible<Complex> ez2) {
                    imag2 = ez2.Value;
                } else if (DoubleOps.TryToFloat(context, imag, out double res)) {
                    imag2 = res;
                } else {
                    throw PythonOps.TypeError(
                        "complex() argument 'imag' must be a real number, not {0}",
                        PythonOps.GetPythonTypeName(imag));
                }

                if (real_is_complex && !HasRealNumberProtocol(real)) {
                    WarnComplexArgument(context, "real", real);
                }
                if (imag is Complex || imag is Extensible<Complex>) {
                    WarnComplexArgument(context, "imag", imag);
                }

                real3 = real2.Real - imag2.Imaginary;
                imag3 = real_is_entirely_real ? imag2.Real : real2.Imaginary + imag2.Real;
            }

            if (cls == TypeCache.Complex) {
                return new Complex(real3, imag3);
            } else {
                return cls.CreateInstance(context, real3, imag3);
            }

            static Complex ParseComplex(string s) {
                return LiteralParser.ParseComplex(s);
            }

            static bool TryInvokeComplex(CodeContext context, object? o, out Complex complex) {
                if (PythonTypeOps.TryInvokeUnaryOperator(context, o, "__complex__", out object? result)) {
                    switch (result) {
                        case Complex z:
                            complex = z;
                            return true;
                        case Extensible<Complex> ez:
                            Warn(context, result);
                            complex = ez.Value;
                            return true;
                        default:
                            throw PythonOps.TypeErrorForBadInstance("__complex__ returned non-complex (type {0})", result);
                    }

                    static void Warn(CodeContext context, object result) {
                        PythonOps.Warn(context, PythonExceptions.DeprecationWarning, $"__complex__ returned non-complex (type {PythonOps.GetPythonTypeName(result)}).  The ability to return an instance of a strict subclass of complex is deprecated, and may be removed in a future version of Python.");
                    }
                }
                complex = default;
                return false;
            }

            static bool HasRealNumberProtocol(object? value) {
                if (value is Complex || value is Extensible<Complex>) {
                    return false;
                }
                if (value is int or BigInteger or double) {
                    return true;
                }
                return PythonOps.TryGetBoundAttr(value, "__float__", out _)
                    || PythonOps.TryGetBoundAttr(value, "__index__", out _);
            }

            static void WarnComplexArgument(CodeContext context, string argument, object? value) {
                PythonOps.Warn(
                    context,
                    PythonExceptions.DeprecationWarning,
                    $"complex() argument '{argument}' must be a real number, not {PythonOps.GetPythonTypeName(value)}");
            }

            static Exception ComplexArgumentTypeError(object? real, object? imag) {
                if (imag is Missing) {
                    return PythonOps.TypeError(
                        "complex() argument must be a string or a number, not {0}",
                        PythonOps.GetPythonTypeName(real));
                }

                return PythonOps.TypeError(
                    "complex() argument 'real' must be a real number, not {0}",
                    PythonOps.GetPythonTypeName(real));
            }
        }

        [SpecialName, PropertyMethod]
        public static double Getreal(Complex self) {
            return self.Real;
        }

        [SpecialName, PropertyMethod]
        public static double Getimag(Complex self) {
            return self.Imaginary;
        }

        #region Binary operators

        [SpecialName]
        public static bool Equals(Complex x, int y) => x.Imaginary == 0 && DoubleOps.Equals(x.Real, y);

        [SpecialName]
        public static bool Equals(Complex x, BigInteger y) => x.Imaginary == 0 && DoubleOps.Equals(x.Real, y);

        [SpecialName]
        public static bool Equals(Complex x, double y) => x.Imaginary == 0 && DoubleOps.Equals(x.Real, y);

        [SpecialName]
        public static bool Equals(Complex x, Complex y) => x == y;

        [SpecialName]
        public static Complex Add(Complex x, Complex y) {
            return x + y;
        }

        [SpecialName]
        public static Complex Subtract(Complex x, Complex y) {
            return x - y;
        }

        [SpecialName]
        public static Complex Multiply(Complex x, Complex y) {
            return ComplexArithmetic.Multiply(x, y);
        }

        [SpecialName]
        public static Complex op_Multiply(Complex x, Complex y) {
            return ComplexArithmetic.Multiply(x, y);
        }

        [SpecialName]
        public static Complex Multiply(Complex x, int y) {
            return ComplexArithmetic.MultiplyReal(x, y);
        }

        [SpecialName]
        public static Complex Multiply(int x, Complex y) {
            return ComplexArithmetic.MultiplyReal(y, x);
        }

        [SpecialName]
        public static Complex Multiply(Complex x, double y) {
            return ComplexArithmetic.MultiplyReal(x, y);
        }

        [SpecialName]
        public static Complex Multiply(double x, Complex y) {
            return ComplexArithmetic.MultiplyReal(y, x);
        }

        [SpecialName]
        public static Complex Multiply(Complex x, BigInteger y) {
            return ComplexArithmetic.MultiplyReal(x, ComplexArithmetic.ToDouble(y));
        }

        [SpecialName]
        public static Complex Multiply(BigInteger x, Complex y) {
            return ComplexArithmetic.MultiplyReal(y, ComplexArithmetic.ToDouble(x));
        }

        [SpecialName]
        public static Complex op_Multiply(Complex x, int y) {
            return ComplexArithmetic.MultiplyReal(x, y);
        }

        [SpecialName]
        public static Complex op_Multiply(int x, Complex y) {
            return ComplexArithmetic.MultiplyReal(y, x);
        }

        [SpecialName]
        public static Complex op_Multiply(Complex x, double y) {
            return ComplexArithmetic.MultiplyReal(x, y);
        }

        [SpecialName]
        public static Complex op_Multiply(double x, Complex y) {
            return ComplexArithmetic.MultiplyReal(y, x);
        }

        [SpecialName]
        public static Complex op_Multiply(Complex x, BigInteger y) {
            return ComplexArithmetic.MultiplyReal(x, ComplexArithmetic.ToDouble(y));
        }

        [SpecialName]
        public static Complex op_Multiply(BigInteger x, Complex y) {
            return ComplexArithmetic.MultiplyReal(y, ComplexArithmetic.ToDouble(x));
        }

        [SpecialName]
        public static Complex TrueDivide(Complex x, Complex y) {
            return ComplexArithmetic.Divide(x, y);
        }

        [SpecialName]
        public static Complex op_Division(Complex x, Complex y) {
            return ComplexArithmetic.Divide(x, y);
        }

        [SpecialName]
        public static Complex TrueDivide(Complex x, int y) {
            return ComplexArithmetic.DivideReal(x, y);
        }

        [SpecialName]
        public static Complex TrueDivide(int x, Complex y) {
            return ComplexArithmetic.DivideRealNumerator(x, y);
        }

        [SpecialName]
        public static Complex TrueDivide(Complex x, double y) {
            return ComplexArithmetic.DivideReal(x, y);
        }

        [SpecialName]
        public static Complex TrueDivide(double x, Complex y) {
            return ComplexArithmetic.DivideRealNumerator(x, y);
        }

        [SpecialName]
        public static Complex TrueDivide(Complex x, BigInteger y) {
            return ComplexArithmetic.DivideReal(x, ComplexArithmetic.ToDouble(y));
        }

        [SpecialName]
        public static Complex TrueDivide(BigInteger x, Complex y) {
            return ComplexArithmetic.DivideRealNumerator(
                ComplexArithmetic.ToDouble(x),
                y);
        }

        [SpecialName]
        public static Complex op_Division(Complex x, int y) {
            return ComplexArithmetic.DivideReal(x, y);
        }

        [SpecialName]
        public static Complex op_Division(int x, Complex y) {
            return ComplexArithmetic.DivideRealNumerator(x, y);
        }

        [SpecialName]
        public static Complex op_Division(Complex x, double y) {
            return ComplexArithmetic.DivideReal(x, y);
        }

        [SpecialName]
        public static Complex op_Division(double x, Complex y) {
            return ComplexArithmetic.DivideRealNumerator(x, y);
        }

        [SpecialName]
        public static Complex op_Division(Complex x, BigInteger y) {
            return ComplexArithmetic.DivideReal(x, ComplexArithmetic.ToDouble(y));
        }

        [SpecialName]
        public static Complex op_Division(BigInteger x, Complex y) {
            return ComplexArithmetic.DivideRealNumerator(
                ComplexArithmetic.ToDouble(x),
                y);
        }

        [SpecialName]
        public static Complex op_Power(Complex x, Complex y) {
            return ComplexArithmetic.Power(x, y);
        }

        [PythonHidden]
        public static Complex Power(Complex x, Complex y) {
            return op_Power(x, y);
        }

        [SpecialName]
        public static object FloorDivide(CodeContext context, Complex self, object value)
            => throw PythonOps.TypeError(
                "unsupported operand type(s) for //: 'complex' and '{0}'",
                PythonOps.GetPythonTypeName(value));

        [SpecialName]
        public static object Mod(CodeContext context, Complex self, object value)
            => throw PythonOps.TypeError(
                "unsupported operand type(s) for %: 'complex' and '{0}'",
                PythonOps.GetPythonTypeName(value));

        [SpecialName]
        public static object DivMod(CodeContext context, Complex self, object value)
            => throw PythonOps.TypeError(
                "unsupported operand type(s) for divmod(): 'complex' and '{0}'",
                PythonOps.GetPythonTypeName(value));

        #endregion

        #region Unary operators

        public static int __hash__(Complex x) {
            if (x.Imaginary == 0) {
                return DoubleOps.__hash__(x.Real);
            }

            int hash = (DoubleOps.__hash__(x.Real) + SysModule.hash_info.imag * DoubleOps.__hash__(x.Imaginary)) % SysModule.hash_info.modulus;
            if (hash == -1) {
                hash = -2;
            }
            return hash;
        }

        public static bool __bool__(Complex x) {
            return !x.IsZero();
        }

        public static Complex conjugate(Complex x) {
            return x.Conjugate();
        }

        public static object __getnewargs__(CodeContext context, Complex self) {
            return PythonTuple.MakeTuple(
                PythonOps.GetBoundAttr(context, self, "real"),
                PythonOps.GetBoundAttr(context, self, "imag")
            );
        }

        public static object __pos__(Complex x) {
            return x;
        }

        #endregion

        public static string __str__(CodeContext/*!*/ context, Complex x) {
            return __repr__(context, x);
        }

        public static string __repr__(CodeContext/*!*/ context, Complex x) {
            if (x.Real != 0 || DoubleOps.IsNegativeZero(x.Real)) {
                if (x.Imaginary < 0 || DoubleOps.IsNegativeZero(x.Imaginary)) {
                    return "(" + FormatComplexValue(context, x.Real) + FormatComplexValue(context, x.Imaginary) + "j)";
                } else /* x.Imaginary is NaN or >= +0.0 */ {
                    return "(" + FormatComplexValue(context, x.Real) + "+" + FormatComplexValue(context, x.Imaginary) + "j)";
                }
            }

            return FormatComplexValue(context, x.Imaginary) + "j";
        }

        public static string __format__(CodeContext/*!*/ context, Complex self, string formatSpec) {
            StringFormatSpec spec = StringFormatSpec.FromString(
                formatSpec,
                "complex");
            bool hasType = spec.Type is not (null or '\0');
            if (hasType && spec.Type is not ('e' or 'E' or 'f' or 'F' or 'g' or 'G' or 'n')) throw PythonOps.ValueError("Unknown format code '{0}' for object of type 'complex'", spec.TypeRepr);
            if (spec.Fill == '0') throw PythonOps.ValueError("Zero padding is not allowed in complex format specifier");
            if (spec.Alignment == '=') throw PythonOps.ValueError("'=' alignment flag is not allowed in complex format specifier");

            string res;
            if (!hasType) {
                if (self.Real == 0 && !DoubleOps.IsNegativeZero(self.Real)) {
                    res = FormatPart(self.Imaginary, imag: false) + "j";
                } else {
                    res = "(" + FormatPart(self.Real, imag: false) + FormatPart(self.Imaginary, imag: true) + "j)";
                }
            } else {
                res = FormatPart(self.Real, imag: false) + FormatPart(self.Imaginary, imag: true) + "j";
            }

            if (spec.Width is null) return res;
            return StringOps.__format__(context, res, $"{spec.Fill ?? ' '}{spec.Alignment ?? '>'}{spec.Width}s");

            string FormatPart(double value, bool imag) {
                string digits = DoubleOps.DoubleToFormatString(context, value, spec, addDot0: false);
                bool coercedZero = spec.NegativeZeroCoercion
                    && DoubleOps.IsZeroDigits(digits);
                if (!double.IsNaN(value)
                    && DoubleOps.Sign(value) < 0
                    && !coercedZero) {
                    return "-" + digits;
                }
                if (imag || spec.Sign == '+') return "+" + digits;
                if (spec.Sign == ' ') return " " + digits;
                return digits;
            }
        }

        // report the same errors as CPython for these invalid conversions
        // these operators disappear on complex in Python 3.10
        public static double __float__(Complex self) {
            throw PythonOps.TypeError("can't convert complex to float");
        }

        public static int __int__(Complex self) {
            throw PythonOps.TypeError("can't convert complex to int");
        }

        public static Complex __complex__(Complex self) => self;

        private static string FormatComplexValue(CodeContext/*!*/ context, double x)
            => DoubleOps.Repr(context, x, trailingZeroAfterWholeFloat: false);

        // Unary Operations
        [SpecialName]
        public static double Abs(Complex x) {
            // CPython returns inf even if one of the values is NaN
            if (double.IsInfinity(x.Real) || double.IsInfinity(x.Imaginary)) return double.PositiveInfinity;

            double res = x.Abs();

            if (double.IsInfinity(res) && !double.IsInfinity(x.Real) && !double.IsInfinity(x.Imaginary)) {
                throw PythonOps.OverflowError("absolute value too large");
            }

            return res;
        }
    }
}
