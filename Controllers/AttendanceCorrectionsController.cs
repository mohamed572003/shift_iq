using System.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShiftIQ.API.Data;
using ShiftIQ.API.DTOs.AttendanceCorrections;
using ShiftIQ.API.Models;
using ShiftIQ.API.Services;

namespace ShiftIQ.API.Controllers
{
    [ApiController]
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

        [HttpPost]
        public async Task<IActionResult> CreateCorrection(
            CreateAttendanceCorrectionDto request)
        {
            if (string.IsNullOrWhiteSpace(request.Reason))
                return BadRequest("Reason is required.");

            if (request.RequestedCheckIn == null &&
                request.RequestedCheckOut == null)
                return BadRequest("At least one correction time is required.");

            var attendance = await _context.Attendances
                .Include(a => a.ShiftAssignment)
                .FirstOrDefaultAsync(a =>
                    a.AttendanceId == request.AttendanceId &&
                    a.ShiftAssignment.EmployeeId == request.EmployeeId);

            if (attendance == null)
                return NotFound("Attendance record not found for this employee.");

            var correction = new AttendanceCorrection
            {
                EmployeeId = request.EmployeeId,
                AttendanceId = request.AttendanceId,
                RequestedCheckIn = request.RequestedCheckIn?.UtcDateTime,
                RequestedCheckOut = request.RequestedCheckOut?.UtcDateTime,
                Reason = request.Reason,
                Status = "Pending",
                CreatedAt = DateTime.UtcNow
            };

            _context.AttendanceCorrections.Add(correction);

            await _context.SaveChangesAsync();

            return StatusCode(201, new
            {
                message = "Attendance correction request created successfully.",
                correctionId = correction.CorrectionId,
                status = correction.Status
            });
        }

        [HttpGet("my")]
        public async Task<IActionResult> GetMyCorrections(
            [FromQuery] int employeeId)
        {
            var requests = await _context.AttendanceCorrections
                .Where(c => c.EmployeeId == employeeId)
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

        [HttpGet]
        public async Task<IActionResult> GetAllCorrections()
        {
            var requests = await _context.AttendanceCorrections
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

        [HttpPut("{id:int}/approve")]
        public async Task<IActionResult> ApproveCorrection(
            [FromRoute] int id,
            [FromBody] ReviewAttendanceCorrectionDto request)
        {
            await using var transaction =
                await _context.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable);

            var correction = await _context.AttendanceCorrections
                .Include(c => c.Attendance)
                    .ThenInclude(a => a.ShiftAssignment)
                        .ThenInclude(sa => sa.Shift)
                .FirstOrDefaultAsync(c => c.CorrectionId == id);

            if (correction == null)
                return NotFound("Attendance correction request not found.");

            if (correction.Status != "Pending")
                return BadRequest("This request has already been reviewed.");

            if (correction.RequestedCheckIn == null &&
                correction.RequestedCheckOut == null)
                return BadRequest("No correction time was provided.");

            var attendance = correction.Attendance;
            var shift = attendance.ShiftAssignment.Shift;

            // Get company attendance rules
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

            var newCheckInUtc = correction.RequestedCheckIn.HasValue
                ? ConvertToUtc(correction.RequestedCheckIn.Value)
                : DateTime.SpecifyKind(
                    attendance.CheckInAt, DateTimeKind.Utc);

            DateTime? newCheckOutUtc =
                correction.RequestedCheckOut.HasValue
                    ? ConvertToUtc(correction.RequestedCheckOut.Value)
                    : attendance.CheckOutAt.HasValue
                        ? DateTime.SpecifyKind(
                            attendance.CheckOutAt.Value,
                            DateTimeKind.Utc)
                        : null;

            if (newCheckOutUtc.HasValue &&
                newCheckOutUtc.Value <= newCheckInUtc)
            {
                return BadRequest("Check-out must be after check-in.");
            }

            // Recalculate status only when check-in is corrected
            if (correction.RequestedCheckIn.HasValue)
            {
                var localCheckIn = TimeZoneInfo.ConvertTimeFromUtc(
                    newCheckInUtc, egyptTimeZone);

                var shiftStart = localCheckIn.Date.Add(
                    shift.StartTime);

                // Handle overnight shifts
                if (shift.StartTime > shift.EndTime &&
                    localCheckIn.TimeOfDay <= shift.EndTime)
                {
                    shiftStart = shiftStart.AddDays(-1);
                }

                // Use company grace period
                var allowedTime = shiftStart.AddMinutes(
                    rules.GracePeriodMinutes);

                attendance.Status = localCheckIn > allowedTime
                    ? "Late"
                    : "On Time";
            }

            attendance.CheckInAt = newCheckInUtc;
            attendance.CheckOutAt = newCheckOutUtc;

            correction.Status = "Approved";
            correction.ReviewedBy = request.ReviewedBy;
            correction.ReviewedAt = DateTime.UtcNow;
            correction.DecisionNote = request.DecisionNote;

            // Recalculate attendance points
            await _pointsService.RecalculateAttendancePointsAsync(
                attendance);

            await _context.SaveChangesAsync();

            await transaction.CommitAsync();

            return Ok(new
            {
                message = "Attendance correction approved successfully.",
                correctionId = correction.CorrectionId,
                attendanceId = attendance.AttendanceId,
                status = correction.Status,
                attendanceStatus = attendance.Status
            });
        }

        [HttpPut("{id:int}/reject")]
        public async Task<IActionResult> RejectCorrection(
            [FromRoute] int id,
            [FromBody] ReviewAttendanceCorrectionDto request)
        {
            var correction = await _context.AttendanceCorrections
                .FirstOrDefaultAsync(c => c.CorrectionId == id);

            if (correction == null)
                return NotFound("Attendance correction request not found.");

            if (correction.Status != "Pending")
                return BadRequest("This request has already been reviewed.");

            correction.Status = "Rejected";
            correction.ReviewedBy = request.ReviewedBy;
            correction.ReviewedAt = DateTime.UtcNow;
            correction.DecisionNote = request.DecisionNote;

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "Attendance correction rejected successfully.",
                correctionId = correction.CorrectionId,
                status = correction.Status
            });
        }
    }
}