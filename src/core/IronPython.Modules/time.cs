// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

using IronPython.Runtime;
using IronPython.Runtime.Exceptions;
using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

using Microsoft.Scripting;
using Microsoft.Scripting.Runtime;

[assembly: PythonModule("time", typeof(IronPython.Modules.PythonTime))]
namespace IronPython.Modules {
    public static class PythonTime {
        private const int YearIndex = 0;
        private const int MonthIndex = 1;
        private const int DayIndex = 2;
        private const int HourIndex = 3;
        private const int MinuteIndex = 4;
        private const int SecondIndex = 5;
        private const int WeekdayIndex = 6;
        private const int DayOfYearIndex = 7;
        private const int IsDaylightSavingsIndex = 8;
        private const int MaxIndex = 9;

        private const long epochDifferenceLong = 62135596800; // Difference between CLS epoch and UNIX epoch, == System.DateTime(1970, 1, 1, 0, 0, 0, System.DateTimeKind.Utc).Ticks / TimeSpan.TicksPerSecond
        private const long epochTicks = epochDifferenceLong * TimeSpan.TicksPerSecond;
        private const double ticksPerSecond = (double)TimeSpan.TicksPerSecond;
        private const double minTimestamp = -epochDifferenceLong; // 0001-01-01T00:00:00Z
        private const double maxTimestamp = 253402300800 - epochDifferenceLong; // 10000-01-01T00:00:00Z

        public static readonly int altzone;
        public static readonly int daylight;
        public static readonly int timezone;
        public static readonly PythonTuple tzname;
        public const int _STRUCT_TM_ITEMS = 11;

        [MultiRuntimeAware]
        private static Stopwatch? sw;

        public const string __doc__ = "This module provides various functions to manipulate time values.";

        [SpecialName]
        public static void PerformModuleReload(PythonContext/*!*/ context, PythonDictionary/*!*/ dict) {
            // we depend on locale, it needs to be initialized
            PythonLocale.EnsureLocaleInitialized(context);
        }

        static PythonTime() {
            // altzone, timezone are offsets from UTC in seconds, so they always fit in the
            // -13*3600 to 13*3600 range and are safe to cast to ints
            daylight = TimeZoneInfo.Local.SupportsDaylightSavingTime ? 1 : 0;
            tzname = PythonTuple.MakeTuple(TimeZoneInfo.Local.StandardName, TimeZoneInfo.Local.DaylightName);
            timezone = (int)-TimeZoneInfo.Local.BaseUtcOffset.TotalSeconds;
            altzone = timezone;
            if (TimeZoneInfo.Local.SupportsDaylightSavingTime) {
                var now = DateTime.Now;
                var rule = TimeZoneInfo.Local.GetAdjustmentRules().FirstOrDefault(x => x.DateStart <= now && x.DateEnd >= now);
                if (rule != null) {
                    altzone = timezone + ((int)-rule.DaylightDelta.TotalSeconds);
                }
            }
        }

        internal static double GetTimestamp(object? obj) {
            double seconds;
            if (obj is int i) {
                return i;
            } else if (obj is double d) {
                seconds = d;
            } else if (obj is Extensible<double> ed) {
                seconds = ed.Value;
            } else if (PythonOps.TryToIndex(obj, out BigInteger index)) {
                if (index < long.MinValue || index > long.MaxValue) throw PythonOps.OverflowError("timestamp out of range for platform time_t");
                // values near long.MaxValue round up to 2**63, which is fine since they are outside the DateTime range anyway
                return (double)index;
            } else if (Converter.TryConvertToDouble(obj!, out double converted)) {
                seconds = converted;
            } else {
                throw PythonOps.TypeError("'{0}' object cannot be interpreted as an integer", PythonOps.GetPythonTypeName(obj));
            }

            if (double.IsNaN(seconds)) throw PythonOps.ValueError("Invalid value NaN (not a number)");
            if (!(seconds >= long.MinValue && seconds < long.MaxValue)) throw PythonOps.OverflowError("timestamp out of range for platform time_t");
            return seconds;
        }

        internal static long TimestampToTicks(object? obj)
            => TryTimestampToTicks(GetTimestamp(obj), out long ticks) ? ticks : throw PythonOps.OSError(PythonErrno.EINVAL, "Invalid argument");

        internal static bool TryTimestampToTicks(double seconds, out long ticks) {
            if (!(seconds >= minTimestamp && seconds < maxTimestamp)) {
                ticks = 0;
                return false;
            }

            // If everything is converted in one shot, the rounding error surface at
            // microsecond level.
            // e.g: 5399410716.777882 --> 2141-02-06 05:18:36.777881
            //      1399410716.123    --> 2014-05-06 23:11:56.122995
            // To work around it, second and microseconds are converted separately
            ticks = (((long)seconds) + epochDifferenceLong) * TimeSpan.TicksPerSecond + // seconds
                    (long)(Math.Round(seconds % 1, 6) * TimeSpan.TicksPerSecond); // micro seconds
            return true;
        }

        internal static double TicksToTimestamp(long ticks) {
            long relativeTicks = ticks - epochTicks;
            return relativeTicks / TimeSpan.TicksPerSecond + (relativeTicks % TimeSpan.TicksPerSecond) / ticksPerSecond;
        }

        private static string AscTimeFormat(DateTime dt)
            => $"{dt.ToString("ddd MMM", CultureInfo.InvariantCulture)} {dt.Day,2} {dt.ToString("HH:mm:ss", CultureInfo.InvariantCulture)} {dt.Year}";

        private static string AscTimeFormat(TimeTuple value) {
            DateTimeFormatInfo format = DateTimeFormatInfo.InvariantInfo;
            string dayName = format.AbbreviatedDayNames[
                (value.DayOfWeek + 1) % 7];
            string monthName = format.AbbreviatedMonthNames[value.Month - 1];
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0} {1} {2,2} {3:D2}:{4:D2}:{5:D2} {6}",
                dayName,
                monthName,
                value.Day,
                value.Hour,
                value.Minute,
                value.Second,
                value.Year);
        }

        public static string asctime(CodeContext/*!*/ context)
            => AscTimeFormat(DateTime.Now);

        public static string asctime(CodeContext/*!*/ context, [NotNone] PythonTuple time)
            => AscTimeFormat(TimeTuple.FromTuple(time));

        public static double clock() {
            InitStopWatch();
            return ((double)sw.ElapsedTicks) / Stopwatch.Frequency;
        }

        public static double perf_counter() => clock();

        public static BigInteger perf_counter_ns()
            => (BigInteger)Stopwatch.GetTimestamp()
                * 1_000_000_000
                / Stopwatch.Frequency;

        public static double process_time() => Process.GetCurrentProcess().TotalProcessorTime.TotalSeconds;

        public static BigInteger process_time_ns()
            => (BigInteger)(
                Process.GetCurrentProcess().TotalProcessorTime.Ticks
                * 100);

        public static double thread_time() => GetThreadProcessorTimeTicks() / ticksPerSecond;

        public static BigInteger thread_time_ns() => (BigInteger)GetThreadProcessorTimeTicks() * 100;

        private static long GetThreadProcessorTimeTicks() {
            if (OperatingSystem.IsWindows()) {
                if (!GetThreadTimes(GetCurrentThread(), out _, out _, out FileTime kernel, out FileTime user)) {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                return checked((long)(kernel.Value + user.Value));
            }

            int clockId = OperatingSystem.IsMacOS() ? 16 : 3;
            if (ClockGetTime(clockId, out Timespec value) != 0) {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            return checked(value.Seconds * TimeSpan.TicksPerSecond + value.Nanoseconds / 100);
        }

        [StructLayout(LayoutKind.Sequential)]
        private readonly struct FileTime {
            private readonly uint low;
            private readonly uint high;

            internal ulong Value => ((ulong)high << 32) | low;
        }

        [StructLayout(LayoutKind.Sequential)]
        private readonly struct Timespec {
            internal readonly long Seconds;
            internal readonly long Nanoseconds;
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentThread();

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetThreadTimes(
            IntPtr thread,
            out FileTime creationTime,
            out FileTime exitTime,
            out FileTime kernelTime,
            out FileTime userTime);

        [DllImport("libc", EntryPoint = "clock_gettime", SetLastError = true)]
        private static extern int ClockGetTime(int clockId, out Timespec value);

        public static string ctime(CodeContext/*!*/ context)
            => asctime(context, localtime());

        public static string ctime(CodeContext/*!*/ context, object? seconds)
            => asctime(context, localtime(seconds));

        public static object get_clock_info(CodeContext/*!*/ context, [NotNone] string name) {
            // TODO: Fill with correct values
            switch (name) {
                case "monotonic":
                    return new SimpleNamespace(new Dictionary<string, object?> { { "adjustable", false }, { "implementation", "Stopwatch.GetTimestamp" }, { "monotonic", true }, { "resolution", 0.015625 } });
                case "perf_counter":
                    return new SimpleNamespace(new Dictionary<string, object?> { { "adjustable", false }, { "implementation", "Stopwatch.ElapsedTicks" }, { "monotonic", true }, { "resolution", 1e-7 } });
                case "process_time":
                    return new SimpleNamespace(new Dictionary<string, object?> { { "adjustable", false }, { "implementation", "Process.TotalProcessorTime" }, { "monotonic", true }, { "resolution", 1e-7 } });
                case "thread_time":
                    return new SimpleNamespace(new Dictionary<string, object?> { { "adjustable", false }, { "implementation", "Thread.TotalProcessorTime" }, { "monotonic", true }, { "resolution", 1e-7 } });
                case "clock":
                    PythonOps.Warn(context, PythonExceptions.DeprecationWarning, "time.clock has been deprecated in Python 3.3 and will be removed from Python 3.8: use time.perf_counter or time.process_time instead");
                    return new SimpleNamespace(new Dictionary<string, object?> { { "adjustable", false }, { "implementation", "Stopwatch.ElapsedTicks" }, { "monotonic", true }, { "resolution", 1e-7 } });
                case "time":
                    return new SimpleNamespace(new Dictionary<string, object?> { { "adjustable", true }, { "implementation", "DateTime.Now" }, { "monotonic", false }, { "resolution", 0.015625 } });
                default:
                    throw PythonOps.ValueError("unknown clock");
            }
        }

        public static void sleep([NotNone] object seconds) {
            double tm;
            try {
                tm = Converter.ConvertToDouble(seconds);
            } catch (TypeErrorException) {
                throw PythonOps.TypeError(
                    "'{0}' object cannot be interpreted as a real number",
                    PythonOps.GetPythonTypeName(seconds));
            }
            if (tm < 0) throw PythonOps.ValueError("sleep length must be non-negative");
            Thread.Sleep(TimeSpan.FromSeconds(tm));
        }

        public static double monotonic()
            => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;

        // new in Python 3.7
        public static BigInteger monotonic_ns()
            => (BigInteger)Stopwatch.GetTimestamp() * 1000000000 / Stopwatch.Frequency;

        public static double time()
            => TicksToTimestamp(DateTime.UtcNow.Ticks);

        public static BigInteger time_ns()
            => (BigInteger)(DateTime.UtcNow.Ticks - epochTicks) * 100;

        public static PythonTuple localtime()
            => localtime(null);

        public static PythonTuple localtime(object? seconds) {
            DateTime utc = seconds is null ? DateTime.UtcNow : TimestampToUtcDateTime(seconds);
            DateTime local = UtcToLocalDateTime(utc);
            TimeZoneInfo zone = TimeZoneInfo.Local;
            return GetDateTimeTuple(
                local,
                zone.IsDaylightSavingTime(utc),
                zone.IsDaylightSavingTime(local)
                    ? zone.DaylightName
                    : zone.StandardName,
                (int)zone.GetUtcOffset(local).TotalSeconds);
        }

        public static PythonTuple gmtime()
            => gmtime(null);

        public static PythonTuple gmtime(object? seconds) {
            DateTime dt = seconds is null ? DateTime.UtcNow : TimestampToUtcDateTime(seconds);
            return GetDateTimeTuple(dt, false, "UTC", 0);
        }

        public static double mktime(CodeContext/*!*/ context, [NotNone] PythonTuple localTime) {
            DateTime raw = GetDateTimeFromTuple(localTime, out int isDst);
            TimeZoneInfo tz = TimeZoneInfo.Local;
            if (tz.IsAmbiguousTime(raw)) {
                // raw occurs twice (once under daylight, once under standard). Resolve directly from the
                // ambiguous offset pair rather than going through RemoveDst+GetStandardOffset: raw can sit
                // exactly on an AdjustmentRule's date boundary (e.g. a jurisdiction abolishing DST), where
                // date-only rule matching can't tell which side of the transition the shifted result landed on.
                bool preferDaylight = isDst != 0;
                var offsets = tz.GetAmbiguousTimeOffsets(raw);
                return TicksToTimestamp((raw - (preferDaylight ? offsets.Max() : offsets.Min())).Ticks);
            }

            DateTime res = isDst switch {
                0 => raw,
                < 0 => RemoveDst(raw),
                _ => RemoveDst(raw, true),
            };
            return TicksToTimestamp((res - GetStandardOffset(res)).Ticks);
        }

        public static string strftime(CodeContext/*!*/ context, [NotNone] string format) {
            return strftime(context, format, DateTime.Now, null, TimeZoneInfo.Local, errorOnF: true);
        }

        public static string strftime(CodeContext/*!*/ context, [NotNone] string format, [NotNone] PythonTuple dateTime) {
            TimeTuple value = TimeTuple.FromTuple(dateTime);
            TimeZoneInfo zone = string.Equals(
                value.Zone,
                "UTC",
                StringComparison.OrdinalIgnoreCase)
                ? TimeZoneInfo.Utc
                : TimeZoneInfo.Local;
            return Strftime(context, format, value, zone);
        }

        public static object? strptime(CodeContext/*!*/ context, [NotNone] string @string) {
            var module = context.LanguageContext.GetStrptimeModule();
            var _strptime_time = PythonOps.GetBoundAttr(context, module, "_strptime_time");
            return PythonCalls.Call(context, _strptime_time, @string);
        }

        public static object? strptime(CodeContext/*!*/ context, [NotNone] string @string, [NotNone] string format) {
            var module = context.LanguageContext.GetStrptimeModule();
            var _strptime_time = PythonOps.GetBoundAttr(context, module, "_strptime_time");
            return PythonCalls.Call(context, _strptime_time, @string, format);
        }

        internal static string strftime(CodeContext/*!*/ context, string format, DateTime dt, int? microseconds, TimeZoneInfo? tzinfo = null, bool errorOnF = false) {
            List<FormatInfo> formatInfoList = PythonFormatToCLIFormat(format);
            StringBuilder res = new StringBuilder();
            var lc_info = PythonLocale.GetLocaleInfo(context);

            // figure out first day of the year...
            DateTime first = new DateTime(dt.Year, 1, 1);
            int weekOneSunday = (7 - (int)first.DayOfWeek) % 7;
            int dayOffset = (8 - (int)first.DayOfWeek) % 7;

            foreach (FormatInfo formatInfo in formatInfoList) {
                switch (formatInfo.Type) {
                    case FormatInfoType.UserText: res.Append(formatInfo.Text); break;
                    case FormatInfoType.SimpleFormat: res.Append(dt.ToString(formatInfo.Text, lc_info.Time.DateTimeFormat)); break;
                    case FormatInfoType.CustomFormat:
                        switch (formatInfo.Text) {
                            case "f":
                                if (errorOnF) throw PythonOps.ValueError("Invalid format string");
                                res.Append(microseconds != null ? string.Format("{0:D6}", microseconds) : "");
                                break;
                            case "j":
                                res.Append(dt.DayOfYear.ToString("D03"));
                                break;
                            case "e":
                                res.Append(dt.Day.ToString().PadLeft(2));
                                break;
                            case "U":
                                // week of year (sunday first day, 0-53), all days before Sunday are 0
                                res.Append(((dt.DayOfYear + 6 - weekOneSunday) / 7).ToString("D02"));
                                break;
                            case "W":
                                // week number of year (monday first day, 0-53), all days before Monday are 0
                                res.Append(((dt.DayOfYear + 6 - dayOffset) / 7).ToString("D02"));
                                break;
                            case "w":
                                res.Append(((int)dt.DayOfWeek).ToString());
                                break;
                            case "z":
                                if (tzinfo is null) break;
                                var offset = tzinfo.GetUtcOffset(dt);
                                res.Append(((offset < TimeSpan.Zero) ? "-" : "+") + offset.ToString("hhmm"));
                                break;
                            case "Z":
                                if (tzinfo is null) break;
                                res.Append(tzinfo.IsDaylightSavingTime(dt) ? tzinfo.DaylightName : tzinfo.StandardName);
                                break;
                            default: throw new InvalidOperationException();
                        }
                        break;
                }
            }
            return res.ToString();
        }

        private static string Strftime(
            CodeContext context,
            string format,
            TimeTuple value,
            TimeZoneInfo zone) {
            var result = new StringBuilder(format.Length);
            DateTimeFormatInfo names = PythonLocale
                .GetLocaleInfo(context)
                .Time
                .DateTimeFormat;
            int dayOfWeek = value.DayOfWeek;
            int dayOfYear = value.DayOfYear == 0
                ? 1
                : value.DayOfYear;

            for (int i = 0; i < format.Length; i++) {
                char current = format[i];
                if (current != '%') {
                    result.Append(current);
                    continue;
                }
                if (++i == format.Length) {
                    throw PythonOps.ValueError("Invalid format string");
                }

                char directive = format[i];
                if (directive is 'E' or 'O') {
                    if (++i == format.Length) {
                        throw PythonOps.ValueError("Invalid format string");
                    }
                    directive = format[i];
                }

                switch (directive) {
                    case '%': result.Append('%'); break;
                    case 'a':
                        result.Append(names.AbbreviatedDayNames[(dayOfWeek + 1) % 7]);
                        break;
                    case 'A':
                        result.Append(names.DayNames[(dayOfWeek + 1) % 7]);
                        break;
                    case 'b':
                        result.Append(names.AbbreviatedMonthNames[value.Month - 1]);
                        break;
                    case 'B':
                        result.Append(names.MonthNames[value.Month - 1]);
                        break;
                    case 'c':
                        result.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "{0} {1} {2,2} {3:D2}:{4:D2}:{5:D2} {6}",
                            names.AbbreviatedDayNames[(dayOfWeek + 1) % 7],
                            names.AbbreviatedMonthNames[value.Month - 1],
                            value.Day,
                            value.Hour,
                            value.Minute,
                            value.Second,
                            value.Year);
                        break;
                    case 'd':
                        result.Append(value.Day.ToString("D2", CultureInfo.InvariantCulture));
                        break;
                    case 'D':
                        result.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "{0:D2}/{1:D2}/{2:D2}",
                            value.Month,
                            value.Day,
                            NormalizeTwoDigitYear(value.Year));
                        break;
                    case 'e':
                        result.Append(value.Day.ToString(CultureInfo.InvariantCulture).PadLeft(2));
                        break;
                    case 'F':
                        result.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "{0:D4}-{1:D2}-{2:D2}",
                            value.Year,
                            value.Month,
                            value.Day);
                        break;
                    case 'H':
                        result.Append(value.Hour.ToString("D2", CultureInfo.InvariantCulture));
                        break;
                    case 'I': {
                        int hour = value.Hour % 12;
                        result.Append((hour == 0 ? 12 : hour).ToString("D2", CultureInfo.InvariantCulture));
                        break;
                    }
                    case 'j':
                        result.Append(dayOfYear.ToString("D03", CultureInfo.InvariantCulture));
                        break;
                    case 'm':
                        result.Append(value.Month.ToString("D2", CultureInfo.InvariantCulture));
                        break;
                    case 'M':
                        result.Append(value.Minute.ToString("D2", CultureInfo.InvariantCulture));
                        break;
                    case 'n': result.Append('\n'); break;
                    case 'p':
                        result.Append(value.Hour < 12
                            ? names.AMDesignator
                            : names.PMDesignator);
                        break;
                    case 'r':
                        result.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "{0:D2}:{1:D2}:{2:D2} {3}",
                            value.Hour % 12 == 0 ? 12 : value.Hour % 12,
                            value.Minute,
                            value.Second,
                            value.Hour < 12
                                ? names.AMDesignator
                                : names.PMDesignator);
                        break;
                    case 'S':
                        result.Append(value.Second.ToString("D2", CultureInfo.InvariantCulture));
                        break;
                    case 't': result.Append('\t'); break;
                    case 'T':
                        result.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "{0:D2}:{1:D2}:{2:D2}",
                            value.Hour,
                            value.Minute,
                            value.Second);
                        break;
                    case 'U': {
                        int firstSunday = (7 - (CivilDate.DayOfWeek(value.Year, 1, 1) + 1) % 7) % 7;
                        result.Append(((dayOfYear + 6 - firstSunday) / 7)
                            .ToString("D2", CultureInfo.InvariantCulture));
                        break;
                    }
                    case 'w':
                        result.Append(
                            ((value.DayOfWeek + 1) % 7)
                                .ToString(CultureInfo.InvariantCulture));
                        break;
                    case 'u':
                        result.Append(
                            (value.DayOfWeek + 1)
                                .ToString(CultureInfo.InvariantCulture));
                        break;
                    case 'W': {
                        int firstMonday = (7 - DayOfWeekOfFirstDay(value.Year)) % 7;
                        result.Append(((dayOfYear + 6 - firstMonday) / 7)
                            .ToString("D2", CultureInfo.InvariantCulture));
                        break;
                    }
                    case 'x':
                        result.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "{0:D2}/{1:D2}/{2:D2}",
                            value.Month,
                            value.Day,
                            NormalizeTwoDigitYear(value.Year));
                        break;
                    case 'X':
                        result.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "{0:D2}:{1:D2}:{2:D2}",
                            value.Hour,
                            value.Minute,
                            value.Second);
                        break;
                    case 'G':
                        result.Append(ISOWeek.GetYear(
                            new DateTime(value.Year, value.Month, value.Day))
                            .ToString(CultureInfo.InvariantCulture));
                        break;
                    case 'V':
                        result.Append(ISOWeek.GetWeekOfYear(
                            new DateTime(value.Year, value.Month, value.Day))
                            .ToString("D2", CultureInfo.InvariantCulture));
                        break;
                    case 'y':
                        result.Append(NormalizeTwoDigitYear(value.Year)
                            .ToString("D2", CultureInfo.InvariantCulture));
                        break;
                    case 'Y':
                        result.Append(FormatYear(value.Year, zeroPadToFour: true));
                        break;
                    case 'z': {
                        int offset = value.Gmtoff
                            ?? (int)zone.BaseUtcOffset.TotalSeconds;
                        char sign = offset < 0 ? '-' : '+';
                        offset = Math.Abs(offset);
                        result.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "{0}{1:D2}{2:D2}",
                            sign,
                            offset / 3600,
                            offset / 60 % 60);
                        break;
                    }
                    case 'Z':
                        result.Append(value.Zone
                            ?? (zone.IsDaylightSavingTime(DateTime.Now)
                                ? zone.DaylightName
                                : zone.StandardName));
                        break;
                    default:
                        throw PythonOps.ValueError("Invalid format string");
                }
            }

            return result.ToString();

            static int NormalizeTwoDigitYear(int year)
                => Math.Abs(year % 100);
        }

        private static int DayOfWeekOfFirstDay(int year)
            => CivilDate.DayOfWeek(year, 1, 1);

        private static string FormatYear(int year, bool zeroPadToFour) {
            string digits = Math.Abs((long)year)
                .ToString(CultureInfo.InvariantCulture);
            if (!zeroPadToFour) {
                return year < 0 ? "-" + digits : digits;
            }

            int padding = Math.Max(0, 4 - digits.Length - (year < 0 ? 1 : 0));
            return (year < 0 ? "-" : string.Empty)
                + new string('0', padding)
                + digits;
        }

        private static DateTime TimestampToUtcDateTime(object seconds)
            => new DateTime(TimestampToTicks(seconds), DateTimeKind.Utc);

        // unlike TimeZoneInfo.ConvertTimeFromUtc, this throws instead of clamping when the result is out of range
        internal static DateTime UtcToLocalDateTime(DateTime utc)
            => new DateTime(utc.Ticks + TimeZoneInfo.Local.GetUtcOffset(utc).Ticks);

        // The standard (non-DST) UTC offset in effect on the given date. Unlike TimeZoneInfo.Local.BaseUtcOffset
        // (a single zone-wide value), this is correct even for a jurisdiction that permanently changes its
        // standard offset (e.g. abolishing DST).
        private static TimeSpan GetStandardOffset(DateTime date) {
            TimeZoneInfo tz = TimeZoneInfo.Local;
            TimeSpan offset = tz.GetUtcOffset(date);
            if (tz.IsDaylightSavingTime(date)) {
                var rule = GetAdjustmentRules(tz).FirstOrDefault(r => r.DaylightDelta != TimeSpan.Zero
                                                                     && r.DateStart.Date <= date.Date && date.Date <= r.DateEnd.Date);
                if (rule != null) offset -= rule.DaylightDelta;
            }
            return offset;
        }

        private sealed class AdjustmentRulesCache(TimeZoneInfo tz, TimeZoneInfo.AdjustmentRule[] rules) {
            public TimeZoneInfo Tz { get; } = tz;
            public TimeZoneInfo.AdjustmentRule[] Rules { get; } = rules;
        }

        private static AdjustmentRulesCache? _adjustmentRulesCache;

        private static TimeZoneInfo.AdjustmentRule[] GetAdjustmentRules(TimeZoneInfo tz) {
            var cache = _adjustmentRulesCache;
            if (cache is null || !ReferenceEquals(cache.Tz, tz)) {
                cache = new AdjustmentRulesCache(tz, tz.GetAdjustmentRules());
                _adjustmentRulesCache = cache;
            }
            return cache.Rules;
        }

        private static DateTime RemoveDst(DateTime dt, bool always = false) {
            // Use the date-aware standard offset (GetStandardOffset), not TimeZoneInfo.Local.BaseUtcOffset
            if (always && TimeZoneInfo.Local.IsAmbiguousTime(dt)) {
                // the time occurs twice (at the end of DST), pick the daylight saving time offset
                return dt - (TimeZoneInfo.Local.GetAmbiguousTimeOffsets(dt).Max() - GetStandardOffset(dt));
            }

            if (always || TimeZoneInfo.Local.IsDaylightSavingTime(dt)) {
                dt -= TimeZoneInfo.Local.GetUtcOffset(dt) - GetStandardOffset(dt);
            }

            return dt;
        }

        private enum FormatInfoType {
            UserText,
            SimpleFormat,
            CustomFormat,
        }

        private class FormatInfo {
            public FormatInfo(string text) {
                Type = FormatInfoType.SimpleFormat;
                Text = text;
            }

            public FormatInfo(FormatInfoType type, string text) {
                Type = type;
                Text = text;
            }

            public FormatInfoType Type;
            public string Text;

            public override string ToString() {
                return string.Format("{0}:{1}", Type, Text);
            }
        }

        // temporary solution
        private static void AddTime(List<FormatInfo> newFormat) {
            newFormat.Add(new FormatInfo("HH"));
            newFormat.Add(new FormatInfo(FormatInfoType.UserText, ":"));
            newFormat.Add(new FormatInfo("mm"));
            newFormat.Add(new FormatInfo(FormatInfoType.UserText, ":"));
            newFormat.Add(new FormatInfo("ss"));
        }

        private static void AddDate(List<FormatInfo> newFormat) {
            newFormat.Add(new FormatInfo("MM"));
            newFormat.Add(new FormatInfo(FormatInfoType.UserText, "/"));
            newFormat.Add(new FormatInfo("dd"));
            newFormat.Add(new FormatInfo(FormatInfoType.UserText, "/"));
            newFormat.Add(new FormatInfo("yy"));
        }

        /// <summary>
        /// Represents the date components that we found while parsing the date.  Used for zeroing out values
        /// which have different defaults from CPython.  Currently we only know that we need to do this for
        /// the year.
        /// </summary>
        [Flags]
        private enum FoundDateComponents {
            None,
            Year = 0x01,
            Date = (Year),
            DayOfWeek = 0x02,
        }

        private static List<FormatInfo> PythonFormatToCLIFormat(string format) {
            List<FormatInfo> newFormat = new List<FormatInfo>();

            for (int i = 0; i < format.Length; i++) {
                var ch = format[i];
                if (ch == '%') {
                    if (i + 1 == format.Length) throw PythonOps.ValueError("Invalid format string");

                    switch (format[++i]) {
                        case 'a': newFormat.Add(new FormatInfo("ddd")); break;
                        case 'A': newFormat.Add(new FormatInfo("dddd")); break;
                        case 'b': newFormat.Add(new FormatInfo("MMM")); break;
                        case 'B': newFormat.Add(new FormatInfo("MMMM")); break;
                        case 'O':
                            if (i + 1 == format.Length) {
                                throw PythonOps.ValueError("Invalid format string");
                            }
                            switch (format[++i]) {
                                case 'b': newFormat.Add(new FormatInfo("MMM")); break;
                                case 'B': newFormat.Add(new FormatInfo("MMMM")); break;
                                case 'c':
                                    AddDate(newFormat);
                                    newFormat.Add(new FormatInfo(FormatInfoType.UserText, " "));
                                    AddTime(newFormat);
                                    break;
                                case 'd': newFormat.Add(new FormatInfo("dd")); break;
                                case 'H': newFormat.Add(new FormatInfo("HH")); break;
                                case 'I': newFormat.Add(new FormatInfo("hh")); break;
                                case 'm': newFormat.Add(new FormatInfo("MM")); break;
                                case 'M': newFormat.Add(new FormatInfo("mm")); break;
                                case 'S': newFormat.Add(new FormatInfo("ss")); break;
                                case 'w': newFormat.Add(new FormatInfo(FormatInfoType.CustomFormat, "w")); break;
                                case 'y': newFormat.Add(new FormatInfo("yy")); break;
                                default: throw PythonOps.ValueError("Invalid format string");
                            }
                            break;
                        case 'c':
                            AddDate(newFormat);
                            newFormat.Add(new FormatInfo(FormatInfoType.UserText, " "));
                            AddTime(newFormat);
                            break;
                        case 'd': newFormat.Add(new FormatInfo("dd")); break;
                        case 'D':
                            newFormat.Add(new FormatInfo("MM"));
                            newFormat.Add(new FormatInfo(FormatInfoType.UserText, "/"));
                            newFormat.Add(new FormatInfo("dd"));
                            newFormat.Add(new FormatInfo(FormatInfoType.UserText, "/"));
                            newFormat.Add(new FormatInfo("yy"));
                            break;
                        case 'e': newFormat.Add(new FormatInfo(FormatInfoType.CustomFormat, "e")); break;
                        case 'F':
                            newFormat.Add(new FormatInfo("yyyy"));
                            newFormat.Add(new FormatInfo(FormatInfoType.UserText, "-"));
                            newFormat.Add(new FormatInfo("MM"));
                            newFormat.Add(new FormatInfo(FormatInfoType.UserText, "-"));
                            newFormat.Add(new FormatInfo("dd"));
                            break;
                        case 'H': newFormat.Add(new FormatInfo("HH")); break;
                        case 'I': newFormat.Add(new FormatInfo("hh")); break;
                        case 'm': newFormat.Add(new FormatInfo("MM")); break;
                        case 'M': newFormat.Add(new FormatInfo("mm")); break;
                        case 'n': newFormat.Add(new FormatInfo(FormatInfoType.UserText, "\n")); break;
                        case 'p': newFormat.Add(new FormatInfo("tt")); break;
                        case 'r':
                            AddTime(newFormat);
                            newFormat.Add(new FormatInfo(FormatInfoType.UserText, " "));
                            newFormat.Add(new FormatInfo("tt"));
                            break;
                        case 'S': newFormat.Add(new FormatInfo("ss")); break;
                        case 't': newFormat.Add(new FormatInfo(FormatInfoType.UserText, "\t")); break;
                        case 'T':
                            AddTime(newFormat);
                            break;
                        case 'x': AddDate(newFormat); break;
                        case 'X': AddTime(newFormat); break;
                        case 'y': newFormat.Add(new FormatInfo("yy")); break;
                        case 'Y': newFormat.Add(new FormatInfo("yyyy")); break;
                        case '%': newFormat.Add(new FormatInfo("\\%")); break;

                        // format conversions not defined by the CLR, we will need to do special handling
                        case 'j': newFormat.Add(new FormatInfo(FormatInfoType.CustomFormat, "j")); break; // day of year
                        case 'f': newFormat.Add(new FormatInfo(FormatInfoType.CustomFormat, "f")); break; // microseconds
                        case 'W': newFormat.Add(new FormatInfo(FormatInfoType.CustomFormat, "W")); break; // week number (Monday-based)
                        case 'U': newFormat.Add(new FormatInfo(FormatInfoType.CustomFormat, "U")); break; // week number (Sunday-based)
                        case 'w': newFormat.Add(new FormatInfo(FormatInfoType.CustomFormat, "w")); break; // weekday number
                        case 'u': newFormat.Add(new FormatInfo(FormatInfoType.CustomFormat, "u")); break; // weekday number (Monday=1)
                        case 'G': newFormat.Add(new FormatInfo(FormatInfoType.CustomFormat, "G")); break; // ISO year
                        case 'V': newFormat.Add(new FormatInfo(FormatInfoType.CustomFormat, "V")); break; // ISO week
                        case 'z': newFormat.Add(new FormatInfo(FormatInfoType.CustomFormat, "z")); break; // UTC offset
                        case 'Z': newFormat.Add(new FormatInfo(FormatInfoType.CustomFormat, "Z")); break; // time zone name

                        default:
                            throw PythonOps.ValueError("Invalid format string");
                    }
                } else {
                    if (newFormat.Count == 0 || newFormat[newFormat.Count - 1].Type != FormatInfoType.UserText)
                        newFormat.Add(new FormatInfo(FormatInfoType.UserText, ch.ToString()));
                    else
                        newFormat[newFormat.Count - 1].Text += ch;
                }
            }

            return newFormat;
        }

        // weekday: Monday is 0, Sunday is 6
        internal static int Weekday(DateTime dt) {
            return Weekday(dt.DayOfWeek);
        }

        internal static int Weekday(DayOfWeek dayOfWeek) {
            if (dayOfWeek == DayOfWeek.Sunday) return 6;
            else return (int)dayOfWeek - 1;
        }

        // isoweekday: Monday is 1, Sunday is 7
        internal static int IsoWeekday(DateTime dt) {
            if (dt.DayOfWeek == DayOfWeek.Sunday) return 7;
            else return (int)dt.DayOfWeek;
        }

        internal static PythonTuple GetDateTimeTuple(DateTime dt, DayOfWeek? dayOfWeek = null, PythonDateTime.tzinfo? tz = null) {
            int last = -1;

            if (tz != null) {
                PythonDateTime.timedelta? delta = tz.dst(new PythonDateTime.datetime(dt));
                PythonDateTime.ThrowIfInvalid(delta, "dst");
                if (delta == null) {
                    last = -1;
                } else {
                    last = delta.__bool__() ? 1 : 0;
                }
            }
            return new struct_time(dt.Year, dt.Month, dt.Day, dt.Hour, dt.Minute, dt.Second, Weekday(dayOfWeek ?? dt.DayOfWeek), dt.DayOfYear, last);
        }

        internal static struct_time GetDateTimeTuple(
            DateTime dt,
            bool dstMode,
            string? zone = null,
            int gmtoff = 0) {
            return new struct_time(
                dt.Year,
                dt.Month,
                dt.Day,
                dt.Hour,
                dt.Minute,
                dt.Second,
                Weekday(dt),
                dt.DayOfYear,
                dstMode ? 1 : 0,
                zone,
                gmtoff);
        }

        private static int ToInt32(object? o)
            => Converter.TryConvertToIndex(o, out int i) ? i : throw PythonOps.TypeErrorForUnIndexableObject(o);

        private static DateTime GetDateTimeFromTuple(PythonTuple t, out int isDst) {
            if (t.__len__() != MaxIndex) throw PythonOps.TypeError("expected tuple of length {0}", MaxIndex);

            var year = ToInt32(t[YearIndex]);
            var month = ToInt32(t[MonthIndex]);
            var day = ToInt32(t[DayIndex]);
            var hour = ToInt32(t[HourIndex]);
            var minute = ToInt32(t[MinuteIndex]);
            var second = ToInt32(t[SecondIndex]);
            var weekday = ToInt32(t[WeekdayIndex]);
            ToInt32(t[DayOfYearIndex]); // validate
            isDst = ToInt32(t[IsDaylightSavingsIndex]);

            if (year < DateTime.MinValue.Year) throw PythonOps.OverflowError("year is too low");
            if (year > DateTime.MaxValue.Year) throw PythonOps.OverflowError("year is too high");
            if (weekday < -1 || weekday >= 7) throw PythonOps.ValueError("day of week is outside of 0-6 range");

            if (month == 0) month = 1;
            if (day == 0) day = 1;

            return new DateTime(year, month, day, hour, minute, second);
        }

        [MemberNotNull(nameof(sw))]
        private static void InitStopWatch() {
            if (sw == null) {
                sw = new Stopwatch();
                sw.Start();
            }
        }

        [PythonType]
        public class struct_time : PythonTuple {
            private static readonly PythonType _StructTimeType = DynamicHelpers.GetPythonTypeFromType(typeof(struct_time));
            public static readonly PythonTuple __match_args__ = PythonTuple.MakeTuple(
                "tm_year",
                "tm_mon",
                "tm_mday",
                "tm_hour",
                "tm_min",
                "tm_sec",
                "tm_wday",
                "tm_yday",
                "tm_isdst");
            private readonly string? _tmZone;
            private readonly object? _tmGmtoff;

            public object? tm_year => _data[0];
            public object? tm_mon => _data[1];
            public object? tm_mday => _data[2];
            public object? tm_hour => _data[3];
            public object? tm_min => _data[4];
            public object? tm_sec => _data[5];
            public object? tm_wday => _data[6];
            public object? tm_yday => _data[7];
            public object? tm_isdst => _data[8];
            public object? tm_zone {
                get => _tmZone;
                set => throw PythonOps.UnsetableProperty();
            }

            public object? tm_gmtoff {
                get => _tmGmtoff;
                set => throw PythonOps.UnsetableProperty();
            }

            public static int n_fields => 11;
            public static int n_sequence_fields => 9;
            public static int n_unnamed_fields => 0;

            internal struct_time(
                int year,
                int month,
                int day,
                int hour,
                int minute,
                int second,
                int dayOfWeek,
                int dayOfYear,
                int isDst,
                string? tmZone = null,
                object? tmGmtoff = null)
                : base(new object[] { year, month, day, hour, minute, second, dayOfWeek, dayOfYear, isDst }) {
                _tmZone = tmZone;
                _tmGmtoff = tmGmtoff;
            }

            internal struct_time(PythonTuple sequence)
                : this(
                    sequence,
                    sequence.Count >= 10
                        ? sequence[9] is char zoneChar
                            ? zoneChar.ToString()
                            : sequence[9] as string
                        : null,
                    sequence.Count == 11 ? sequence[10] : null) {
            }

            private struct_time(
                PythonTuple sequence,
                string? zone,
                object? gmtoff)
                : base(
                    new object?[] {
                        sequence[0],
                        sequence[1],
                        sequence[2],
                        sequence[3],
                        sequence[4],
                        sequence[5],
                        sequence[6],
                        sequence[7],
                        sequence[8]
                    }) {
                _tmZone = zone;
                _tmGmtoff = gmtoff;
            }

            public static struct_time __new__(CodeContext context, [NotNone] PythonType cls, int year, int month, int day, int hour, int minute, int second, int dayOfWeek, int dayOfYear, int isDst) {
                if (cls == _StructTimeType) {
                    return new struct_time(year, month, day, hour, minute, second, dayOfWeek, dayOfYear, isDst);
                }
                if (cls.CreateInstance(context, year, month, day, hour, minute, second, dayOfWeek, dayOfYear, isDst) is struct_time st) {
                    return st;
                }
                throw PythonOps.TypeError("{0} is not a subclass of time.struct_time", cls);
            }

            public static struct_time __new__(CodeContext context, [NotNone] PythonType cls, [NotNone] PythonTuple sequence) {
                int count = sequence.__len__();
                if (count < 9 || count > 11) {
                    throw PythonOps.TypeError(
                        "time.struct_time() takes a 9 to 11-sequence ({0}-sequence given)",
                        count);
                }
                if (cls == _StructTimeType) {
                    return new struct_time(sequence);
                }
                if (cls.CreateInstance(context, sequence) is struct_time st) {
                    return st;
                }
                throw PythonOps.TypeError("{0} is not a subclass of time.struct_time", cls);
            }

            public static struct_time __new__(
                CodeContext context,
                [NotNone] PythonType cls,
                [NotNone] PythonTuple sequence,
                [NotNone] PythonDictionary dict) {
                int count = sequence.__len__();
                if (count < 9 || count > 11) {
                    throw PythonOps.TypeError(
                        "time.struct_time() takes a 9 to 11-sequence ({0}-sequence given)",
                        count);
                }

                string? zone = count >= 10
                    ? sequence[9] is char zoneChar
                        ? zoneChar.ToString()
                        : sequence[9] as string
                    : null;
                object? gmtoff = count == 11 ? sequence[10] : null;
                if (dict is not null) {
                    foreach (object keyObject in dict.Keys) {
                        string? key = keyObject as string;
                        if (key is null
                            || key is not ("tm_zone" or "tm_gmtoff")
                            || key == "tm_zone" && count >= 10
                            || key == "tm_gmtoff" && count == 11) {
                            throw PythonOps.TypeError(
                                "time.struct_time() got duplicate or unexpected field name(s)");
                        }
                    }
                    if (dict.TryGetValue("tm_zone", out object zoneValue)) {
                        zone = zoneValue as string;
                    }
                    if (dict.TryGetValue("tm_gmtoff", out object gmtoffValue)
                        && gmtoffValue is not null) {
                        gmtoff = gmtoffValue;
                    }
                }
                if (cls == _StructTimeType) {
                    return new struct_time(sequence, zone, gmtoff);
                }
                if (cls.CreateInstance(context, sequence, dict) is struct_time st) {
                    return st;
                }
                throw PythonOps.TypeError(
                    "{0} is not a subclass of time.struct_time",
                    cls);
            }

            public static struct_time __new__(CodeContext context, [NotNone] PythonType cls, [NotNone] IEnumerable sequence) {
                return __new__(
                    context,
                    cls,
                    PythonTuple.MakeTuple(sequence.Cast<object>().ToArray()));
            }

            public static struct_time __new__(
                CodeContext context,
                [NotNone] PythonType cls,
                [NotNone] IEnumerable sequence,
                [NotNone] PythonDictionary dict) {
                return __new__(
                    context,
                    cls,
                    PythonTuple.MakeTuple(sequence.Cast<object>().ToArray()),
                    dict);
            }

            public struct_time __copy__() {
                return new struct_time(
                    PythonTuple.MakeTuple(_data),
                    _tmZone,
                    _tmGmtoff);
            }

            public struct_time __deepcopy__(
                CodeContext context,
                [NotNone] object memo) {
                object copy = Importer.ImportModule(context, null, "copy", false, 0);
                object deepcopy = PythonOps.GetBoundAttr(context, copy, "deepcopy");
                var values = new object[_data.Length];
                for (int i = 0; i < values.Length; i++) {
                    values[i] = PythonCalls.Call(
                        context,
                        deepcopy,
                        _data[i],
                        memo)!;
                }
                string? zone = _tmZone is null
                    ? null
                    : PythonCalls.Call(context, deepcopy, _tmZone, memo) as string;
                return new struct_time(
                    PythonTuple.MakeTuple(values),
                    zone,
                    _tmGmtoff);
            }

            public struct_time __replace__(
                CodeContext context,
                [ParamDictionary] IDictionary<object, object> kwargs) {
                var values = new object[_data.Length];
                Array.Copy(_data, values, values.Length);
                string? zone = _tmZone;
                object? gmtoff = _tmGmtoff;
                foreach (object keyObject in kwargs.Keys) {
                    string? key = keyObject as string;
                    int index = Array.IndexOf(
                        new[] {
                            "tm_year", "tm_mon", "tm_mday", "tm_hour", "tm_min",
                            "tm_sec", "tm_wday", "tm_yday", "tm_isdst",
                        },
                        key);
                    if (index >= 0) {
                        values[index] = kwargs[keyObject];
                    } else if (key == "tm_zone") {
                        zone = kwargs[keyObject] as string;
                    } else if (key == "tm_gmtoff") {
                        gmtoff = kwargs[keyObject];
                    } else {
                        throw PythonOps.TypeError(
                            "unexpected field name '{0}'",
                            key ?? PythonOps.Repr(context, keyObject));
                    }
                }
                return new struct_time(
                    PythonTuple.MakeTuple(values),
                    zone,
                    gmtoff);
            }

            public PythonTuple __reduce__() {
                var sequence = PythonTuple.MakeTuple(
                    tm_year,
                    tm_mon,
                    tm_mday,
                    tm_hour,
                    tm_min,
                    tm_sec,
                    tm_wday,
                    tm_yday,
                    tm_isdst);
                var state = new PythonDictionary {
                    ["tm_zone"] = _tmZone,
                    ["tm_gmtoff"] = _tmGmtoff
                };
                return PythonTuple.MakeTuple(
                    _StructTimeType,
                    PythonTuple.MakeTuple(sequence, state));
            }

            public static object __getnewargs__(CodeContext context, int year, int month, int day, int hour, int minute, int second, int dayOfWeek, int dayOfYear, int isDst) {
                return PythonTuple.MakeTuple(struct_time.__new__(context, _StructTimeType, year, month, day, hour, minute, second, dayOfWeek, dayOfYear, isDst));
            }

            public override string ToString() {
                return string.Format(
                    "time.struct_time(tm_year={0}, tm_mon={1}, tm_mday={2}, tm_hour={3}, tm_min={4}, tm_sec={5}, tm_wday={6}, tm_yday={7}, tm_isdst={8})",
                    //this.tm_year, this.tm_mon, this.tm_mday, this.tm_hour, this.tm_min, this.tm_sec, this.tm_wday, this.tm_yday, this.tm_isdst
                    _data);
            }

            public override string __repr__(CodeContext context) {
                return this.ToString();
            }
        }
    }
}
