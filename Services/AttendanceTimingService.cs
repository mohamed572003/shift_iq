namespace ShiftIQ.API.Services
{
    public static class AttendanceTimingService
    {
        public const int CheckInWindowMinutes = 30;
        public const int EarlyThresholdMinutes = 15;

        private static readonly TimeZoneInfo WorkTimeZone =
            TimeZoneInfo.FindSystemTimeZoneById(
                "Egypt Standard Time");

        public static DateTime ToLocal(DateTime utcTime)
        {
            return TimeZoneInfo.ConvertTimeFromUtc(
                DateTime.SpecifyKind(
                    utcTime, DateTimeKind.Utc),
                WorkTimeZone);
        }

        public static DateTime ToUtc(DateTime localTime)
        {
            return TimeZoneInfo.ConvertTimeToUtc(
                DateTime.SpecifyKind(
                    localTime, DateTimeKind.Unspecified),
                WorkTimeZone);
        }

        public static DateTime GetShiftEnd(
            DateTime shiftStart,
            TimeSpan startTime,
            TimeSpan endTime)
        {
            var shiftEnd =
                shiftStart.Date.Add(endTime);

            if (startTime > endTime)
            {
                shiftEnd = shiftEnd.AddDays(1);
            }

            return shiftEnd;
        }

        public static DateTime? FindShiftStart(
            DateTime localTime,
            TimeSpan startTime,
            TimeSpan endTime,
            DateTime effectiveFrom,
            DateTime? effectiveTo)
        {
            return new[]
            {
                localTime.Date.AddDays(-1),
                localTime.Date,
                localTime.Date.AddDays(1)
            }
            .Where(date =>
                date >= effectiveFrom.Date &&
                (!effectiveTo.HasValue ||
                 date <= effectiveTo.Value.Date))
            .Select(date => date.Add(startTime))
            .Where(start =>
                localTime >= start.AddMinutes(
                    -CheckInWindowMinutes) &&
                localTime <= GetShiftEnd(
                    start, startTime, endTime))
            .OrderByDescending(start => start <= localTime)
            .ThenByDescending(start => start)
            .Select(start => (DateTime?)start)
            .FirstOrDefault();
        }

        public static string GetAttendanceStatus(
            DateTime localCheckIn,
            DateTime shiftStart,
            int gracePeriodMinutes)
        {
            if (localCheckIn <= shiftStart.AddMinutes(
                -EarlyThresholdMinutes))
            {
                return "Early";
            }

            if (localCheckIn <= shiftStart.AddMinutes(
                gracePeriodMinutes))
            {
                return "On Time";
            }

            return "Late";
        }

        public static bool IsSuccessfulAttendance(
            string status)
        {
            return status == "Early" ||
                   status == "On Time";
        }
    }
}