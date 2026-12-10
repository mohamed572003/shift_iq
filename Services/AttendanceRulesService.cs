using Microsoft.EntityFrameworkCore;
using ShiftIQ.API.Data;

namespace ShiftIQ.API.Services
{
    public record CompanyAttendanceRules(
        int CompanyId,
        int GracePeriodMinutes,
        decimal GeofenceRadiusMeters,
        decimal MaxGpsAccuracyMeters,
        int WorkingDaysMask = 31
    )
    {
        public int[] WorkingDays =>
            Enumerable.Range(0, 7)
                .Where(day => (WorkingDaysMask & (1 << day)) != 0)
                .ToArray();

        public bool IsWorkingDay(DayOfWeek day) =>
            (WorkingDaysMask & (1 << (int)day)) != 0;
    }

    public class AttendanceRulesService
    {
        private readonly AppDbContext _context;

        public AttendanceRulesService(AppDbContext context)
        {
            _context = context;
        }

        public async Task<CompanyAttendanceRules?> GetAsync(
            int companyId,
            CancellationToken cancellationToken = default)
        {
            return await _context.Companies
                .AsNoTracking()
                .Where(c =>
                    c.CompanyId == companyId &&
                    c.Status == "Active")
                .Select(c => new CompanyAttendanceRules(
                    c.CompanyId,
                    c.GracePeriodMinutes,
                    c.GeofenceRadiusMeters,
                    c.MaxGpsAccuracyMeters,
                    c.WorkingDaysMask
                ))
                .FirstOrDefaultAsync(cancellationToken);
        }
    }
}
