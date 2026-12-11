using System.Data;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShiftIQ.API.Data;
using ShiftIQ.API.DTOs.AttendanceCorrections;
using ShiftIQ.API.Models;
using ShiftIQ.API.Services;

namespace ShiftIQ.API.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/attendance-corrections")]
    public class AttendanceCorrectionsController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly AttendancePointsService _pointsService;
        private readonly AttendanceRulesService _rulesService;

        public AttendanceCorrectionsController(
            AppDbContext context,
            AttendancePointsService pointsService,
            AttendanceRulesService rulesService)
        {
            _context = context;
            _pointsService = pointsService;
            _rulesService = rulesService;
        }

        // Get authenticated user ID
        private int? GetUserId()
        {
            var claim =
                User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                ?? User.FindFirst("sub")?.Value;

            return int.TryParse(claim, out int id)
                ? id
                : null;
        }

        // Get authenticated company ID
        private int? GetCompanyId()
        {
            var claim = User.FindFirst("companyId")?.Value;

            return int.TryParse(claim, out int id)
                ? id
                : null;
        }

        // Get the employee associated with the JWT
        private async Task<int?> GetEmployeeIdAsync()
        {
            var userId = GetUserId();
            var companyId = GetCompanyId();

            if (!userId.HasValue || !companyId.HasValue)
                return null;

            return await _context.Employees
                .AsNoTracking()
                .Where(e =>
                    e.UserId == userId.Value &&
                    e.Status == "Active" &&
                    e.Department.Branch.IsActive &&
                    e.Department.Branch.CompanyId ==
                        companyId.Value)
                .Select(e => (int?)e.EmployeeId)
                .SingleOrDefaultAsync();
        }

        // Restrict correction requests to the current company
        private IQueryable<AttendanceCorrection> CompanyCorrections(
            int companyId)
        {
            return _context.AttendanceCorrections
                .Where(c =>
                    c.Employee.Department.Branch.CompanyId ==
                        companyId &&
                    c.Attendance.ShiftAssignment.EmployeeId ==
                        c.EmployeeId &&
                    c.Attendance.ShiftAssignment.Shift.CompanyId ==
                        companyId);
        }

        // Create correction request
        [HttpPost]
        public async Task<IActionResult> CreateCorrection(
            CreateAttendanceCorrectionDto request)
        {
            var employeeId = await GetEmployeeIdAsync();

            if (!employeeId.HasValue)
                return Forbid();

            if (request.EmployeeId != employeeId.Value)
                return Forbid();

            if (string.IsNullOrWhiteSpace(request.Reason))
                return BadRequest("Reason is required.");

            if (request.RequestedCheckIn == null &&
                request.RequestedCheckOut == null)
            {
                return BadRequest(
                    "At least one correction time is required.");
            }

            var companyId = GetCompanyId();

            var attendance = await _context.Attendances
                .Include(a => a.ShiftAssignment)
                .FirstOrDefaultAsync(a =>
                    a.AttendanceId == request.AttendanceId &&
                    a.ShiftAssignment.EmployeeId ==
                        employeeId.Value &&
                    a.ShiftAssignment.Shift.CompanyId ==
                        companyId);

            if (attendance == null)
            {
                return NotFound(
                    "Attendance record not found for this employee.");
            }

            var correction = new AttendanceCorrection
            {
                EmployeeId = employeeId.Value,
                AttendanceId = request.AttendanceId,
                RequestedCheckIn =
                    request.RequestedCheckIn?.UtcDateTime,
                RequestedCheckOut =
                    request.RequestedCheckOut?.UtcDateTime,
                Reason = request.Reason,
                Status = "Pending",
                CreatedAt = DateTime.UtcNow
            };

            _context.AttendanceCorrections.Add(correction);

            await _context.SaveChangesAsync();

            return StatusCode(201, new
            {
                message =
                    "Attendance correction request created successfully.",
                correctionId = correction.CorrectionId,
                status = correction.Status
            });
        }

        // Get only the authenticated employee's requests
        [HttpGet("my")]
        public async Task<IActionResult> GetMyCorrections(
            [FromQuery] int? employeeId = null)
        {
            var currentEmployeeId =
                await GetEmployeeIdAsync();

            if (!currentEmployeeId.HasValue)
                return Forbid();

            if (employeeId.HasValue &&
                employeeId.Value != currentEmployeeId.Value)
            {
                return Forbid();
            }

            var requests = await CompanyCorrections(
                    GetCompanyId()!.Value)
                .AsNoTracking()
                .Where(c =>
                    c.EmployeeId == currentEmployeeId.Value)
                .OrderByDescending(c => c.CreatedAt)
                .Select(c => new
                {
                    c.CorrectionId,
                    c.AttendanceId,
                    c.RequestedCheckIn,
                    c.RequestedCheckOut,
                    c.Reason,
                    c.Status,
                    c.CreatedAt,
                    c.ReviewedAt,
                    c.DecisionNote
                })
                .ToListAsync();

            return Ok(requests);
        }

        // HR and CompanyAdmin only
        [Authorize(Roles = "HR,CompanyAdmin")]
        [HttpGet]
        public async Task<IActionResult> GetAllCorrections()
        {
            var companyId = GetCompanyId();

            if (!companyId.HasValue)
                return Forbid();

            var requests = await CompanyCorrections(
                    companyId.Value)
                .AsNoTracking()
                .OrderByDescending(c => c.CreatedAt)
                .Select(c => new
                {
                    c.CorrectionId,
                    c.EmployeeId,
                    c.AttendanceId,
                    c.RequestedCheckIn,
                    c.RequestedCheckOut,
                    c.Reason,
                    c.Status,
                    c.CreatedAt,
                    c.ReviewedBy,
                    c.ReviewedAt,
                    c.DecisionNote
                })
                .ToListAsync();

            return Ok(requests);
        }

        // Approve correction
        [Authorize(Roles = "HR,CompanyAdmin")]
        [HttpPut("{id:int}/approve")]
        public async Task<IActionResult> ApproveCorrection(
            [FromRoute] int id,
            [FromBody] ReviewAttendanceCorrectionDto request)
        {
            var reviewerId = GetUserId();
            var companyId = GetCompanyId();

            if (!reviewerId.HasValue ||
                !companyId.HasValue)
            {
                return Forbid();
            }

            await using var transaction =
                await _context.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable);

            var correction = await CompanyCorrections(
                    companyId.Value)
                .Include(c => c.Attendance)
                    .ThenInclude(a => a.ShiftAssignment)
                        .ThenInclude(sa => sa.Shift)
                .FirstOrDefaultAsync(c =>
                    c.CorrectionId == id);

            if (correction == null)
                return NotFound(
                    "Attendance correction request not found.");

            if (correction.Status != "Pending")
                return BadRequest(
                    "This request has already been reviewed.");

            if (correction.RequestedCheckIn == null &&
                correction.RequestedCheckOut == null)
            {
                return BadRequest(
                    "No correction time was provided.");
            }

            var attendance = correction.Attendance;
            var shift = attendance.ShiftAssignment.Shift;

            var rules = await _rulesService.GetAsync(
                shift.CompanyId);

            if (rules == null)
            {
                return BadRequest(new
                {
                    message = "Company is inactive or not found.",
                    errorCode = "COMPANY_INACTIVE"
                });
            }

            var egyptTimeZone =
                TimeZoneInfo.FindSystemTimeZoneById(
                    "Egypt Standard Time");

            DateTime ConvertToUtc(DateTime dateTime)
            {
                return DateTime.SpecifyKind(
                    dateTime, DateTimeKind.Utc);
            }

            var newCheckInUtc =
                correction.RequestedCheckIn.HasValue
                    ? ConvertToUtc(
                        correction.RequestedCheckIn.Value)
                    : DateTime.SpecifyKind(
                        attendance.CheckInAt,
                        DateTimeKind.Utc);

            DateTime? newCheckOutUtc =
                correction.RequestedCheckOut.HasValue
                    ? ConvertToUtc(
                        correction.RequestedCheckOut.Value)
                    : attendance.CheckOutAt.HasValue
                        ? DateTime.SpecifyKind(
                            attendance.CheckOutAt.Value,
                            DateTimeKind.Utc)
                        : null;

            if (newCheckOutUtc.HasValue &&
                newCheckOutUtc.Value <= newCheckInUtc)
            {
                return BadRequest(
                    "Check-out must be after check-in.");
            }

            // Recalculate attendance status
            if (correction.RequestedCheckIn.HasValue)
            {
                var localCheckIn =
                    TimeZoneInfo.ConvertTimeFromUtc(
                        newCheckInUtc, egyptTimeZone);

                var shiftStart =
                    localCheckIn.Date.Add(shift.StartTime);

                if (shift.StartTime > shift.EndTime &&
                    localCheckIn.TimeOfDay <= shift.EndTime)
                {
                    shiftStart = shiftStart.AddDays(-1);
                }

                var allowedTime = shiftStart.AddMinutes(
                    rules.GracePeriodMinutes);

                attendance.Status =
                    localCheckIn > allowedTime
                        ? "Late"
                        : "On Time";
            }

            attendance.CheckInAt = newCheckInUtc;
            attendance.CheckOutAt = newCheckOutUtc;

            correction.Status = "Approved";

            // Reviewer identity comes from JWT
            correction.ReviewedBy = reviewerId.Value;
            correction.ReviewedAt = DateTime.UtcNow;
            correction.DecisionNote = request.DecisionNote;

            // Recalculate attendance points
            await _pointsService
                .RecalculateAttendancePointsAsync(attendance);

            await _context.SaveChangesAsync();

            await transaction.CommitAsync();

            return Ok(new
            {
                message =
                    "Attendance correction approved successfully.",
                correctionId = correction.CorrectionId,
                attendanceId = attendance.AttendanceId,
                status = correction.Status,
                attendanceStatus = attendance.Status
            });
        }

        // Reject correction
        [Authorize(Roles = "HR,CompanyAdmin")]
        [HttpPut("{id:int}/reject")]
        public async Task<IActionResult> RejectCorrection(
            [FromRoute] int id,
            [FromBody] ReviewAttendanceCorrectionDto request)
        {
            var reviewerId = GetUserId();
            var companyId = GetCompanyId();

            if (!reviewerId.HasValue ||
                !companyId.HasValue)
            {
                return Forbid();
            }

            await using var transaction =
                await _context.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable);

            var correction = await CompanyCorrections(
                    companyId.Value)
                .FirstOrDefaultAsync(c =>
                    c.CorrectionId == id);

            if (correction == null)
                return NotFound(
                    "Attendance correction request not found.");

            if (correction.Status != "Pending")
                return BadRequest(
                    "This request has already been reviewed.");

            correction.Status = "Rejected";
            correction.ReviewedBy = reviewerId.Value;
            correction.ReviewedAt = DateTime.UtcNow;
            correction.DecisionNote = request.DecisionNote;

            await _context.SaveChangesAsync();

            await transaction.CommitAsync();

            return Ok(new
            {
                message =
                    "Attendance correction rejected successfully.",
                correctionId = correction.CorrectionId,
                status = correction.Status
            });
        }
    }
}