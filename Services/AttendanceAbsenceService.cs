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

            var localNow =
                AttendanceTimingService.ToLocal(
                    DateTime.UtcNow);

            var localStart =
                AttendanceTimingService.ToLocal(
                    startDateUtc);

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
                    a.ShiftAssignment.Shift.EndTime,

                    a.ShiftAssignment.EffectiveFrom,
                    a.ShiftAssignment.EffectiveTo
                })
                .ToListAsync();

            // Resolve the correct shift date,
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
                        Date = shiftStart?.Date
                    };
                })
                .Where(a => a.Date.HasValue)
                .Select(a => (
                    a.ShiftAssignmentId,
                    Date: a.Date!.Value))
                .ToHashSet();

            // Avoid changing absence balances when historical
            // attendance cannot be matched to its shift.
            bool hasUnresolvedAttendance = attendances.Any(a =>
                !AttendanceTimingService.FindShiftStart(
                    AttendanceTimingService.ToLocal(a.CheckInAt),
                    a.StartTime,
                    a.EndTime,
                    a.EffectiveFrom,
                    a.EffectiveTo).HasValue);

            if (hasUnresolvedAttendance)
                return 0;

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
                    // Any valid attendance prevents
                    // a full-day absence penalty.
                    if (attendanceDays.Contains(
                        (assignment.AssignmentId, date)))
                    {
                        hasAttendance = true;
                    }

                    var shiftStart =
                        date.Add(assignment.Shift.StartTime);

                    var shiftEnd =
                        AttendanceTimingService.GetShiftEnd(
                            shiftStart,
                            assignment.Shift.StartTime,
                            assignment.Shift.EndTime);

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
                        p.PointColor ==
                            AttendancePointsService.Black &&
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

                // Prevent duplicate point deductions
                if (difference == 0)
                    continue;

                _db.PointTransactions.Add(
                    new PointTransaction
                    {
                        EmployeeId = employeeId,

                        Points = difference,

                        PointColor =
                            AttendancePointsService.Black,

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