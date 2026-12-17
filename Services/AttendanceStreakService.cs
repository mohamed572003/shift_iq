using ShiftIQ.API.Data;
using ShiftIQ.API.Models;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace ShiftIQ.API.Services
{
    public class AttendanceStreakService
    {
        private readonly AppDbContext _db;
        private readonly AttendanceRulesService _rulesService;
        private readonly IConfiguration _configuration;

        public const int BonusEvery = 5;

        public const int BonusPoints =
            AttendancePointsService.StreakBonusPoints;

        public record StreakDay(
            string Date,
            bool Kept,
            string Status);

        public AttendanceStreakService(
            AppDbContext db,
            AttendanceRulesService rulesService,
            IConfiguration configuration)
        {
            _db = db;
            _rulesService = rulesService;
            _configuration = configuration;
        }

        private static DateTime GetFirstEligibleDay(
            DateTime startDateUtc)
        {
            var localStart =
                AttendanceTimingService.ToLocal(startDateUtc);

            return localStart.TimeOfDay == TimeSpan.Zero
                ? localStart.Date
                : localStart.Date.AddDays(1);
        }

        public async Task<(
            int Current,
            int Best,
            int DaysToNextBonus,
            List<StreakDay> RecentDays)>
            CalculateStreakAsync(
                int employeeId,
                int companyId)
        {
            var startDate = _configuration
                .GetValue<DateTimeOffset?>(
                    "AttendancePoints:StartDateUtc")
                ?.UtcDateTime;

            DateTime bonusStartDate = startDate.HasValue
                ? GetFirstEligibleDay(startDate.Value)
                : DateTime.MaxValue.Date;

            var result = await EvaluateStreakAsync(
                employeeId,
                companyId,
                bonusStartDate);

            return (
                result.Current,
                result.Best,
                result.DaysToNextBonus,
                result.RecentDays);
        }

        private async Task<(
            int Current,
            int Best,
            int DaysToNextBonus,
            List<DateTime> BonusDates,
            List<StreakDay> RecentDays)>
            EvaluateStreakAsync(
                int employeeId,
                int companyId,
                DateTime bonusStartDate)
        {
            var rules = await _rulesService.GetAsync(
                companyId);

            if (rules == null)
                throw new InvalidOperationException(
                    "Company is inactive or not found.");

            var localNow =
                AttendanceTimingService.ToLocal(
                    DateTime.UtcNow);

            var today = localNow.Date;
            var recentStart = today.AddDays(-6);

            var bonusDates = new List<DateTime>();
            var recentDays = new List<StreakDay>();

            var assignments = await _db.ShiftAssignments
                .AsNoTracking()
                .Include(a => a.Shift)
                .Where(a =>
                    a.EmployeeId == employeeId &&
                    a.Shift.CompanyId == companyId)
                .ToListAsync();

            var attendances = await _db.Attendances
                .AsNoTracking()
                .Where(a =>
                    a.ShiftAssignment.EmployeeId == employeeId &&
                    a.ShiftAssignment.Shift.CompanyId == companyId)
                .Select(a => new
                {
                    a.ShiftAssignmentId,
                    a.CheckInAt,
                    a.Status,

                    a.ShiftAssignment.Shift.StartTime,
                    a.ShiftAssignment.Shift.EndTime,

                    a.ShiftAssignment.EffectiveFrom,
                    a.ShiftAssignment.EffectiveTo
                })
                .ToListAsync();

            // Resolve the actual shift date,
            // including early and overnight check-ins.
            var attendanceDays = attendances
                .Select(a =>
                {
                    var localCheckIn =
                        AttendanceTimingService.ToLocal(
                            a.CheckInAt);

                    var shiftStart =
                        AttendanceTimingService.FindShiftStart(
                            localCheckIn,
                            a.StartTime,
                            a.EndTime,
                            a.EffectiveFrom,
                            a.EffectiveTo);

                    return new
                    {
                        a.ShiftAssignmentId,
                        Date = shiftStart?.Date,
                        a.Status
                    };
                })
                .Where(a => a.Date.HasValue)
                .ToLookup(a =>
                    (a.ShiftAssignmentId, a.Date!.Value));

            var leaves = await _db.LeaveRequests
                .AsNoTracking()
                .Where(l =>
                    l.EmployeeId == employeeId &&
                    l.Status == "Approved")
                .ToListAsync();

            var firstDay = assignments.Count == 0
                ? recentStart
                : assignments.Min(a => a.EffectiveFrom).Date;

            if (firstDay > recentStart)
                firstDay = recentStart;

            int current = 0;
            int best = 0;
            int bonusStreak = 0;

            bool streakPending = false;

            void AddRecentDay(
                DateTime date,
                bool kept,
                string status)
            {
                if (date >= recentStart)
                {
                    recentDays.Add(new StreakDay(
                        date.ToString("yyyy-MM-dd"),
                        kept,
                        status));
                }
            }

            for (var date = firstDay;
                 date <= today;
                 date = date.AddDays(1))
            {
                // Weekly day off
                if (!rules.IsWorkingDay(date.DayOfWeek))
                {
                    AddRecentDay(date, false, "Day Off");
                    continue;
                }

                // Approved leave
                bool hasLeave = leaves.Any(l =>
                    l.StartDate.Date <= date &&
                    l.EndDate.Date >= date);

                if (hasLeave)
                {
                    AddRecentDay(date, false, "Leave");
                    continue;
                }

                // Assigned shifts
                var dailyAssignments = assignments
                    .Where(a =>
                        a.EffectiveFrom.Date <= date &&
                        (!a.EffectiveTo.HasValue ||
                         a.EffectiveTo.Value.Date >= date))
                    .ToList();

                if (dailyAssignments.Count == 0)
                {
                    AddRecentDay(date, false, "No Shift");
                    continue;
                }

                bool hasLate = false;
                bool hasAbsence = false;
                bool pendingDay = false;

                bool allEarly = true;

                foreach (var assignment in dailyAssignments)
                {
                    var records = attendanceDays[
                        (assignment.AssignmentId, date)];

                    // Late attendance breaks the streak.
                    if (records.Any(a => a.Status == "Late"))
                    {
                        hasLate = true;
                        allEarly = false;
                        continue;
                    }

                    // Both Early and On Time keep the streak.
                    if (records.Any(a =>
                        AttendanceTimingService
                            .IsSuccessfulAttendance(a.Status)))
                    {
                        if (records.Any(a =>
                            a.Status == "On Time"))
                        {
                            allEarly = false;
                        }

                        continue;
                    }

                    allEarly = false;

                    var shiftStart =
                        date.Add(assignment.Shift.StartTime);

                    var shiftEnd =
                        AttendanceTimingService.GetShiftEnd(
                            shiftStart,
                            assignment.Shift.StartTime,
                            assignment.Shift.EndTime);

                    if (localNow <= shiftEnd)
                    {
                        pendingDay = true;
                    }
                    else
                    {
                        hasAbsence = true;
                    }
                }

                // Failed attendance day
                if (hasLate || hasAbsence)
                {
                    AddRecentDay(
                        date,
                        false,
                        hasAbsence ? "Absent" : "Late");

                    if (!streakPending)
                    {
                        current = 0;
                        bonusStreak = 0;
                    }
                }

                // Shift has not ended yet
                else if (pendingDay)
                {
                    AddRecentDay(date, false, "Pending");

                    streakPending = true;
                }

                // Successful attendance day
                else
                {
                    string dayStatus = allEarly
                        ? "Early"
                        : "On Time";

                    AddRecentDay(
                        date,
                        true,
                        dayStatus);

                    if (streakPending)
                        continue;

                    current++;

                    best = Math.Max(best, current);

                    if (date >= bonusStartDate.Date)
                    {
                        bonusStreak++;

                        if (bonusStreak % BonusEvery == 0)
                        {
                            bonusDates.Add(date);
                        }
                    }
                }
            }

            int daysToNextBonus =
                BonusEvery - (bonusStreak % BonusEvery);

            return (
                current,
                best,
                daysToNextBonus,
                bonusDates,
                recentDays);
        }

        public async Task<int> SynchronizeStreakBonusesAsync(
            int employeeId,
            int companyId,
            DateTime startDateUtc)
        {
            await using var transaction =
                await _db.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable);

            var firstEligibleDay =
                GetFirstEligibleDay(startDateUtc);

            var result = await EvaluateStreakAsync(
                employeeId,
                companyId,
                firstEligibleDay);

            string prefix =
                $"Streak bonus #{companyId}:";

            var expectedReasons = result.BonusDates
                .Select(date =>
                    $"{prefix}{date:yyyy-MM-dd}")
                .ToHashSet();

            var existingTransactions =
                await _db.PointTransactions
                    .Where(p =>
                        p.EmployeeId == employeeId &&
                        p.PointColor ==
                            AttendancePointsService.Green &&
                        p.TransactionType == "StreakBonus" &&
                        p.Reason.StartsWith(prefix))
                    .ToListAsync();

            var existingBalances = existingTransactions
                .GroupBy(p => p.Reason)
                .ToDictionary(
                    g => g.Key,
                    g => g.Sum(p => p.Points));

            var allReasons = expectedReasons
                .Union(existingBalances.Keys)
                .ToList();

            int changes = 0;

            foreach (var reason in allReasons)
            {
                int expectedPoints =
                    expectedReasons.Contains(reason)
                        ? BonusPoints
                        : 0;

                int existingPoints =
                    existingBalances.GetValueOrDefault(reason);

                int difference =
                    expectedPoints - existingPoints;

                if (difference == 0)
                    continue;

                _db.PointTransactions.Add(
                    new PointTransaction
                    {
                        EmployeeId = employeeId,
                        Points = difference,

                        PointColor =
                            AttendancePointsService.Green,

                        TransactionType = "StreakBonus",
                        Reason = reason,
                        CreatedAt = DateTime.UtcNow
                    });

                changes++;
            }

            await _db.SaveChangesAsync();

            await transaction.CommitAsync();

            return changes;
        }
    }
}