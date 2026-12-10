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
    .GetValue<DateTimeOffset?>("AttendancePoints:StartDateUtc")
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
                    using var scope = _scopeFactory.CreateScope();

                    var db = scope.ServiceProvider
                        .GetRequiredService<AppDbContext>();

                    var pointsService = scope.ServiceProvider
                        .GetRequiredService<AttendancePointsService>();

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
                        stoppingToken.ThrowIfCancellationRequested();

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