using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShiftIQ.API.Data;
using ShiftIQ.API.Services;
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

            var now = AttendanceTimingService.ToLocal(
                DateTime.UtcNow);

            var assignments = await _db.ShiftAssignments
                .AsNoTracking()
                .Include(a => a.Shift)
                .Where(a =>
                    a.EmployeeId == employee.EmployeeId &&
                    a.Shift.IsActive &&
                    a.Shift.CompanyId == companyId)
                .ToListAsync();

            var currentAssignment = assignments
                .Select(a => new
                {
                    Assignment = a,

                    Start = AttendanceTimingService.FindShiftStart(
                        now,
                        a.Shift.StartTime,
                        a.Shift.EndTime,
                        a.EffectiveFrom,
                        a.EffectiveTo)
                })
                .Where(a => a.Start.HasValue)
                .OrderByDescending(a => a.Start!.Value <= now)
                .ThenByDescending(a => a.Start)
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