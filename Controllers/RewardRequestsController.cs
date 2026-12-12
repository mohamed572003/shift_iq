using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShiftIQ.API.Data;
using ShiftIQ.API.Models;
using System.Data;

namespace ShiftIQ.API.Controllers
{
    [ApiController]
    [Route("api/reward-requests")]
    public class RewardRequestsController : ControllerBase
    {
        private readonly AppDbContext _context;

        public RewardRequestsController(AppDbContext context)
        {
            _context = context;
        }

        // GET: api/reward-requests?companyId=1
        [HttpGet]
        public async Task<IActionResult> GetRewardRequests(
            [FromQuery] int companyId)
        {
            if (companyId <= 0)
                return BadRequest("Invalid company ID.");

            var companyExists = await _context.Companies
                .AnyAsync(c => c.CompanyId == companyId);

            if (!companyExists)
                return NotFound("Company not found.");

            var requests = await _context.RewardRequests
                .Where(r => r.Employee.User.CompanyId == companyId)
                .Include(r => r.Employee)
                    .ThenInclude(e => e.User)
                .Include(r => r.Reward)
                .OrderByDescending(r => r.RequestedAt)
                .Select(r => new
                {
                    requestId = r.RewardRequestId,
                    employeeId = r.EmployeeId,
                    employeeName = r.Employee.User.FullName,
                    rewardId = r.RewardId,
                    rewardName = r.Reward.Name,
                    pointsRequired = r.Reward.PointsRequired,
                    status = r.Status,
                    requestedAt = r.RequestedAt
                })
                .ToListAsync();

            return Ok(requests);
        }

        // POST: api/reward-requests/1/approve

        [HttpPost("{id}/approve")]
        public async Task<IActionResult> ApproveRewardRequest(int id)
        {
            await using var transaction = await _context.Database
                .BeginTransactionAsync(IsolationLevel.Serializable);

            var request = await _context.RewardRequests
                .Include(r => r.Reward)
                .Include(r => r.Employee)
                    .ThenInclude(e => e.User)
                .FirstOrDefaultAsync(r => r.RewardRequestId == id);

            if (request == null)
                return NotFound("Reward request not found.");

            if (request.Status != "Pending")
                return BadRequest("This request has already been reviewed.");

            if (request.Employee?.User == null)
                return BadRequest("Employee user information is missing.");

            int pointsRequired = request.Reward.PointsRequired;

            // Calculate the employee's current points balance
            int currentBalance = await _context.PointTransactions
                .Where(p => p.EmployeeId == request.EmployeeId)
                .SumAsync(p => (int?)p.Points) ?? 0;

            if (currentBalance < pointsRequired)
                return BadRequest("Insufficient points balance.");

            // Deduct the reward points
            var pointTransaction = new PointTransaction
            {
                EmployeeId = request.EmployeeId,
                Points = -pointsRequired,
                TransactionType = "Redeemed",
                Reason = $"Reward redemption: {request.Reward.Name}",
                CreatedAt = DateTime.UtcNow
            };

            // Update request status
            request.Status = "Approved";

            _context.PointTransactions.Add(pointTransaction);

            // Create notification for the employee
            var notification = new Notification
            {
                UserId = request.Employee.User.UserId,
                Title = "Reward Request Approved",
                Message = $"Your request for {request.Reward.Name} has been approved.",
                Type = "RewardRequest",
                IsRead = false,
                CreatedAt = DateTime.UtcNow
            };

            _context.Notifications.Add(notification);

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return Ok(new
            {
                message = "Reward request approved successfully.",
                requestId = request.RewardRequestId,
                status = request.Status,
                pointsDeducted = pointsRequired,
                remainingPoints = currentBalance - pointsRequired,
                notificationSent = true
            });
        }



        // POST: api/reward-requests/1/reject

        [HttpPost("{id}/reject")]
        public async Task<IActionResult> RejectRewardRequest(int id)
        {
            var request = await _context.RewardRequests
                .Include(r => r.Employee)
                    .ThenInclude(e => e.User)
                .Include(r => r.Reward)
                .FirstOrDefaultAsync(r => r.RewardRequestId == id);

            if (request == null)
                return NotFound("Reward request not found.");

            if (request.Status != "Pending")
                return BadRequest("This request has already been reviewed.");

            if (request.Employee?.User == null)
                return BadRequest("Employee user information is missing.");

            request.Status = "Rejected";

            // Create notification for the employee
            var notification = new Notification
            {
                UserId = request.Employee.User.UserId,
                Title = "Reward Request Rejected",
                Message = $"Your request for {request.Reward.Name} has been rejected.",
                Type = "RewardRequest",
                IsRead = false,
                CreatedAt = DateTime.UtcNow
            };

            _context.Notifications.Add(notification);

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "Reward request rejected successfully.",
                requestId = request.RewardRequestId,
                status = request.Status,
                notificationSent = true
            });
        }


    }
}
