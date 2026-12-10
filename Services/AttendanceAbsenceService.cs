using ShiftIQ.API.Data;
using ShiftIQ.API.Models;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace ShiftIQ.API.Services
{
    public class AttendanceAbsenceService
    {
        private readonly AppDbContext _db;
        private readonly AttendanceRulesService _rulesService;

        public AttendanceAbsenceService(
            AppDbContext db,
            AttendanceRulesService rulesService)
        {
            _db = db;
            _rulesService = rulesService;
        }

        public async Task<int> SynchronizeAbsencePointsAsync(
            int employeeId,
            int companyId,
            DateTime startDateUtc)
        {
            await using var transaction =
                await _db.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable);

            var rules = await _rulesService.GetAsync(companyId);

            if (rules == null)
                return 0;

            var timeZone = TimeZoneInfo.FindSystemTimeZoneById(
                "Egypt Standard Time");

            var localNow = TimeZoneInfo.ConvertTimeFromUtc(
                DateTime.UtcNow, timeZone);

            var localStart = TimeZoneInfo.ConvertTimeFromUtc(
                DateTime.SpecifyKind(
                    startDateUtc, DateTimeKind.Utc),
                timeZone);

            var firstEligibleDay = localStart.Date;

            if (localStart.TimeOfDay != TimeSpan.Zero)
            {
                firstEligibleDay =
                    firstEligibleDay.AddDays(1);
            }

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

                    return (
                        a.ShiftAssignmentId,
                        Date: date);
                })
                .ToHashSet();

            var leaves = await _db.LeaveRequests
                .AsNoTracking()
                .Where(l =>
                    l.EmployeeId == employeeId &&
                    l.Status == "Approved")
                .ToListAsync();

            string prefix = $"Absence #{companyId}:";

            var expectedReasons = new HashSet<string>();

            for (var date = firstEligibleDay;
                 date <= localNow.Date;
                 date = date.AddDays(1))
            {
                // Skip weekly holidays
                if (!rules.IsWorkingDay(date.DayOfWeek))
                    continue;

                // Skip approved leaves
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

                bool hasAttendance = false;
                bool allShiftsEnded = true;

                foreach (var assignment in dailyAssignments)
                {
                    if (attendanceDays.Contains(
                        (assignment.AssignmentId, date)))
                    {
                        hasAttendance = true;
                    }

                    var shiftEnd =
                        date.Add(assignment.Shift.EndTime);

                    // Overnight shift
                    if (assignment.Shift.StartTime >
                        assignment.Shift.EndTime)
                    {
                        shiftEnd = shiftEnd.AddDays(1);
                    }

                    if (localNow <= shiftEnd)
                    {
                        allShiftsEnded = false;
                    }
                }

                // Deduct once for a full absent day
                if (!hasAttendance && allShiftsEnded)
                {
                    expectedReasons.Add(
                        $"{prefix}{date:yyyy-MM-dd}");
                }
            }

            var existingTransactions =
                await _db.PointTransactions
                    .Where(p =>
                        p.EmployeeId == employeeId &&
                        p.PointColor == "Black" &&
                        p.TransactionType == "Absence" &&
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
                        ? AttendancePointsService.AbsentPoints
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
                        PointColor = "Black",
                        TransactionType = "Absence",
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