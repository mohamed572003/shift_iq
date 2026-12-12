using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShiftIQ.API.Data;
using ShiftIQ.API.DTOs.Rewards;
using ShiftIQ.API.Models;

namespace ShiftIQ.API.Controllers
{
    [ApiController]
    [Route("api/employee-rewards")]
    public class EmployeeRewardsController : ControllerBase
    {
        private readonly AppDbContext _context;

        public EmployeeRewardsController(AppDbContext context)
        {
            _context = context;
        }

        // GET: api/employee-rewards/balance?employeeId=1
        [HttpGet("balance")]
        public async Task<IActionResult> GetPointsBalance(
            [FromQuery] int employeeId)
        {
            if (employeeId <= 0)
                return BadRequest("Invalid employee ID.");

            var employeeExists = await _context.Employees
                .AnyAsync(e => e.EmployeeId == employeeId);

            if (!employeeExists)
                return NotFound("Employee not found.");

            var transactions = _context.PointTransactions
                .Where(pt => pt.EmployeeId == employeeId);

            var totalPoints = await transactions
                .Where(pt => pt.Points > 0)
                .SumAsync(pt => (int?)pt.Points) ?? 0;

            var spentPoints = await transactions
                .Where(pt => pt.Points < 0)
                .SumAsync(pt => (int?)pt.Points) ?? 0;

            var availablePoints = totalPoints + spentPoints;

            return Ok(new
            {
                employeeId,
                totalPoints,
                spentPoints = Math.Abs(spentPoints),
                availablePoints
            });
        }

        // POST: api/employee-rewards/request

        [HttpPost("request")]
        public async Task<IActionResult> CreateRewardRequest(
            [FromBody] CreateRewardRequestDto dto)
        {
            if (dto.EmployeeId <= 0 || dto.RewardId <= 0)
                return BadRequest("Invalid employee ID or reward ID.");

            var employee = await _context.Employees
                .Include(e => e.User)
                .FirstOrDefaultAsync(e => e.EmployeeId == dto.EmployeeId);

            if (employee == null)
                return NotFound("Employee not found.");

            var reward = await _context.Rewards
                .FirstOrDefaultAsync(r => r.RewardId == dto.RewardId);

            if (reward == null)
                return NotFound("Reward not found.");

            if (!reward.IsActive)
                return BadRequest("This reward is not available.");

            if (employee.User == null)
                return BadRequest("Employee is not linked to a user.");

            if (employee.User.CompanyId != reward.CompanyId)
                return BadRequest("This reward does not belong to your company.");

            var transactions = _context.PointTransactions
                .Where(pt => pt.EmployeeId == dto.EmployeeId);

            var earnedPoints = await transactions
                .Where(pt => pt.Points > 0)
                .SumAsync(pt => (int?)pt.Points) ?? 0;

            var spentPoints = await transactions
                .Where(pt => pt.Points < 0)
                .SumAsync(pt => (int?)pt.Points) ?? 0;

            var availablePoints = earnedPoints + spentPoints;

            if (availablePoints < reward.PointsRequired)
                return BadRequest("Insufficient points balance.");

            var request = new RewardRequest
            {
                EmployeeId = dto.EmployeeId,
                RewardId = dto.RewardId,
                Status = "Pending",
                RequestedAt = DateTime.UtcNow
            };

            _context.RewardRequests.Add(request);

            // Get HR users in the same company
            var hrUserIds = await _context.Users
                .Where(u =>
                    u.CompanyId == employee.User.CompanyId &&
                    u.RoleId == 2)
                .Select(u => u.UserId)
                .ToListAsync();

            // Create notifications for HR
            var notifications = hrUserIds.Select(userId => new Notification
            {
                UserId = userId,
                Title = "New Reward Request",
                Message = $"{employee.User.FullName} submitted a reward request.",
                Type = "RewardRequest",
                IsRead = false,
                CreatedAt = DateTime.UtcNow
            }).ToList();

            _context.Notifications.AddRange(notifications);

            await _context.SaveChangesAsync();

            return CreatedAtAction(
                nameof(GetPointsBalance),
                new { employeeId = dto.EmployeeId },
                new
                {
                    message = "Reward request submitted successfully.",
                    requestId = request.RewardRequestId,
                    employeeId = request.EmployeeId,
                    rewardId = request.RewardId,
                    status = request.Status,
                    requestedAt = request.RequestedAt,
                    notificationsSent = notifications.Count
                });
        }


    }
}
