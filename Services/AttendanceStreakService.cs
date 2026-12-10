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

        public const int BonusEvery = 5;
        public const int BonusPoints = 20;

        public AttendanceStreakService(
            AppDbContext db,
            AttendanceRulesService rulesService)
        {
            _db = db;
            _rulesService = rulesService;
        }

        public async Task<(int Current, int Best, int DaysToNextBonus)>
            CalculateStreakAsync(int employeeId, int companyId)
        {
            var result = await EvaluateStreakAsync(
                employeeId, companyId);

            return (
                result.Current,
                result.Best,
                result.DaysToNextBonus);
        }

        private async Task<(
            int Current,
            int Best,
            int DaysToNextBonus,
            List<DateTime> BonusDates)>
            EvaluateStreakAsync(
                int employeeId,
                int companyId,
                DateTime? bonusStartDate = null)
        {
            var rules = await _rulesService.GetAsync(companyId);

            if (rules == null)
                throw new InvalidOperationException(
                    "Company is inactive or not found.");

            var timeZone = TimeZoneInfo.FindSystemTimeZoneById(
                "Egypt Standard Time");

            var localNow = TimeZoneInfo.ConvertTimeFromUtc(
                DateTime.UtcNow, timeZone);

            var today = localNow.Date;

            var bonusDates = new List<DateTime>();

            var assignments = await _db.ShiftAssignments
                .AsNoTracking()
                .Include(a => a.Shift)
                .Where(a =>
                    a.EmployeeId == employeeId &&
                    a.Shift.CompanyId == companyId)
                .ToListAsync();

            if (assignments.Count == 0)
                return (0, 0, BonusEvery, bonusDates);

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
                    a.ShiftAssignment.Shift.EndTime
                })
                .ToListAsync();

            var attendanceDays = attendances
                .Select(a =>
                {
                    var localCheckIn =
                        TimeZoneInfo.ConvertTimeFromUtc(
                            DateTime.SpecifyKind(
                                a.CheckInAt,
                                DateTimeKind.Utc),
                            timeZone);

                    var date = localCheckIn.Date;

                    if (a.StartTime > a.EndTime &&
                        localCheckIn.TimeOfDay <= a.EndTime)
                    {
                        date = date.AddDays(-1);
                    }

                    return new
                    {
                        a.ShiftAssignmentId,
                        Date = date,
                        a.Status
                    };
                })
                .ToLookup(a => (a.ShiftAssignmentId, a.Date));

            var leaves = await _db.LeaveRequests
                .AsNoTracking()
                .Where(l =>
                    l.EmployeeId == employeeId &&
                    l.Status == "Approved")
                .ToListAsync();

            var firstDay = assignments
                .Min(a => a.EffectiveFrom).Date;

            int current = 0;
            int best = 0;
            int bonusStreak = 0;

            for (var date = firstDay;
                 date <= today;
                 date = date.AddDays(1))
            {
                if (!rules.IsWorkingDay(date.DayOfWeek))
                    continue;

                bool hasLeave = leaves.Any(l =>
                    l.StartDate.Date <= date &&
                    l.EndDate.Date >= date);

                if (hasLeave)
                    continue;

                var dailyAssignments = assignments
                    .Where(a =>
                        a.EffectiveFrom.Date <= date &&
                        (!a.EffectiveTo.HasValue ||
                         a.EffectiveTo.Value.Date >= date))
                    .ToList();

                if (dailyAssignments.Count == 0)
                    continue;

                bool failedDay = false;
                bool pendingDay = false;

                foreach (var assignment in dailyAssignments)
                {
                    var records = attendanceDays[
                        (assignment.AssignmentId, date)];

                    if (records.Any(a => a.Status == "Late"))
                    {
                        failedDay = true;
                        break;
                    }

                    if (records.Any(a => a.Status == "On Time"))
                        continue;

                    var shiftEnd =
                        date.Add(assignment.Shift.EndTime);

                    if (assignment.Shift.StartTime >
                        assignment.Shift.EndTime)
                    {
                        shiftEnd = shiftEnd.AddDays(1);
                    }

                    if (localNow <= shiftEnd)
                    {
                        pendingDay = true;
                    }
                    else
                    {
                        failedDay = true;
                        break;
                    }
                }

                if (failedDay)
                {
                    current = 0;
                    bonusStreak = 0;
                }
                else if (pendingDay)
                {
                    break;
                }
                else
                {
                    current++;

                    best = Math.Max(best, current);

                    if (!bonusStartDate.HasValue ||
                        date >= bonusStartDate.Value.Date)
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
                bonusDates);
        }

        public async Task<int> SynchronizeStreakBonusesAsync(
            int employeeId,
            int companyId,
            DateTime startDateUtc)
        {
            await using var transaction =
                await _db.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable);

            var timeZone = TimeZoneInfo.FindSystemTimeZoneById(
                "Egypt Standard Time");

            var localStartDate =
                TimeZoneInfo.ConvertTimeFromUtc(
                    DateTime.SpecifyKind(
                        startDateUtc,
                        DateTimeKind.Utc),
                    timeZone);

            var firstEligibleDay = localStartDate.Date;

            if (localStartDate.TimeOfDay != TimeSpan.Zero)
            {
                firstEligibleDay =
                    firstEligibleDay.AddDays(1);
            }

            var result = await EvaluateStreakAsync(
                employeeId,
                companyId,
                firstEligibleDay);

            string prefix = $"Streak bonus #{companyId}:";

            var expectedReasons = result.BonusDates
                .Select(date =>
                    $"{prefix}{date:yyyy-MM-dd}")
                .ToHashSet();

            var existingTransactions =
                await _db.PointTransactions
                    .Where(p =>
                        p.EmployeeId == employeeId &&
                        p.PointColor == "Green" &&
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
                        PointColor = "Green",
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