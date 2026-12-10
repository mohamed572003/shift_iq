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

        public const string Green = "Green";
        public const string Red = "Red";
        public const string Black = "Black";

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
                PointColor = Red,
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
                // Current balance for each color
                int currentGreenPoints = checkInTransactions
                    .Where(p => p.PointColor == Green)
                    .Sum(p => p.Points);

                int currentRedPoints = checkInTransactions
                    .Where(p => p.PointColor == Red)
                    .Sum(p => p.Points);

                // Correct balance based on attendance status
                int correctGreenPoints =
                    attendance.Status == "On Time"
                        ? OnTimePoints
                        : 0;

                int correctRedPoints =
                    attendance.Status == "Late"
                        ? LatePoints
                        : 0;

                // Calculate each color independently
                int greenDifference =
                    correctGreenPoints - currentGreenPoints;

                int redDifference =
                    correctRedPoints - currentRedPoints;

                // Adjust Green Points
                if (greenDifference != 0)
                {
                    _db.PointTransactions.Add(
                        new PointTransaction
                        {
                            EmployeeId = employeeId,
                            Points = greenDifference,
                            PointColor = Green,
                            TransactionType =
                                "AttendanceCorrection",
                            Reason = correctionReason,
                            CreatedAt = now
                        });
                }

                // Adjust Red Points
                if (redDifference != 0)
                {
                    _db.PointTransactions.Add(
                        new PointTransaction
                        {
                            EmployeeId = employeeId,
                            Points = redDifference,
                            PointColor = Red,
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
                            p.PointColor == Red &&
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
                            PointColor = Red,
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