using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using ShiftIQ.API.Data;
using shiftIQ.API.DTOs;
using ShiftIQ.API.Models;
using System.Data;
using ShiftIQ.API.Services;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;

namespace shiftIQ.API.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/[controller]")]
    public class AttendanceController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly IWebHostEnvironment _env;
        private readonly AttendancePointsService _pointsService;
        private readonly AttendanceRulesService _rulesService;

        public AttendanceController(
            AppDbContext db,
            IWebHostEnvironment env,
            AttendancePointsService pointsService,
            AttendanceRulesService rulesService)
        {
            _db = db;
            _env = env;
            _pointsService = pointsService;
            _rulesService = rulesService;
        }

        // Calculate distance between GPS coordinates
        private static double CalculateDistance(
            double lat1, double lon1,
            double lat2, double lon2)
        {
            const double EarthRadiusMeters = 6371000;

            double lat1Rad = lat1 * Math.PI / 180;
            double lat2Rad = lat2 * Math.PI / 180;

            double deltaLat = (lat2 - lat1) * Math.PI / 180;
            double deltaLon = (lon2 - lon1) * Math.PI / 180;

            double a =
                Math.Sin(deltaLat / 2) * Math.Sin(deltaLat / 2) +
                Math.Cos(lat1Rad) * Math.Cos(lat2Rad) *
                Math.Sin(deltaLon / 2) * Math.Sin(deltaLon / 2);

            a = Math.Clamp(a, 0, 1);

            double c = 2 * Math.Atan2(
                Math.Sqrt(a), Math.Sqrt(1 - a));

            return EarthRadiusMeters * c;
        }

        // Resolve shift occurrence
        private static DateTime? ResolveShiftStart(
            DateTime localTime,
            ShiftAssignment assignment,
            Shift shift)
        {
            return AttendanceTimingService.FindShiftStart(
                localTime,
                shift.StartTime,
                shift.EndTime,
                assignment.EffectiveFrom,
                assignment.EffectiveTo);
        }

        // Get employee identity from JWT
        private async Task<int?> GetCurrentEmployeeIdAsync()
        {
            var userClaim =
                User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                ?? User.FindFirst("sub")?.Value;

            var companyClaim =
                User.FindFirst("companyId")?.Value;

            if (!int.TryParse(userClaim, out int userId) ||
                !int.TryParse(companyClaim, out int companyId))
            {
                return null;
            }

            return await _db.Employees
                .AsNoTracking()
                .Where(e =>
                    e.UserId == userId &&
                    e.Status == "Active" &&
                    e.Department.Branch.IsActive &&
                    e.Department.Branch.CompanyId == companyId &&
                    e.Department.Branch.Company.Status == "Active")
                .Select(e => (int?)e.EmployeeId)
                .SingleOrDefaultAsync();
        }

        // Restrict attendance to authenticated employee and company
        private IQueryable<Attendance> MyAttendance(int employeeId)
        {
            int companyId =
                int.Parse(User.FindFirst("companyId")!.Value);

            return _db.Attendances.Where(a =>
                a.ShiftAssignment.EmployeeId == employeeId &&
                a.ShiftAssignment.Shift.CompanyId == companyId &&
                a.ShiftAssignment.Employee.Department.Branch.CompanyId
                    == companyId);
        }

        // Restore UTC information after reading datetime2
        private static Attendance MarkUtc(Attendance record)
        {
            record.CheckInAt = DateTime.SpecifyKind(
                record.CheckInAt, DateTimeKind.Utc);

            if (record.CheckOutAt.HasValue)
            {
                record.CheckOutAt = DateTime.SpecifyKind(
                    record.CheckOutAt.Value, DateTimeKind.Utc);
            }

            return record;
        }

        // Detect SQL Server deadlocks
        private static bool IsDeadlock(Exception exception)
        {
            for (Exception? current = exception;
                current != null;
                current = current.InnerException)
            {
                if (current is SqlException sql &&
                    sql.Number == 1205)
                {
                    return true;
                }
            }

            return false;
        }

        // POST: api/Attendance/check-in
        [HttpPost("check-in")]
        public async Task<IActionResult> CheckIn(
            [FromBody] CheckInRequest request)
        {
            // Demo endpoints must not run in production
            if (!_env.IsDevelopment())
                return NotFound();

            var employeeId = await GetCurrentEmployeeIdAsync();

            if (!employeeId.HasValue)
                return Forbid();

            if (request.EmployeeId != employeeId.Value)
            {
                return StatusCode(403, new
                {
                    message = "Employee is not allowed."
                });
            }

            int companyId =
                int.Parse(User.FindFirst("companyId")!.Value);

            // Temporary QR validation
            if (request.QrToken != "TEST-QR-001")
            {
                return Unauthorized(new
                {
                    message = "Invalid QR token.",
                    errorCode = "QR_INVALID"
                });
            }

            // Temporary device validation
            if (request.DeviceId != "TEST-DEVICE-001")
            {
                return Unauthorized(new
                {
                    message = "Device is not trusted.",
                    errorCode = "DEVICE_UNKNOWN"
                });
            }

            // Validate GPS input
            if (!request.Latitude.HasValue ||
                !request.Longitude.HasValue ||
                !request.AccuracyMeters.HasValue)
            {
                return BadRequest(new
                {
                    message = "GPS location and accuracy are required.",
                    errorCode = "GPS_REQUIRED"
                });
            }

            double latitude = request.Latitude.Value;
            double longitude = request.Longitude.Value;
            double accuracy = request.AccuracyMeters.Value;

            if (!double.IsFinite(latitude) ||
                !double.IsFinite(longitude) ||
                !double.IsFinite(accuracy) ||
                latitude < -90 ||
                latitude > 90 ||
                longitude < -180 ||
                longitude > 180 ||
                accuracy < 0)
            {
                return BadRequest(new
                {
                    message = "Invalid GPS coordinates or accuracy.",
                    errorCode = "INVALID_GPS"
                });
            }

            try
            {
                await using var transaction =
                    await _db.Database.BeginTransactionAsync(
                        IsolationLevel.Serializable);

                // Read employee, assignment, shift and branch
                var data = await (
                    from assignment in _db.ShiftAssignments
                    join employee in _db.Employees
                        on assignment.EmployeeId
                        equals employee.EmployeeId
                    join shift in _db.Shifts
                        on assignment.ShiftId
                        equals shift.ShiftId
                    join department in _db.Departments
                        on employee.DepartmentId
                        equals department.DepartmentId
                    join branch in _db.Branches
                        on department.BranchId
                        equals branch.BranchId
                    where assignment.AssignmentId ==
                          request.ShiftAssignmentId
                       && employee.EmployeeId ==
                          employeeId.Value
                       && branch.CompanyId == companyId
                       && shift.CompanyId == companyId
                    select new
                    {
                        Assignment = assignment,
                        Employee = employee,
                        Shift = shift,
                        Branch = branch
                    })
                    .AsNoTracking()
                    .FirstOrDefaultAsync();

                if (data == null)
                {
                    return NotFound(new
                    {
                        message =
                            "Employee or shift assignment not found.",
                        errorCode = "NO_SHIFT"
                    });
                }

                // Validate employee, shift and company
                if (data.Employee.Status != "Active" ||
                    !data.Shift.IsActive ||
                    !data.Branch.IsActive ||
                    data.Shift.CompanyId != data.Branch.CompanyId)
                {
                    return BadRequest(new
                    {
                        message =
                            "Employee, shift or branch is invalid.",
                        errorCode = "NO_SHIFT"
                    });
                }

                // Get dynamic company attendance rules
                var rules = await _rulesService.GetAsync(
                    data.Branch.CompanyId);

                if (rules == null)
                {
                    return BadRequest(new
                    {
                        message =
                            "Company is inactive or not found.",
                        errorCode = "COMPANY_INACTIVE"
                    });
                }

                // Validate GPS accuracy
                double maxGpsAccuracy =
                    (double)rules.MaxGpsAccuracyMeters;

                if (accuracy > maxGpsAccuracy)
                {
                    return BadRequest(new
                    {
                        message =
                            "GPS accuracy is too low. Please retry.",
                        errorCode = "LOW_ACCURACY",
                        accuracyMeters = accuracy,
                        maxAllowedAccuracyMeters =
                            maxGpsAccuracy
                    });
                }

                var now = DateTime.UtcNow;

                var localNow =
                    AttendanceTimingService.ToLocal(now);

                // Resolve current shift including early check-in
                var resolvedStart = ResolveShiftStart(
                    localNow,
                    data.Assignment,
                    data.Shift);

                if (!resolvedStart.HasValue)
                {
                    return BadRequest(new
                    {
                        message =
                            "Check-in is outside the scheduled shift.",
                        errorCode = "NO_SHIFT"
                    });
                }

                var shiftStart = resolvedStart.Value;

                var shiftEnd =
                    AttendanceTimingService.GetShiftEnd(
                        shiftStart,
                        data.Shift.StartTime,
                        data.Shift.EndTime);

                // Calculate distance from actual branch
                double distance = CalculateDistance(
                    latitude,
                    longitude,
                    (double)data.Branch.Latitude,
                    (double)data.Branch.Longitude);

                double allowedRadius =
                    (double)rules.GeofenceRadiusMeters;

                if (distance > allowedRadius)
                {
                    return BadRequest(new
                    {
                        message =
                            "You are outside the allowed branch location.",
                        errorCode = "OUTSIDE_GEOFENCE",
                        distanceMeters = Math.Round(distance, 2),
                        allowedRadiusMeters = allowedRadius
                    });
                }

                // Search candidate records around the shift.
                // Use a wider UTC range to cover midnight and DST.
                var searchStartUtc =
                    DateTime.SpecifyKind(
                        shiftStart.Date.AddDays(-2),
                        DateTimeKind.Utc);

                var searchEndUtc =
                    DateTime.SpecifyKind(
                        shiftEnd.Date.AddDays(2),
                        DateTimeKind.Utc);

                var existingCheckIns =
                    await _db.Attendances
                        .AsNoTracking()
                        .Where(a =>
                            a.ShiftAssignmentId ==
                                request.ShiftAssignmentId &&
                            a.CheckInAt >= searchStartUtc &&
                            a.CheckInAt < searchEndUtc)
                        .Select(a => a.CheckInAt)
                        .ToListAsync();

                // Prevent duplicate check-in for the same occurrence
                bool alreadyExists =
                    existingCheckIns.Any(checkIn =>
                        ResolveShiftStart(
                            AttendanceTimingService.ToLocal(checkIn),
                            data.Assignment,
                            data.Shift) == shiftStart);

                if (alreadyExists)
                {
                    return Conflict(new
                    {
                        message =
                            "Attendance already recorded for this shift today.",
                        errorCode = "DUPLICATE_CHECKIN"
                    });
                }

                // Calculate Early, On Time or Late
                string status =
                    AttendanceTimingService.GetAttendanceStatus(
                        localNow,
                        shiftStart,
                        rules.GracePeriodMinutes);

                // Create attendance record
                var attendance = new Attendance
                {
                    ShiftAssignmentId =
                        data.Assignment.AssignmentId,
                    CheckInAt = now,
                    CheckOutAt = null,
                    CheckInLatitude = (decimal)latitude,
                    CheckInLongitude = (decimal)longitude,
                    GpsAccuracyM = (decimal)accuracy,
                    Status = status,
                    VerificationStatus = "Pending"
                };

                // Save attendance first to get its ID
                _db.Attendances.Add(attendance);

                await _db.SaveChangesAsync();

                // Use centralized attendance points rules
                var points =
                    AttendancePointsService.GetAttendancePoints(
                        attendance.Status);

                bool hasGreenPoints =
                    points.GreenPoints > 0;

                var pointTransaction = new PointTransaction
                {
                    EmployeeId = data.Assignment.EmployeeId,

                    Points = hasGreenPoints
                        ? points.GreenPoints
                        : points.RedPoints,

                    PointColor = hasGreenPoints
                        ? AttendancePointsService.Green
                        : AttendancePointsService.Red,

                    TransactionType = "Attendance",

                    Reason =
                        $"Check-in #{attendance.AttendanceId}: {attendance.Status}",

                    CreatedAt = now
                };

                _db.PointTransactions.Add(pointTransaction);

                await _db.SaveChangesAsync();

                // Commit attendance and points together
                await transaction.CommitAsync();

                return Ok(new
                {
                    message =
                        "Check-in recorded successfully in database.",
                    distanceMeters = Math.Round(distance, 2),
                    attendance
                });
            }
            catch (Exception ex) when (IsDeadlock(ex))
            {
                return StatusCode(503, new
                {
                    message = "Database is busy. Please retry.",
                    errorCode = "DATABASE_BUSY"
                });
            }
        }

        // POST: api/Attendance/check-out
        [HttpPost("check-out")]
        public async Task<IActionResult> CheckOut(
            [FromBody] CheckOutRequest request)
        {
            if (!_env.IsDevelopment())
                return NotFound();

            var employeeId = await GetCurrentEmployeeIdAsync();

            if (!employeeId.HasValue)
                return Forbid();

            try
            {
                await using var transaction =
                    await _db.Database.BeginTransactionAsync(
                        IsolationLevel.Serializable);

                var attendance =
                    await MyAttendance(employeeId.Value)
                    .Where(a =>
                        a.ShiftAssignmentId ==
                        request.ShiftAssignmentId)
                    .OrderByDescending(a => a.CheckInAt)
                    .ThenByDescending(a => a.AttendanceId)
                    .FirstOrDefaultAsync();

                if (attendance == null)
                {
                    return NotFound(new
                    {
                        message = "No check-in record found.",
                        errorCode = "CHECKOUT_WITHOUT_CHECKIN"
                    });
                }

                if (attendance.CheckOutAt.HasValue)
                {
                    return Conflict(new
                    {
                        message = "Check-out already recorded.",
                        errorCode = "DUPLICATE_CHECKOUT"
                    });
                }

                var assignment =
                    await _db.ShiftAssignments
                        .AsNoTracking()
                        .Include(a => a.Shift)
                        .FirstOrDefaultAsync(a =>
                            a.AssignmentId ==
                            request.ShiftAssignmentId);

                if (assignment == null)
                {
                    return NotFound(new
                    {
                        message = "Shift not found.",
                        errorCode = "NO_SHIFT"
                    });
                }

                var shift = assignment.Shift;

                var now = DateTime.UtcNow;

                if (now <= attendance.CheckInAt)
                {
                    return BadRequest(new
                    {
                        message =
                            "Check-out must be after check-in.",
                        errorCode = "INVALID_CHECKOUT_TIME"
                    });
                }

                var localCheckIn =
                    AttendanceTimingService.ToLocal(
                        attendance.CheckInAt);

                var shiftStart = ResolveShiftStart(
                    localCheckIn,
                    assignment,
                    shift);

                if (!shiftStart.HasValue)
                {
                    return Conflict(new
                    {
                        message =
                            "Attendance requires a correction request.",
                        errorCode = "CORRECTION_REQUIRED"
                    });
                }

                var localNow =
                    AttendanceTimingService.ToLocal(now);

                // Prevent closing old attendance records
                if (localNow >= shiftStart.Value.AddDays(1))
                {
                    return Conflict(new
                    {
                        message =
                            "Old attendance requires a correction request.",
                        errorCode = "CORRECTION_REQUIRED"
                    });
                }

                attendance.CheckOutAt = now;

                // Refund a missing checkout penalty if one exists.
                // Attach the assignment for points recalculation.
                attendance.ShiftAssignment = assignment;

                await _pointsService
                    .RecalculateAttendancePointsAsync(attendance);

                await _db.SaveChangesAsync();

                await transaction.CommitAsync();

                // Avoid adding navigation data to the response
                attendance.ShiftAssignment = null!;

                return Ok(new
                {
                    message =
                        "Check-out recorded successfully in database.",
                    attendance = MarkUtc(attendance)
                });
            }
            catch (Exception ex) when (IsDeadlock(ex))
            {
                return StatusCode(503, new
                {
                    message = "Database is busy. Please retry.",
                    errorCode = "DATABASE_BUSY"
                });
            }
        }

        // GET: api/Attendance/history
        [HttpGet("history")]
        public async Task<IActionResult> GetAttendanceHistory()
        {
            if (!_env.IsDevelopment())
                return NotFound();

            var employeeId = await GetCurrentEmployeeIdAsync();

            if (!employeeId.HasValue)
                return Forbid();

            var records =
                await MyAttendance(employeeId.Value)
                .AsNoTracking()
                .OrderByDescending(a => a.CheckInAt)
                .ToListAsync();

            records.ForEach(a => MarkUtc(a));

            return Ok(records);
        }

        // GET: api/Attendance/missing-checkouts
        [HttpGet("missing-checkouts")]
        public async Task<IActionResult> GetMissingCheckouts()
        {
            if (!_env.IsDevelopment())
                return NotFound();

            var employeeId = await GetCurrentEmployeeIdAsync();

            if (!employeeId.HasValue)
                return Forbid();

            var localNow =
                AttendanceTimingService.ToLocal(
                    DateTime.UtcNow);

            var records = await (
                from attendance in MyAttendance(employeeId.Value)
                join assignment in _db.ShiftAssignments
                    on attendance.ShiftAssignmentId
                    equals assignment.AssignmentId
                join shift in _db.Shifts
                    on assignment.ShiftId equals shift.ShiftId
                where attendance.CheckOutAt == null
                select new
                {
                    Attendance = attendance,
                    Assignment = assignment,
                    Shift = shift
                })
                .AsNoTracking()
                .ToListAsync();

            var missingRecords =
                new List<Attendance>();

            foreach (var item in records)
            {
                var localCheckIn =
                    AttendanceTimingService.ToLocal(
                        item.Attendance.CheckInAt);

                var shiftStart = ResolveShiftStart(
                    localCheckIn,
                    item.Assignment,
                    item.Shift);

                if (!shiftStart.HasValue)
                    continue;

                var shiftEnd =
                    AttendanceTimingService.GetShiftEnd(
                        shiftStart.Value,
                        item.Shift.StartTime,
                        item.Shift.EndTime);

                if (localNow > shiftEnd)
                {
                    missingRecords.Add(
                        MarkUtc(item.Attendance));
                }
            }

            return Ok(missingRecords
                .OrderByDescending(a => a.CheckInAt)
                .ToList());
        }

        // GET: api/Attendance/{shiftAssignmentId}
        [HttpGet("{shiftAssignmentId:int}")]
        public async Task<IActionResult> GetAttendance(
            int shiftAssignmentId)
        {
            if (!_env.IsDevelopment())
                return NotFound();

            var employeeId = await GetCurrentEmployeeIdAsync();

            if (!employeeId.HasValue)
                return Forbid();

            if (shiftAssignmentId <= 0)
            {
                return BadRequest(new
                {
                    message = "Invalid shift assignment ID."
                });
            }

            var attendance =
                await MyAttendance(employeeId.Value)
                .Where(a =>
                    a.ShiftAssignmentId == shiftAssignmentId)
                .OrderByDescending(a => a.CheckInAt)
                .ThenByDescending(a => a.AttendanceId)
                .FirstOrDefaultAsync();

            if (attendance == null)
            {
                return NotFound(new
                {
                    message = "Attendance record not found."
                });
            }

            return Ok(MarkUtc(attendance));
        }
    }
}