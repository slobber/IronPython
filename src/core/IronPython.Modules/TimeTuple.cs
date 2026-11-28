// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Numerics;

using IronPython.Runtime;
using IronPython.Runtime.Exceptions;
using IronPython.Runtime.Operations;

namespace IronPython.Modules {
    internal sealed class TimeTuple {
        public const int MinimumYear = -2_147_481_748;
        public const int MaximumYear = 2_147_483_647;

        private TimeTuple(
            int year,
            int month,
            int day,
            int hour,
            int minute,
            int second,
            int dayOfWeek,
            int dayOfYear,
            int isDst,
            string? zone,
            int? gmtoff) {
            Year = year;
            Month = month;
            Day = day;
            Hour = hour;
            Minute = minute;
            Second = second;
            DayOfWeek = dayOfWeek;
            DayOfYear = dayOfYear;
            IsDst = isDst;
            Zone = zone;
            Gmtoff = gmtoff;
        }

        public int Year { get; }
        public int Month { get; }
        public int Day { get; }
        public int Hour { get; }
        public int Minute { get; }
        public int Second { get; }
        public int DayOfWeek { get; }
        public int DayOfYear { get; }
        public int IsDst { get; }
        public string? Zone { get; }
        public int? Gmtoff { get; }

        public static TimeTuple FromTuple(PythonTuple tuple) {
            if (tuple.Count != 9 && tuple.Count != 11) {
                throw PythonOps.TypeError("expected tuple of length 9");
            }

            int year = ToInt32(tuple[0]);
            int month = ToInt32(tuple[1]);
            int day = ToInt32(tuple[2]);
            int hour = ToInt32(tuple[3]);
            int minute = ToInt32(tuple[4]);
            int second = ToInt32(tuple[5]);
            int dayOfWeek = ToInt32(tuple[6]);
            int dayOfYear = ToInt32(tuple[7]);
            int isDst = ToInt32(tuple[8]);
            string? zone = tuple.Count == 11 ? tuple[9] as string : null;
            int? gmtoff = tuple.Count == 11 && tuple[10] is not null
                ? ToInt32(tuple[10])
                : null;

            if (month < 0 || month > 12) {
                throw PythonOps.ValueError("month out of range");
            }
            if (year < MinimumYear || year > MaximumYear) {
                throw PythonOps.OverflowError("year out of range");
            }
            if (day < 0 || day > 31) {
                throw PythonOps.ValueError("day of month out of range");
            }
            if (hour < 0 || hour > 23) {
                throw PythonOps.ValueError("hour out of range");
            }
            if (minute < 0 || minute > 59) {
                throw PythonOps.ValueError("minute out of range");
            }
            if (second < 0 || second > 61) {
                throw PythonOps.ValueError("second out of range");
            }
            if (dayOfWeek < -1) {
                throw PythonOps.ValueError("day of week out of range");
            }
            if (dayOfYear < 0 || dayOfYear > 366) {
                throw PythonOps.ValueError("day of year out of range");
            }

            int normalizedMonth = month == 0 ? 1 : month;
            int normalizedDay = day == 0 ? 1 : day;
            int normalizedWeekday = dayOfWeek == -1 ? 6 : dayOfWeek % 7;

            return new TimeTuple(
                year,
                normalizedMonth,
                normalizedDay,
                hour,
                minute,
                second,
                normalizedWeekday,
                dayOfYear,
                isDst,
                zone,
                gmtoff);
        }

        public int ComputedDayOfWeek()
            => CivilDate.DayOfWeek(Year, Month, Day);

        public int ComputedDayOfYear()
            => CivilDate.DayOfYear(Year, Month, Day);

        public bool TryGetDateTime(out DateTime value) {
            if (Year < 1
                || Year > 9999
                || Second > 59
                || Day > CivilDate.DaysInMonth(Year, Month)) {
                value = default;
                return false;
            }

            value = new DateTime(
                Year,
                Month,
                Day,
                Hour,
                Minute,
                Second);
            return true;
        }

        private static int ToInt32(object? value) {
            BigInteger result;
            try {
                result = Converter.ConvertToBigInteger(PythonOps.Index(value));
            } catch (TypeErrorException) {
                throw PythonOps.TypeErrorForUnIndexableObject(value);
            }
            if (result < int.MinValue || result > int.MaxValue) {
                throw PythonOps.OverflowError(
                    "Python int too large to convert to C int");
            }
            return (int)result;
        }
    }

    internal static class CivilDate {
        public static int DayOfWeek(int year, int month, int day) {
            int value = (int)((DaysFromCivil(year, month, day) + 3) % 7);
            return value < 0 ? value + 7 : value;
        }

        public static int DayOfYear(int year, int month, int day) {
            long start = DaysFromCivil(year, 1, 1);
            long current = DaysFromCivil(year, month, day);
            return checked((int)(current - start + 1));
        }

        public static int DaysInMonth(int year, int month) {
            if (month == 2) {
                return IsLeapYear(year) ? 29 : 28;
            }
            return month is 4 or 6 or 9 or 11 ? 30 : 31;
        }

        public static bool IsLeapYear(int year)
            => year % 4 == 0 && (year % 100 != 0 || year % 400 == 0);

        private static long DaysFromCivil(int yearValue, int month, int day) {
            long year = yearValue;
            year -= month <= 2 ? 1 : 0;
            long era = (year >= 0 ? year : year - 399) / 400;
            uint yearOfEra = (uint)(year - era * 400);
            uint dayOfYear =
                (uint)((153 * (month + (month > 2 ? -3 : 9)) + 2) / 5
                    + day
                    - 1);
            uint dayOfEra =
                yearOfEra * 365
                + yearOfEra / 4
                - yearOfEra / 100
                + dayOfYear;
            return era * 146097 + dayOfEra - 719468;
        }
    }
}
