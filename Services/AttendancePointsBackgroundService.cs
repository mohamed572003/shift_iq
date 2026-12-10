using Microsoft.EntityFrameworkCore;
using ShiftIQ.API.Data;

namespace ShiftIQ.API.Services
{
    public class AttendancePointsBackgroundService
        : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<AttendancePointsBackgroundService> _logger;
        private readonly IConfiguration _configuration;

        public AttendancePointsBackgroundService(
            IServiceScopeFactory scopeFactory,
            ILogger<AttendancePointsBackgroundService> logger,
            IConfiguration configuration)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
            _configuration = configuration;
        }

        protected override async Task ExecuteAsync(
            CancellationToken stoppingToken)
        {
            var startDate = _configuration
                .GetValue<DateTimeOffset?>(
                    "AttendancePoints:StartDateUtc")
                ?.UtcDateTime;

            if (!startDate.HasValue)
            {
                _logger.LogWarning(
                    "Attendance points start date is not configured.");

                return;
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope =
                        _scopeFactory.CreateScope();

                    var db = scope.ServiceProvider
                        .GetRequiredService<AppDbContext>();

                    // 1. Process missing checkout points

                    var records = await db.Attendances
                        .AsNoTracking()
                        .Where(a =>
                            a.CheckOutAt == null &&
                            a.CheckInAt >= startDate.Value)
                        .Select(a => new
                        {
                            a.AttendanceId,
                            a.ShiftAssignment.EmployeeId
                        })
                        .ToListAsync(stoppingToken);

                    foreach (var record in records)
                    {
                        stoppingToken
                            .ThrowIfCancellationRequested();

                        try
                        {
                            using var recordScope =
                                _scopeFactory.CreateScope();

                            var pointsService =
                                recordScope.ServiceProvider
                                    .GetRequiredService<
                                        AttendancePointsService>();

                            bool deducted = await pointsService
                                .AddMissingCheckoutPointsAsync(
                                    record.EmployeeId,
                                    record.AttendanceId);

                            if (deducted)
                            {
                                _logger.LogInformation(
                                    "Missing checkout points deducted for attendance {AttendanceId}",
                                    record.AttendanceId);
                            }
                        }
                        catch (OperationCanceledException)
                            when (stoppingToken.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(
                                ex,
                                "Error processing missing checkout for attendance {AttendanceId}",
                                record.AttendanceId);
                        }
                    }

                    // Get active employees

                    var employees = await db.Employees
                        .AsNoTracking()
                        .Where(e =>
                            e.Status == "Active" &&
                            e.Department.Branch.IsActive &&
                            e.Department.Branch.Company.Status
                                == "Active")
                        .Select(e => new
                        {
                            e.EmployeeId,
                            e.Department.Branch.CompanyId
                        })
                        .ToListAsync(stoppingToken);

                    foreach (var employee in employees)
                    {
                        stoppingToken
                            .ThrowIfCancellationRequested();

                        // 2. Process streak bonuses

                        try
                        {
                            using var streakScope =
                                _scopeFactory.CreateScope();

                            var streakService =
                                streakScope.ServiceProvider
                                    .GetRequiredService<
                                        AttendanceStreakService>();

                            int changes = await streakService
                                .SynchronizeStreakBonusesAsync(
                                    employee.EmployeeId,
                                    employee.CompanyId,
                                    startDate.Value);

                            if (changes > 0)
                            {
                                _logger.LogInformation(
                                    "Streak bonuses synchronized for employee {EmployeeId}. Changes: {Changes}",
                                    employee.EmployeeId,
                                    changes);
                            }
                        }
                        catch (OperationCanceledException)
                            when (stoppingToken.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(
                                ex,
                                "Error processing streak bonuses for employee {EmployeeId}",
                                employee.EmployeeId);
                        }

                        // 3. Process absence points

                        try
                        {
                            using var absenceScope =
                                _scopeFactory.CreateScope();

                            var absenceService =
                                absenceScope.ServiceProvider
                                    .GetRequiredService<
                                        AttendanceAbsenceService>();

                            int changes = await absenceService
                                .SynchronizeAbsencePointsAsync(
                                    employee.EmployeeId,
                                    employee.CompanyId,
                                    startDate.Value);

                            if (changes > 0)
                            {
                                _logger.LogInformation(
                                    "Absence points synchronized for employee {EmployeeId}. Changes: {Changes}",
                                    employee.EmployeeId,
                                    changes);
                            }
                        }
                        catch (OperationCanceledException)
                            when (stoppingToken.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(
                                ex,
                                "Error processing absence points for employee {EmployeeId}",
                                employee.EmployeeId);
                        }
                    }
                }
                catch (OperationCanceledException)
                    when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(
                        ex,
                        "Error processing attendance points.");
                }

                await Task.Delay(
                    TimeSpan.FromMinutes(1),
                    stoppingToken);
            }
        }
    }
}