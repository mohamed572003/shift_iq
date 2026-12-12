using System.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShiftIQ.API.Data;
using ShiftIQ.API.DTOs.AttendanceCorrections;
using ShiftIQ.API.Models;

namespace ShiftIQ.API.Controllers
{
    [ApiController]
    [Route("api/attendance-corrections")]
    public class AttendanceCorrectionsController : ControllerBase
    {
        private readonly AppDbContext _context;

        public AttendanceCorrectionsController(AppDbContext context)
        {
            _context = context;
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

            // Get employee and linked user
            var employee = await _context.Employees
                .Include(e => e.User)
                .FirstOrDefaultAsync(e => e.EmployeeId == request.EmployeeId);

            if (employee?.User == null)
                return BadRequest("Employee user information is missing.");

            var correction = new AttendanceCorrection
            {
                EmployeeId = request.EmployeeId,
                AttendanceId = request.AttendanceId,
                RequestedCheckIn = request.RequestedCheckIn,
                RequestedCheckOut = request.RequestedCheckOut,
                Reason = request.Reason,
                Status = "Pending",
                CreatedAt = DateTime.UtcNow
            };

            _context.AttendanceCorrections.Add(correction);

            // Get HR users in the same company
            var hrUserIds = await _context.Users
                .Where(u =>
                    u.CompanyId == employee.User.CompanyId &&
                    u.RoleId == 2)
                .Select(u => u.UserId)
                .ToListAsync();

            // Create notification for each HR user
            var notifications = hrUserIds.Select(userId => new Notification
            {
                UserId = userId,
                Title = "New Attendance Correction Request",
                Message = $"{employee.User.FullName} submitted a new attendance correction request.",
                Type = "AttendanceCorrection",
                IsRead = false,
                CreatedAt = DateTime.UtcNow
            }).ToList();

            _context.Notifications.AddRange(notifications);

            await _context.SaveChangesAsync();

            return StatusCode(201, new
            {
                message = "Attendance correction request created successfully.",
                correctionId = correction.CorrectionId,
                status = correction.Status,
                notificationsSent = notifications.Count
            });
        }


        [HttpGet("my")]
        public async Task<IActionResult> GetMyCorrections([FromQuery] int employeeId)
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




        [HttpPut("{id}/approve")]
        public async Task<IActionResult> ApproveCorrection(
            int id,
            ReviewAttendanceCorrectionDto request)
        {
            await using var transaction =
                await _context.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable);

            var correction = await _context.AttendanceCorrections
                .Include(c => c.Employee)
                    .ThenInclude(e => e.User)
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

            var egyptTimeZone =
                TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time");

            DateTime ConvertToUtc(DateTime dateTime)
            {
                if (dateTime.Kind == DateTimeKind.Utc)
                    return dateTime;

                var localTime = DateTime.SpecifyKind(
                    dateTime, DateTimeKind.Unspecified);

                return TimeZoneInfo.ConvertTimeToUtc(
                    localTime, egyptTimeZone);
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

            var localCheckIn = TimeZoneInfo.ConvertTimeFromUtc(
                newCheckInUtc, egyptTimeZone);

            var shiftStart = localCheckIn.Date.Add(shift.StartTime);

            if (shift.StartTime > shift.EndTime &&
                localCheckIn.TimeOfDay <= shift.EndTime)
            {
                shiftStart = shiftStart.AddDays(-1);
            }

            var allowedTime = shiftStart.AddMinutes(
                shift.GracePeriodMinutes);

            attendance.Status = localCheckIn > allowedTime
                ? "Late"
                : "On Time";

            // Update attendance
            attendance.CheckInAt = newCheckInUtc;
            attendance.CheckOutAt = newCheckOutUtc;

            correction.Status = "Approved";
            correction.ReviewedBy = request.ReviewedBy;
            correction.ReviewedAt = DateTime.UtcNow;
            correction.DecisionNote = request.DecisionNote;

            // Create notification for the employee
            if (correction.Employee?.User == null)
                return BadRequest("Employee user information is missing.");

            var notification = new Notification
            {
                UserId = correction.Employee.User.UserId,
                Title = "Attendance Correction Approved",
                Message = "Your attendance correction request has been approved.",
                Type = "AttendanceCorrection",
                IsRead = false,
                CreatedAt = DateTime.UtcNow
            };

            _context.Notifications.Add(notification);

            await _context.SaveChangesAsync();

            await transaction.CommitAsync();

            return Ok(new
            {
                message = "Attendance correction approved successfully.",
                correctionId = correction.CorrectionId,
                attendanceId = attendance.AttendanceId,
                status = correction.Status,
                attendanceStatus = attendance.Status,
                notificationSent = true
            });
        }





        [HttpPut("{id}/reject")]
        public async Task<IActionResult> RejectCorrection(
            int id,
            ReviewAttendanceCorrectionDto request)
        {
            var correction = await _context.AttendanceCorrections
                .Include(c => c.Employee)
                    .ThenInclude(e => e.User)
                .FirstOrDefaultAsync(c => c.CorrectionId == id);

            if (correction == null)
                return NotFound("Attendance correction request not found.");

            if (correction.Status != "Pending")
                return BadRequest("This request has already been reviewed.");

            if (correction.Employee?.User == null)
                return BadRequest("Employee user information is missing.");

            correction.Status = "Rejected";
            correction.ReviewedBy = request.ReviewedBy;
            correction.ReviewedAt = DateTime.UtcNow;
            correction.DecisionNote = request.DecisionNote;

            var notification = new Notification
            {
                UserId = correction.Employee.User.UserId,
                Title = "Attendance Correction Rejected",
                Message = "Your attendance correction request has been rejected.",
                Type = "AttendanceCorrection",
                IsRead = false,
                CreatedAt = DateTime.UtcNow
            };

            _context.Notifications.Add(notification);

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "Attendance correction rejected successfully.",
                correctionId = correction.CorrectionId,
                status = correction.Status,
                notificationSent = true
            });
        }


    }
}