using Microsoft.EntityFrameworkCore;
using ShiftIQ.API.Data;

namespace ShiftIQ.API.Services
{
    public record CompanyAttendanceRules(
        int CompanyId,
        int GracePeriodMinutes,
        decimal GeofenceRadiusMeters,
        decimal MaxGpsAccuracyMeters
    );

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
                    c.MaxGpsAccuracyMeters
                ))
                .FirstOrDefaultAsync(cancellationToken);
        }
    }
}
