using ShiftIQ.API.Data;
using Microsoft.EntityFrameworkCore;

namespace ShiftIQ.API.Services
{
    public class AttendanceStreakService
    {
        private readonly AppDbContext _db;

        public const int BonusEvery = 5;
        public const int BonusPoints = 20;

        public AttendanceStreakService(AppDbContext db)
        {
            _db = db;
        }

        public async Task<List<DateTime>> GetOnTimeDaysAsync(
            int employeeId)
        {
            var records = await _db.Attendances
                .Where(a =>
                    a.ShiftAssignment.EmployeeId == employeeId &&
                    a.Status == "On Time")
                .Select(a => a.CheckInAt)
                .ToListAsync();

            var timeZone = TimeZoneInfo.FindSystemTimeZoneById(
                "Egypt Standard Time");

            return records
                .Select(date => TimeZoneInfo.ConvertTimeFromUtc(
                    DateTime.SpecifyKind(date, DateTimeKind.Utc),
                    timeZone).Date)
                .Distinct()
                .OrderBy(date => date)
                .ToList();
        }
    }
}