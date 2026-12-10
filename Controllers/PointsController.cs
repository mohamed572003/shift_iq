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
    [Route("api/points")]
    public class PointsController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly AttendanceStreakService _streakService;

        public PointsController(
            AppDbContext db,
            AttendanceStreakService streakService)
        {
            _db = db;
            _streakService = streakService;
        }

        // Get the currently authenticated employee

        private async Task<int?> GetCurrentEmployeeIdAsync()
        {
            var userIdClaim =
                User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                ?? User.FindFirst("sub")?.Value;

            var companyIdClaim =
                User.FindFirst("companyId")?.Value;

            if (!int.TryParse(userIdClaim, out int userId) ||
                !int.TryParse(companyIdClaim, out int companyId))
            {
                return null;
            }

            return await _db.Employees
                .AsNoTracking()
                .Where(e =>
                    e.UserId == userId &&
                    e.Status == "Active" &&
                    e.Department.Branch.IsActive &&
                    e.Department.Branch.CompanyId == companyId)
                .Select(e => (int?)e.EmployeeId)
                .SingleOrDefaultAsync();
        }

        // 1. Points Transactions API

        [HttpGet("transactions")]
        public async Task<IActionResult> GetTransactions(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            [FromQuery] string? type = null)
        {
            var employeeId =
                await GetCurrentEmployeeIdAsync();

            if (!employeeId.HasValue)
                return Forbid();

            if (page < 1 || pageSize < 1 ||
                pageSize > 100 ||
                (long)(page - 1) * pageSize > int.MaxValue)
            {
                return BadRequest(new
                {
                    code = "INVALID_PAGINATION",
                    message = "Invalid page or page size."
                });
            }

            var query = _db.PointTransactions
                .AsNoTracking()
                .Where(p =>
                    p.EmployeeId == employeeId.Value);

            if (!string.IsNullOrWhiteSpace(type))
            {
                string? color = type.Trim().ToLowerInvariant() switch
                {
                    "green" => "Green",
                    "red" => "Red",
                    "black" => "Black",
                    _ => null
                };

                if (color == null)
                {
                    return BadRequest(new
                    {
                        code = "INVALID_POINT_TYPE",
                        message = "Type must be green, red or black."
                    });
                }

                query = query.Where(p =>
                    p.PointColor == color);
            }

            int total = await query.CountAsync();

            var records = await query
                .OrderByDescending(p => p.CreatedAt)
                .ThenByDescending(p => p.TransactionId)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            var items = records.Select(p => new
            {
                id = p.TransactionId,

                date = DateTime.SpecifyKind(
                    p.CreatedAt, DateTimeKind.Utc),

                type = p.PointColor.ToLowerInvariant(),

                pointsDelta = p.Points,

                reason = p.Reason
            });

            return Ok(new
            {
                items,
                total
            });
        }

        // 2. Points Summary API

        [HttpGet("summary")]
        public async Task<IActionResult> GetSummary()
        {
            var employeeId =
                await GetCurrentEmployeeIdAsync();

            if (!employeeId.HasValue)
                return Forbid();

            if (!int.TryParse(
                User.FindFirst("companyId")?.Value,
                out int companyId))
            {
                return Forbid();
            }

            var query = _db.PointTransactions
                .AsNoTracking()
                .Where(p =>
                    p.EmployeeId == employeeId.Value);

            var totals = await query
                .GroupBy(p => p.PointColor)
                .Select(g => new
                {
                    Color = g.Key,
                    Balance = g.Sum(p => p.Points)
                })
                .ToDictionaryAsync(
                    x => x.Color,
                    x => x.Balance);

            var timeZone =
                TimeZoneInfo.FindSystemTimeZoneById(
                    "Egypt Standard Time");

            var localNow =
                TimeZoneInfo.ConvertTimeFromUtc(
                    DateTime.UtcNow,
                    timeZone);

            var monthStart = new DateTime(
                localNow.Year,
                localNow.Month,
                1);

            var monthStartUtc =
                TimeZoneInfo.ConvertTimeToUtc(
                    monthStart,
                    timeZone);

            var monthEndUtc =
                TimeZoneInfo.ConvertTimeToUtc(
                    monthStart.AddMonths(1),
                    timeZone);

            int earnedThisMonth = await query
                .Where(p =>
                    p.PointColor == "Green" &&
                    p.CreatedAt >= monthStartUtc &&
                    p.CreatedAt < monthEndUtc)
                .SumAsync(p => p.Points);

            var streak = await _streakService
                .CalculateStreakAsync(
                    employeeId.Value,
                    companyId);

            return Ok(new
            {
                balances = new
                {
                    green = totals.GetValueOrDefault("Green"),

                    red = totals.GetValueOrDefault("Red"),

                    black = totals.GetValueOrDefault("Black")
                },

                earnedThisMonth,

                streak = new
                {
                    current = streak.Current,
                    best = streak.Best
                }
            });
        }

        // 3. Points Streak API

        [HttpGet("streak")]
        public async Task<IActionResult> GetStreak()
        {
            var employeeId =
                await GetCurrentEmployeeIdAsync();

            if (!employeeId.HasValue)
                return Forbid();

            if (!int.TryParse(
                User.FindFirst("companyId")?.Value,
                out int companyId))
            {
                return Forbid();
            }

            var streak = await _streakService
                .CalculateStreakAsync(
                    employeeId.Value,
                    companyId);

            return Ok(new
            {
                current = streak.Current,

                best = streak.Best,

                bonusEvery =
                    AttendanceStreakService.BonusEvery,

                daysToNextBonus =
                    streak.DaysToNextBonus,

                recentDays = streak.RecentDays.Select(d => new
                {
                    date = d.Date,
                    kept = d.Kept,
                    status = d.Status
                })
            });
        }
    }
}