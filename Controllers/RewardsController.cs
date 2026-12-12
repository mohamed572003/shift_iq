
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShiftIQ.API.Data;
using ShiftIQ.API.DTOs.Rewards;
using ShiftIQ.API.Models;

namespace ShiftIQ.API.Controllers
{
    [ApiController]
    [Route("api/rewards")]
    public class RewardsController : ControllerBase
    {
        private readonly AppDbContext _context;

        public RewardsController(AppDbContext context)
        {
            _context = context;
        }

        // GET: api/rewards?companyId=1
        [HttpGet]
        public async Task<IActionResult> GetRewards(
            [FromQuery] int companyId)
        {
            var rewards = await _context.Rewards
                .Where(r => r.CompanyId == companyId && r.IsActive)
                .OrderBy(r => r.PointsRequired)
                .Select(r => new
                {
                    r.RewardId,
                    r.Name,
                    r.Description,
                    r.PointsRequired,
                    r.IsActive,
                    r.CreatedAt
                })
                .ToListAsync();

            return Ok(rewards);
        }

        // GET: api/rewards/
        [HttpGet("{id}")]
        public async Task<IActionResult> GetReward(int id)
        {
            var reward = await _context.Rewards
                .Where(r => r.RewardId == id)
                .Select(r => new
                {
                    r.RewardId,
                    r.CompanyId,
                    r.Name,
                    r.Description,
                    r.PointsRequired,
                    r.IsActive,
                    r.CreatedAt
                })
                .FirstOrDefaultAsync();

            if (reward == null)
                return NotFound("Reward not found.");

            return Ok(reward);
        }

        // POST: api/rewards
        [HttpPost]
        public async Task<IActionResult> CreateReward(
            CreateRewardDto request)
        {
            if (string.IsNullOrWhiteSpace(request.Name) ||
                string.IsNullOrWhiteSpace(request.Description))
            {
                return BadRequest("Name and description are required.");
            }

            if (request.PointsRequired <= 0)
                return BadRequest("Points required must be greater than zero.");

            var companyExists = await _context.Companies
                .AnyAsync(c => c.CompanyId == request.CompanyId);

            if (!companyExists)
                return NotFound("Company not found.");

            var reward = new Reward
            {
                CompanyId = request.CompanyId,
                Name = request.Name.Trim(),
                Description = request.Description.Trim(),
                PointsRequired = request.PointsRequired,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };

            _context.Rewards.Add(reward);
            await _context.SaveChangesAsync();

            return StatusCode(201, new
            {
                message = "Reward created successfully.",
                rewardId = reward.RewardId
            });
        }

        // PUT: api/rewards/
        [HttpPut("{id}")]
        public async Task<IActionResult> UpdateReward(
            int id,
            UpdateRewardDto request)
        {
            var reward = await _context.Rewards
                .FirstOrDefaultAsync(r => r.RewardId == id);

            if (reward == null)
                return NotFound("Reward not found.");

            if (string.IsNullOrWhiteSpace(request.Name) ||
                string.IsNullOrWhiteSpace(request.Description))
            {
                return BadRequest("Name and description are required.");
            }

            if (request.PointsRequired <= 0)
                return BadRequest("Points required must be greater than zero.");

            reward.Name = request.Name.Trim();
            reward.Description = request.Description.Trim();
            reward.PointsRequired = request.PointsRequired;
            reward.IsActive = request.IsActive;

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "Reward updated successfully.",
                rewardId = reward.RewardId
            });
        }

        // DELETE: api/rewards/
        [HttpDelete("{id}")]
        public async Task<IActionResult> DeactivateReward(int id)
        {
            var reward = await _context.Rewards
                .FirstOrDefaultAsync(r => r.RewardId == id);

            if (reward == null)
                return NotFound("Reward not found.");

            reward.IsActive = false;

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "Reward deactivated successfully."
            });
        }
        // PUT: api/rewards/reactivate
        [HttpPut("{id}/reactivate")]
        public async Task<IActionResult> ReactivateReward(int id)
        {
            var reward = await _context.Rewards
                .FirstOrDefaultAsync(r => r.RewardId == id);

            if (reward == null)
                return NotFound("Reward not found.");

            if (reward.IsActive)
                return BadRequest("Reward is already active.");

            reward.IsActive = true;

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "Reward reactivated successfully.",
                rewardId = reward.RewardId
            });
        }
    }
}
