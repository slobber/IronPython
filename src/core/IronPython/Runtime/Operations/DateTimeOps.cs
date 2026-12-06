// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Numerics;

namespace IronPython.Runtime.Operations {
    public static class DateTimeOps {
        public static PythonTuple __getnewargs__(DateTime self) => PythonTuple.MakeTuple((BigInteger)self.Ticks, self.Kind);

        public static DateTime FromPythonDateTime(object value) {
            if (value is DateTime dateTime) {
                return dateTime;
            }

            CodeContext context = DefaultContext.Default;
            int Get(string name) => Converter.ConvertToInt32(
                PythonOps.GetBoundAttr(context, value, name));

            return new DateTime(
                Get("year"),
                Get("month"),
                Get("day"),
                Get("hour"),
                Get("minute"),
                Get("second"),
                Get("microsecond") * 10);
        }
    }
}
