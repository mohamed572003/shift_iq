
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShiftIQ.API.Data;

namespace ShiftIQ.API.Controllers
{
    [ApiController]
    [Route("api/notifications")]
    public class NotificationsController : ControllerBase
    {
        private readonly AppDbContext _context;

        public NotificationsController(AppDbContext context)
        {
            _context = context;
        }

        // GET: api/notifications?userId=1
        [HttpGet]
        public async Task<IActionResult> GetNotifications(
            [FromQuery] int userId)
        {
            if (userId <= 0)
                return BadRequest("Invalid user ID.");

            var userExists = await _context.Users
                .AnyAsync(u => u.UserId == userId);

            if (!userExists)
                return NotFound("User not found.");

            var notifications = await _context.Notifications
                .Where(n => n.UserId == userId)
                .OrderByDescending(n => n.CreatedAt)
                .Select(n => new
                {
                    n.NotificationId,
                    n.Title,
                    n.Message,
                    n.Type,
                    n.IsRead,
                    n.CreatedAt
                })
                .ToListAsync();

            return Ok(notifications);
        }

        // GET: api/notifications/unread-count?userId=1
        [HttpGet("unread-count")]
        public async Task<IActionResult> GetUnreadCount(
            [FromQuery] int userId)
        {
            if (userId <= 0)
                return BadRequest("Invalid user ID.");

            var userExists = await _context.Users
                .AnyAsync(u => u.UserId == userId);

            if (!userExists)
                return NotFound("User not found.");

            var count = await _context.Notifications
                .CountAsync(n => n.UserId == userId && !n.IsRead);

            return Ok(new
            {
                userId,
                unreadCount = count
            });
        }

        // PUT: api/notifications/1/read?userId=1
        [HttpPut("{id}/read")]
        public async Task<IActionResult> MarkAsRead(
            int id,
            [FromQuery] int userId)
        {
            if (id <= 0 || userId <= 0)
                return BadRequest("Invalid notification ID or user ID.");

            var notification = await _context.Notifications
                .FirstOrDefaultAsync(n =>
                    n.NotificationId == id &&
                    n.UserId == userId);

            if (notification == null)
                return NotFound("Notification not found.");

            if (notification.IsRead)
                return Ok("Notification is already read.");

            notification.IsRead = true;

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "Notification marked as read successfully.",
                notificationId = notification.NotificationId,
                isRead = notification.IsRead
            });
        }
    }
}
