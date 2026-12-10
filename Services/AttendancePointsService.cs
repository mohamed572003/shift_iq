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
    }
}