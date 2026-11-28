// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Numerics;

namespace IronPython.Runtime.Operations {
    internal static class ComplexArithmetic {
        internal static Complex Multiply(Complex x, Complex y) {
            double a = x.Real, b = x.Imaginary;
            double c = y.Real, d = y.Imaginary;
            double ac = a * c, bd = b * d;
            double ad = a * d, bc = b * c;
            Complex result = new(ac - bd, ad + bc);

            if (!double.IsNaN(result.Real) || !double.IsNaN(result.Imaginary)) {
                return result;
            }

            bool recalculate = false;
            if (double.IsInfinity(a) || double.IsInfinity(b)) {
                a = BoxInfinity(a);
                b = BoxInfinity(b);
                if (double.IsNaN(c)) c = Math.CopySign(0.0, c);
                if (double.IsNaN(d)) d = Math.CopySign(0.0, d);
                recalculate = true;
            }

            if (double.IsInfinity(c) || double.IsInfinity(d)) {
                c = BoxInfinity(c);
                d = BoxInfinity(d);
                if (double.IsNaN(a)) a = Math.CopySign(0.0, a);
                if (double.IsNaN(b)) b = Math.CopySign(0.0, b);
                recalculate = true;
            }

            if (!recalculate
                && (double.IsInfinity(ac)
                    || double.IsInfinity(bd)
                    || double.IsInfinity(ad)
                    || double.IsInfinity(bc))) {
                if (double.IsNaN(a)) a = Math.CopySign(0.0, a);
                if (double.IsNaN(b)) b = Math.CopySign(0.0, b);
                if (double.IsNaN(c)) c = Math.CopySign(0.0, c);
                if (double.IsNaN(d)) d = Math.CopySign(0.0, d);
                recalculate = true;
            }

            if (recalculate) {
                result = new Complex(
                    double.PositiveInfinity * (a * c - b * d),
                    double.PositiveInfinity * (a * d + b * c));
            }

            return result;
        }

        internal static Complex MultiplyReal(Complex value, double factor) {
            return new Complex(
                value.Real * factor,
                value.Imaginary * factor);
        }

        internal static Complex Divide(Complex numerator, Complex denominator) {
            double absReal = Math.Abs(denominator.Real);
            double absImaginary = Math.Abs(denominator.Imaginary);
            Complex result;

            if (absReal >= absImaginary) {
                if (absReal == 0.0) {
                    throw PythonOps.ZeroDivisionError("division by zero");
                }

                double ratio = denominator.Imaginary / denominator.Real;
                double normalizer = denominator.Real + denominator.Imaginary * ratio;
                result = new Complex(
                    (numerator.Real + numerator.Imaginary * ratio) / normalizer,
                    (numerator.Imaginary - numerator.Real * ratio) / normalizer);
            } else if (absImaginary >= absReal) {
                double ratio = denominator.Real / denominator.Imaginary;
                double normalizer = denominator.Real * ratio + denominator.Imaginary;
                result = new Complex(
                    (numerator.Real * ratio + numerator.Imaginary) / normalizer,
                    (numerator.Imaginary * ratio - numerator.Real) / normalizer);
            } else {
                result = new Complex(double.NaN, double.NaN);
            }

            if (!double.IsNaN(result.Real) || !double.IsNaN(result.Imaginary)) {
                return result;
            }

            if ((double.IsInfinity(numerator.Real) || double.IsInfinity(numerator.Imaginary))
                && double.IsFinite(denominator.Real)
                && double.IsFinite(denominator.Imaginary)) {
                double x = BoxInfinity(numerator.Real);
                double y = BoxInfinity(numerator.Imaginary);
                result = new Complex(
                    double.PositiveInfinity * (x * denominator.Real + y * denominator.Imaginary),
                    double.PositiveInfinity * (y * denominator.Real - x * denominator.Imaginary));
            } else if ((double.IsInfinity(absReal) || double.IsInfinity(absImaginary))
                && double.IsFinite(numerator.Real)
                && double.IsFinite(numerator.Imaginary)) {
                double x = BoxInfinity(denominator.Real);
                double y = BoxInfinity(denominator.Imaginary);
                result = new Complex(
                    0.0 * (numerator.Real * x + numerator.Imaginary * y),
                    0.0 * (numerator.Imaginary * x - numerator.Real * y));
            }

            return result;
        }

        internal static Complex DivideReal(Complex value, double divisor) {
            if (divisor == 0.0) {
                throw PythonOps.ZeroDivisionError("division by zero");
            }

            return new Complex(value.Real / divisor, value.Imaginary / divisor);
        }

        internal static Complex DivideRealNumerator(double numerator, Complex denominator) {
            double absReal = Math.Abs(denominator.Real);
            double absImaginary = Math.Abs(denominator.Imaginary);
            Complex result;

            if (absReal >= absImaginary) {
                if (absReal == 0.0) {
                    throw PythonOps.ZeroDivisionError("division by zero");
                }

                double ratio = denominator.Imaginary / denominator.Real;
                double normalizer = denominator.Real + denominator.Imaginary * ratio;
                result = new Complex(
                    numerator / normalizer,
                    -numerator * ratio / normalizer);
            } else if (absImaginary >= absReal) {
                double ratio = denominator.Real / denominator.Imaginary;
                double normalizer = denominator.Real * ratio + denominator.Imaginary;
                result = new Complex(
                    numerator * ratio / normalizer,
                    -numerator / normalizer);
            } else {
                result = new Complex(double.NaN, double.NaN);
            }

            if (double.IsNaN(result.Real)
                && double.IsNaN(result.Imaginary)
                && double.IsFinite(numerator)
                && (double.IsInfinity(absReal) || double.IsInfinity(absImaginary))) {
                double x = BoxInfinity(denominator.Real);
                double y = BoxInfinity(denominator.Imaginary);
                result = new Complex(
                    0.0 * (numerator * x),
                    0.0 * (-numerator * y));
            }

            return result;
        }

        internal static Complex Power(Complex value, Complex exponent) {
            if (exponent.Real == 0.0 && exponent.Imaginary == 0.0) {
                return Complex.One;
            }

            if (value.Real == 0.0 && value.Imaginary == 0.0) {
                if (exponent.Imaginary != 0.0 || exponent.Real < 0.0) {
                    throw PythonOps.ZeroDivisionError(
                        "zero to a negative or complex power");
                }
                return Complex.Zero;
            }

            if (exponent.Imaginary == 0.0
                && exponent.Real == Math.Floor(exponent.Real)
                && Math.Abs(exponent.Real) <= 100.0) {
                Complex integerResult = PowerWithIntegerExponent(value, (int)exponent.Real);
                AdjustOverflow(integerResult);
                return integerResult;
            }

            double magnitude = Complex.Abs(value);
            double resultMagnitude = Math.Pow(magnitude, exponent.Real);
            double angle = Math.Atan2(value.Imaginary, value.Real);
            double phase = angle * exponent.Real;
            if (exponent.Imaginary != 0.0) {
                resultMagnitude *= Math.Exp(-angle * exponent.Imaginary);
                phase += exponent.Imaginary * Math.Log(magnitude);
            }

            Complex generalResult = new(
                resultMagnitude * Math.Cos(phase),
                resultMagnitude * Math.Sin(phase));
            AdjustOverflow(generalResult);
            return generalResult;
        }

        internal static double ToDouble(BigInteger value) {
            return BigIntegerOps.ToDouble(value);
        }

        private static Complex PowerWithIntegerExponent(Complex value, int exponent) {
            bool negate = exponent < 0;
            int remaining = Math.Abs(exponent);
            Complex result = Complex.One;
            Complex factor = value;

            while (remaining != 0) {
                if ((remaining & 1) != 0) {
                    result = Multiply(result, factor);
                }
                factor = Multiply(factor, factor);
                remaining >>= 1;
            }

            return negate ? Divide(Complex.One, result) : result;
        }

        private static void AdjustOverflow(Complex value) {
            if (double.IsInfinity(value.Real)
                || double.IsInfinity(value.Imaginary)) {
                throw PythonOps.OverflowError("complex exponentiation");
            }
        }

        private static double BoxInfinity(double value) {
            return Math.CopySign(double.IsInfinity(value) ? 1.0 : 0.0, value);
        }
    }
}
