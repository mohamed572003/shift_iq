using ShiftIQ.API.Data;
using ShiftIQ.API.Models;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace ShiftIQ.API.Services
{
    public class AttendancePointsService
    {
        private readonly AppDbContext _db;

        public AttendancePointsService(AppDbContext db)
        {
            _db = db;
        }

        public const int OnTimePoints = 10;
        public const int LatePoints = -5;
        public const int AbsentPoints = -10;
        public const int MissingCheckoutPoints = -5;
        public const int StreakBonusPoints = 20;

        public async Task<bool> AddMissingCheckoutPointsAsync(
            int employeeId, int attendanceId)
        {
            await using var dbTransaction =
                await _db.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable);

            var attendance = await _db.Attendances
                .Include(a => a.ShiftAssignment)
                .ThenInclude(sa => sa.Shift)
                .FirstOrDefaultAsync(a =>
                    a.AttendanceId == attendanceId &&
                    a.ShiftAssignment.EmployeeId == employeeId);

            if (attendance == null)
                return false;

            if (attendance.CheckOutAt != null)
                return false;

            var shift = attendance.ShiftAssignment.Shift;

            var timeZone = TimeZoneInfo.FindSystemTimeZoneById(
                "Egypt Standard Time");

            var now = DateTime.UtcNow;

            var localNow = TimeZoneInfo.ConvertTimeFromUtc(
                now, timeZone);

            var localCheckIn = TimeZoneInfo.ConvertTimeFromUtc(
                DateTime.SpecifyKind(
                    attendance.CheckInAt, DateTimeKind.Utc),
                timeZone);

            var shiftStart =
                localCheckIn.Date.Add(shift.StartTime);

            if (shift.StartTime > shift.EndTime &&
                localCheckIn.TimeOfDay <= shift.EndTime)
            {
                shiftStart = shiftStart.AddDays(-1);
            }

            var shiftEnd =
                shiftStart.Date.Add(shift.EndTime);

            if (shift.StartTime > shift.EndTime)
            {
                shiftEnd = shiftEnd.AddDays(1);
            }

            if (localNow <= shiftEnd)
                return false;

            string reason =
                $"Missing checkout #{attendanceId}";

            bool alreadyExists = await _db.PointTransactions
                .AnyAsync(p =>
                    p.EmployeeId == employeeId &&
                    p.TransactionType == "MissingCheckout" &&
                    p.Reason == reason);

            if (alreadyExists)
                return false;

            var transaction = new PointTransaction
            {
                EmployeeId = employeeId,
                Points = MissingCheckoutPoints,
                TransactionType = "MissingCheckout",
                Reason = reason,
                CreatedAt = now
            };

            _db.PointTransactions.Add(transaction);

            await _db.SaveChangesAsync();

            await dbTransaction.CommitAsync();

            return true;
        }

        // Recalculate points after an approved correction
        public async Task RecalculateAttendancePointsAsync(
            Attendance attendance)
        {
            if (_db.Database.CurrentTransaction == null)
            {
                throw new InvalidOperationException(
                    "An active database transaction is required.");
            }

            int employeeId =
                attendance.ShiftAssignment.EmployeeId;

            int attendanceId = attendance.AttendanceId;

            var now = DateTime.UtcNow;

            string checkInPrefix =
                $"Check-in #{attendanceId}:";

            string correctionReason =
                $"Check-in correction #{attendanceId}";

            var checkInTransactions =
                await _db.PointTransactions
                    .Where(p =>
                        p.EmployeeId == employeeId &&
                        (
                            (p.TransactionType == "Attendance" &&
                             p.Reason.StartsWith(checkInPrefix))
                            ||
                            (p.TransactionType == "AttendanceCorrection" &&
                             p.Reason == correctionReason)
                        ))
                    .ToListAsync();

            bool hasOriginalTransaction =
                checkInTransactions.Any(p =>
                    p.TransactionType == "Attendance");

            if (hasOriginalTransaction &&
                (attendance.Status == "On Time" ||
                 attendance.Status == "Late"))
            {
                int currentPoints =
                    checkInTransactions.Sum(p => p.Points);

                int correctPoints =
                    attendance.Status == "On Time"
                        ? OnTimePoints
                        : LatePoints;

                int difference =
                    correctPoints - currentPoints;

                if (difference != 0)
                {
                    _db.PointTransactions.Add(
                        new PointTransaction
                        {
                            EmployeeId = employeeId,
                            Points = difference,
                            TransactionType =
                                "AttendanceCorrection",
                            Reason = correctionReason,
                            CreatedAt = now
                        });
                }
            }

            // Refund missing checkout penalty
            // if checkout has been corrected

            if (attendance.CheckOutAt.HasValue)
            {
                string missingReason =
                    $"Missing checkout #{attendanceId}";

                string refundReason =
                    $"Missing checkout correction #{attendanceId}";

                int currentPenalty =
                    await _db.PointTransactions
                        .Where(p =>
                            p.EmployeeId == employeeId &&
                            (
                                (p.TransactionType == "MissingCheckout" &&
                                 p.Reason == missingReason)
                                ||
                                (p.TransactionType == "AttendanceCorrection" &&
                                 p.Reason == refundReason)
                            ))
                        .SumAsync(p => p.Points);

                if (currentPenalty < 0)
                {
                    _db.PointTransactions.Add(
                        new PointTransaction
                        {
                            EmployeeId = employeeId,
                            Points = -currentPenalty,
                            TransactionType =
                                "AttendanceCorrection",
                            Reason = refundReason,
                            CreatedAt = now
                        });
                }
            }
        }
    }
}