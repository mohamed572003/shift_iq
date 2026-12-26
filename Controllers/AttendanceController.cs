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
using System.Security.Cryptography;
using System.Text;

namespace shiftIQ.API.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/[controller]")]
    public class AttendanceController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly IWebHostEnvironment _env;
        private readonly IConfiguration _configuration;
        private readonly AttendancePointsService _pointsService;
        private readonly AttendanceRulesService _rulesService;

        private static readonly TimeZoneInfo WorkTimeZone =
            TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time");

        public AttendanceController(
            AppDbContext db,
            IWebHostEnvironment env,
            IConfiguration configuration,
            AttendancePointsService pointsService,
            AttendanceRulesService rulesService)
        {
            _db = db;
            _env = env;
            _configuration = configuration;
            _pointsService = pointsService;
            _rulesService = rulesService;
        }

        // Convert UTC to Egypt local time
        private static DateTime ToLocal(DateTime utc)
        {
            return TimeZoneInfo.ConvertTimeFromUtc(
                DateTime.SpecifyKind(utc, DateTimeKind.Utc),
                WorkTimeZone);
        }

        // Convert local time to UTC
        private static DateTime ToUtc(DateTime local)
        {
            return TimeZoneInfo.ConvertTimeToUtc(
                DateTime.SpecifyKind(local, DateTimeKind.Unspecified),
                WorkTimeZone);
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

        // Calculate shift start, including overnight shifts
        private static DateTime GetShiftStart(
            DateTime localTime, Shift shift)
        {
            var start = localTime.Date.Add(shift.StartTime);

            if (shift.StartTime > shift.EndTime &&
                localTime.TimeOfDay <= shift.EndTime)
            {
                start = start.AddDays(-1);
            }

            return start;
        }

        // Calculate shift end
        private static DateTime GetShiftEnd(
            DateTime shiftStart, Shift shift)
        {
            var end = shiftStart.Date.Add(shift.EndTime);

            if (shift.StartTime > shift.EndTime)
            {
                end = end.AddDays(1);
            }

            return end;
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

            var now = DateTime.UtcNow;
            var localNow = ToLocal(now);

            if (!request.Latitude.HasValue ||
                !request.Longitude.HasValue ||
                !request.AccuracyMeters.HasValue)
            {
                return BadRequest(new
                {
                    message = "GPS location and accuracy are required."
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
                            "Employee or shift assignment not found."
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
                            "Employee, shift or branch is invalid."
                    });
                }

                if (_env.IsDevelopment())
                {
                    // The local integration fixture has no registered devices.
                    if (request.QrToken != "TEST-QR-001" ||
                        request.DeviceId != "TEST-DEVICE-001")
                        return Unauthorized(new { message = "Invalid QR or device." });
                }
                else
                {
                    // A branch without a configured verifier cannot accept check-ins.
                    var expected = _configuration[
                        $"Attendance:BranchQrHashes:{companyId}:{data.Branch.BranchId}"];
                    if (string.IsNullOrWhiteSpace(expected) ||
                        request.QrToken.Length > 256 ||
                        request.DeviceId.Length > 255)
                        return Forbid();

                    var actual = Convert.ToHexString(SHA256.HashData(
                        Encoding.UTF8.GetBytes(request.QrToken)));
                    if (!CryptographicOperations.FixedTimeEquals(
                        Encoding.ASCII.GetBytes(actual), Encoding.ASCII.GetBytes(expected)))
                        return Forbid();

                    var devices = await _db.TrustedDevices.AsNoTracking()
                        .Where(d => d.EmployeeId == employeeId.Value && d.IsTrusted &&
                                    d.DeviceIdentifier == request.DeviceId)
                        .Select(d => d.DeviceIdentifier)
                        .ToListAsync();
                    if (!devices.Contains(request.DeviceId, StringComparer.Ordinal))
                        return Forbid();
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

                if (request.AccuracyMeters.Value > maxGpsAccuracy)
                {
                    return BadRequest(new
                    {
                        message =
                            "GPS accuracy is too low. Please retry.",
                        errorCode = "LOW_ACCURACY",
                        accuracyMeters =
                            request.AccuracyMeters.Value,
                        maxAllowedAccuracyMeters =
                            maxGpsAccuracy
                    });
                }

                // Calculate shift period
                var shiftStart =
                    GetShiftStart(localNow, data.Shift);

                var shiftEnd =
                    GetShiftEnd(shiftStart, data.Shift);

                // Validate assignment dates
                if (shiftStart.Date <
                    data.Assignment.EffectiveFrom.Date ||
                    (data.Assignment.EffectiveTo.HasValue &&
                     shiftStart.Date >
                     data.Assignment.EffectiveTo.Value.Date))
                {
                    return BadRequest(new
                    {
                        message =
                            "Shift assignment is not effective."
                    });
                }

                // Validate shift time
                if (localNow < shiftStart ||
                    localNow > shiftEnd)
                {
                    return BadRequest(new
                    {
                        message =
                            "Check-in is outside the scheduled shift."
                    });
                }

                // Calculate distance from actual branch
                double distance = CalculateDistance(
                    request.Latitude.Value,
                    request.Longitude.Value,
                    (double)data.Branch.Latitude,
                    (double)data.Branch.Longitude);

                // Use company geofence radius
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

                // Prevent duplicate check-in
                var startUtc = ToUtc(shiftStart);

                var nextStartUtc =
                    ToUtc(shiftStart.AddDays(1));

                bool alreadyExists =
                    await _db.Attendances.AnyAsync(a =>
                        a.ShiftAssignmentId ==
                            request.ShiftAssignmentId &&
                        a.CheckInAt >= startUtc &&
                        a.CheckInAt < nextStartUtc);

                if (alreadyExists)
                {
                    return Conflict(new
                    {
                        message =
                            "Attendance already recorded for this shift today."
                    });
                }

                // Calculate On Time or Late
                var allowedTime = shiftStart.AddMinutes(
                    rules.GracePeriodMinutes);

                string status;

                if (localNow > allowedTime)
                {
                    status = "Late";
                }
                else
                {
                    status = "On Time";
                }

                // Create attendance record
                var attendance = new Attendance
                {
                    ShiftAssignmentId =
                        data.Assignment.AssignmentId,
                    CheckInAt = now,
                    CheckOutAt = null,
                    CheckInLatitude =
                        (decimal)request.Latitude.Value,
                    CheckInLongitude =
                        (decimal)request.Longitude.Value,
                    GpsAccuracyM =
                        (decimal)request.AccuracyMeters.Value,
                    Status = status,
                    VerificationStatus = "Pending"
                };

                // Save attendance first to get its ID
                _db.Attendances.Add(attendance);

                await _db.SaveChangesAsync();

                // Record attendance points
                bool isOnTime =
                    attendance.Status == "On Time";

                var pointTransaction = new PointTransaction
                {
                    EmployeeId = data.Assignment.EmployeeId,
                    Points = isOnTime ? 10 : -5,
                    PointColor = isOnTime ? "Green" : "Red",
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
                    message = "Database is busy. Please retry."
                });
            }
        }

        // POST: api/Attendance/check-out
        [HttpPost("check-out")]
        public async Task<IActionResult> CheckOut(
            [FromBody] CheckOutRequest request)
        {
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
                        message = "No check-in record found."
                    });
                }

                if (attendance.CheckOutAt.HasValue)
                {
                    return Conflict(new
                    {
                        message = "Check-out already recorded."
                    });
                }

                var shift = await (
                    from assignment in _db.ShiftAssignments
                    join s in _db.Shifts
                        on assignment.ShiftId equals s.ShiftId
                    where assignment.AssignmentId ==
                          request.ShiftAssignmentId
                    select s)
                    .FirstOrDefaultAsync();

                if (shift == null)
                {
                    return NotFound(new
                    {
                        message = "Shift not found."
                    });
                }

                var now = DateTime.UtcNow;

                if (now <= attendance.CheckInAt)
                {
                    return BadRequest(new
                    {
                        message =
                            "Check-out must be after check-in."
                    });
                }

                var shiftStart = GetShiftStart(
                    ToLocal(attendance.CheckInAt), shift);

                // Prevent closing old attendance records
                if (ToLocal(now) >= shiftStart.AddDays(1))
                {
                    return Conflict(new
                    {
                        message =
                            "Old attendance requires a correction request."
                    });
                }

                attendance.CheckOutAt = now;

                await _db.SaveChangesAsync();

                await transaction.CommitAsync();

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
                    message = "Database is busy. Please retry."
                });
            }
        }

        // GET: api/Attendance/history
        [HttpGet("history")]
        public async Task<IActionResult> GetAttendanceHistory()
        {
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
            var employeeId = await GetCurrentEmployeeIdAsync();

            if (!employeeId.HasValue)
                return Forbid();

            var localNow = ToLocal(DateTime.UtcNow);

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
                    Shift = shift
                })
                .AsNoTracking()
                .ToListAsync();

            var missingRecords =
                new List<Attendance>();

            foreach (var item in records)
            {
                var localCheckIn =
                    ToLocal(item.Attendance.CheckInAt);

                var shiftStart =
                    GetShiftStart(localCheckIn, item.Shift);

                var shiftEnd =
                    GetShiftEnd(shiftStart, item.Shift);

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
