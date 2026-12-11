using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShiftIQ.API.Data;
using System.Security.Claims;

namespace ShiftIQ.API.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/attendance/today")]
    public class AttendanceTodayController : ControllerBase
    {
        private readonly AppDbContext _db;

        public AttendanceTodayController(AppDbContext db)
        {
            _db = db;
        }

        [HttpGet]
        public async Task<IActionResult> GetToday()
        {
            var userIdClaim =
                User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                ?? User.FindFirst("sub")?.Value;

            var companyIdClaim =
                User.FindFirst("companyId")?.Value;

            if (!int.TryParse(userIdClaim, out int userId) ||
                !int.TryParse(companyIdClaim, out int companyId))
            {
                return Unauthorized();
            }

            var employee = await _db.Employees
                .AsNoTracking()
                .FirstOrDefaultAsync(e =>
                    e.UserId == userId &&
                    e.Status == "Active" &&
                    e.Department.Branch.IsActive &&
                    e.Department.Branch.CompanyId == companyId);

            if (employee == null)
            {
                return Forbid();
            }

            var timeZone =
                TimeZoneInfo.FindSystemTimeZoneById(
                    "Egypt Standard Time");

            var now = TimeZoneInfo.ConvertTimeFromUtc(
                DateTime.UtcNow, timeZone);

            var assignments = await _db.ShiftAssignments
                .AsNoTracking()
                .Include(a => a.Shift)
                .Where(a =>
                    a.EmployeeId == employee.EmployeeId &&
                    a.Shift.IsActive &&
                    a.Shift.CompanyId == companyId)
                .ToListAsync();

            var currentAssignment = assignments
                .Select(a =>
                {
                    var start =
                        now.Date.Add(a.Shift.StartTime);

                    if (a.Shift.StartTime > a.Shift.EndTime &&
                        now.TimeOfDay <= a.Shift.EndTime)
                    {
                        start = start.AddDays(-1);
                    }

                    var end =
                        start.Date.Add(a.Shift.EndTime);

                    if (a.Shift.StartTime > a.Shift.EndTime)
                    {
                        end = end.AddDays(1);
                    }

                    return new
                    {
                        Assignment = a,
                        Start = start,
                        End = end
                    };
                })
                .Where(a =>
                    now >= a.Start &&
                    now <= a.End &&
                    a.Start.Date >=
                        a.Assignment.EffectiveFrom.Date &&
                    (!a.Assignment.EffectiveTo.HasValue ||
                     a.Start.Date <=
                        a.Assignment.EffectiveTo.Value.Date))
                .OrderByDescending(a => a.Start)
                .ThenByDescending(a =>
                    a.Assignment.AssignmentId)
                .FirstOrDefault();

            return Ok(new
            {
                employeeId = employee.EmployeeId,

                shiftAssignmentId =
                    currentAssignment?.Assignment.AssignmentId,

                hasActiveShift = currentAssignment != null
            });
        }
    }
}