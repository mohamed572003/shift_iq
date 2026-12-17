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

        // Resolve the correct shift occurrence
        private static DateTime? ResolveShiftStart(
            DateTime checkInUtc,
            ShiftAssignment assignment)
        {
            var localCheckIn =
                AttendanceTimingService.ToLocal(checkInUtc);

            return AttendanceTimingService.FindShiftStart(
                localCheckIn,
                assignment.Shift.StartTime,
                assignment.Shift.EndTime,
                assignment.EffectiveFrom,
                assignment.EffectiveTo);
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

            var now = DateTime.UtcNow;

            // Reject future correction times
            if ((request.RequestedCheckIn.HasValue &&
                 request.RequestedCheckIn.Value.UtcDateTime > now)
                ||
                (request.RequestedCheckOut.HasValue &&
                 request.RequestedCheckOut.Value.UtcDateTime > now))
            {
                return BadRequest(new
                {
                    message =
                        "Correction times cannot be in the future.",
                    errorCode = "FUTURE_CORRECTION_TIME"
                });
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
                CreatedAt = now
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
            var assignment = attendance.ShiftAssignment;
            var shift = assignment.Shift;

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

            var now = DateTime.UtcNow;

            var originalCheckInUtc =
                DateTime.SpecifyKind(
                    attendance.CheckInAt,
                    DateTimeKind.Utc);

            var newCheckInUtc =
                correction.RequestedCheckIn.HasValue
                    ? DateTime.SpecifyKind(
                        correction.RequestedCheckIn.Value,
                        DateTimeKind.Utc)
                    : originalCheckInUtc;

            DateTime? newCheckOutUtc =
                correction.RequestedCheckOut.HasValue
                    ? DateTime.SpecifyKind(
                        correction.RequestedCheckOut.Value,
                        DateTimeKind.Utc)
                    : attendance.CheckOutAt.HasValue
                        ? DateTime.SpecifyKind(
                            attendance.CheckOutAt.Value,
                            DateTimeKind.Utc)
                        : null;

            // Reject future attendance times
            if (newCheckInUtc > now ||
                (newCheckOutUtc.HasValue &&
                 newCheckOutUtc.Value > now))
            {
                return BadRequest(new
                {
                    message =
                        "Attendance times cannot be in the future.",
                    errorCode = "FUTURE_CORRECTION_TIME"
                });
            }

            // Check-out must be after check-in
            if (newCheckOutUtc.HasValue &&
                newCheckOutUtc.Value <= newCheckInUtc)
            {
                return BadRequest(new
                {
                    message =
                        "Check-out must be after check-in.",
                    errorCode = "INVALID_CHECKOUT_TIME"
                });
            }

            // Resolve the original shift occurrence
            var originalShiftStart =
                ResolveShiftStart(
                    originalCheckInUtc,
                    assignment);

            if (!originalShiftStart.HasValue)
            {
                return Conflict(new
                {
                    message =
                        "Original attendance does not match the current shift configuration.",
                    errorCode = "SHIFT_REVIEW_REQUIRED"
                });
            }

            // Resolve the corrected shift occurrence
            var correctedShiftStart =
                ResolveShiftStart(
                    newCheckInUtc,
                    assignment);

            if (!correctedShiftStart.HasValue)
            {
                return BadRequest(new
                {
                    message =
                        "Corrected check-in is outside the allowed shift window.",
                    errorCode = "INVALID_CHECKIN_TIME"
                });
            }

            // Prevent moving attendance to another shift date
            if (correctedShiftStart.Value !=
                originalShiftStart.Value)
            {
                return BadRequest(new
                {
                    message =
                        "Correction must belong to the original shift occurrence.",
                    errorCode = "SHIFT_DATE_MISMATCH"
                });
            }

            // Validate the corrected checkout window
            if (newCheckOutUtc.HasValue &&
                (correction.RequestedCheckOut.HasValue ||
                 correction.RequestedCheckIn.HasValue))
            {
                var localCheckOut =
                    AttendanceTimingService.ToLocal(
                        newCheckOutUtc.Value);

                if (localCheckOut >=
                    correctedShiftStart.Value.AddDays(1))
                {
                    return BadRequest(new
                    {
                        message =
                            "Corrected check-out is outside the allowed attendance period.",
                        errorCode = "INVALID_CHECKOUT_TIME"
                    });
                }
            }

            // Prevent duplicate attendance for the same shift
            if (correction.RequestedCheckIn.HasValue)
            {
                var shiftEnd =
                    AttendanceTimingService.GetShiftEnd(
                        correctedShiftStart.Value,
                        shift.StartTime,
                        shift.EndTime);

                var searchStartUtc =
                    DateTime.SpecifyKind(
                        correctedShiftStart.Value.Date.AddDays(-2),
                        DateTimeKind.Utc);

                var searchEndUtc =
                    DateTime.SpecifyKind(
                        shiftEnd.Date.AddDays(2),
                        DateTimeKind.Utc);

                var otherCheckIns =
                    await _context.Attendances
                        .AsNoTracking()
                        .Where(a =>
                            a.ShiftAssignmentId ==
                                attendance.ShiftAssignmentId &&
                            a.AttendanceId !=
                                attendance.AttendanceId &&
                            a.CheckInAt >= searchStartUtc &&
                            a.CheckInAt < searchEndUtc)
                        .Select(a => a.CheckInAt)
                        .ToListAsync();

                bool duplicateExists =
                    otherCheckIns.Any(checkIn =>
                        ResolveShiftStart(
                            checkIn,
                            assignment) ==
                        correctedShiftStart.Value);

                if (duplicateExists)
                {
                    return Conflict(new
                    {
                        message =
                            "Another attendance record already exists for this shift.",
                        errorCode = "DUPLICATE_CHECKIN"
                    });
                }

                // Recalculate Early, On Time or Late
                var localCheckIn =
                    AttendanceTimingService.ToLocal(
                        newCheckInUtc);

                attendance.Status =
                    AttendanceTimingService.GetAttendanceStatus(
                        localCheckIn,
                        correctedShiftStart.Value,
                        rules.GracePeriodMinutes);
            }

            // Update attendance
            attendance.CheckInAt = newCheckInUtc;
            attendance.CheckOutAt = newCheckOutUtc;

            // Approve correction
            correction.Status = "Approved";

            // Reviewer identity comes from JWT
            correction.ReviewedBy = reviewerId.Value;
            correction.ReviewedAt = now;
            correction.DecisionNote = request.DecisionNote;

            // Recalculate attendance points
            await _pointsService
                .RecalculateAttendancePointsAsync(attendance);

            await _context.SaveChangesAsync();

            // Commit attendance, correction and points together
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