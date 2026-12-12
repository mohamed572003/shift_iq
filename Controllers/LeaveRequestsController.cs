
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShiftIQ.API.Data;
using ShiftIQ.API.DTOs.LeaveRequests;
using ShiftIQ.API.Models;

namespace ShiftIQ.API.Controllers
{
    [ApiController]
    [Route("api/leave-requests")]
    public class LeaveRequestsController : ControllerBase
    {
        private readonly AppDbContext _context;

        public LeaveRequestsController(AppDbContext context)
        {
            _context = context;
        }


        [HttpPost]
        public async Task<IActionResult> CreateLeaveRequest(CreateLeaveRequestDto request)
        {
            if (request.StartDate.Date > request.EndDate.Date)
                return BadRequest("Start date cannot be after end date.");

            if (string.IsNullOrWhiteSpace(request.Reason))
                return BadRequest("Reason is required.");

            // Get employee with their User information
            var employee = await _context.Employees
                .Include(e => e.User)
                .FirstOrDefaultAsync(e => e.EmployeeId == request.EmployeeId);

            if (employee == null)
                return NotFound("Employee not found.");

            if (employee.User == null)
                return BadRequest("Employee user information is missing.");

            // Create leave request
            var leaveRequest = new LeaveRequest
            {
                EmployeeId = request.EmployeeId,
                StartDate = request.StartDate,
                EndDate = request.EndDate,
                Reason = request.Reason,
                Status = "Pending",
                CreatedAt = DateTime.UtcNow
            };

            _context.LeaveRequests.Add(leaveRequest);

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
                Title = "New Leave Request",
                Message = $"{employee.User.FullName} submitted a new leave request.",
                Type = "LeaveRequest",
                IsRead = false,
                CreatedAt = DateTime.UtcNow
            }).ToList();

            _context.Notifications.AddRange(notifications);

            await _context.SaveChangesAsync();

            return StatusCode(201, new
            {
                message = "Leave request created successfully.",
                leaveRequestId = leaveRequest.LeaveRequestId,
                status = leaveRequest.Status,
                notificationsSent = notifications.Count
            });
        }


        [HttpGet("my")]
        public async Task<IActionResult> GetMyLeaveRequests(
            [FromQuery] int employeeId)
        {
            var requests = await _context.LeaveRequests
                .Where(l => l.EmployeeId == employeeId)
                .OrderByDescending(l => l.CreatedAt)
                .Select(l => new
                {
                    l.LeaveRequestId,
                    l.StartDate,
                    l.EndDate,
                    l.Reason,
                    l.Status,
                    l.CreatedAt,
                    l.ReviewedAt,
                    l.DecisionNote
                })
                .ToListAsync();

            return Ok(requests);
        }
        [HttpGet]
        public async Task<IActionResult> GetAllLeaveRequests()
        {
            var request = await _context.LeaveRequests
                .OrderByDescending (l => l.CreatedAt)
                .Select(l => new
                {
                    l.LeaveRequestId,
                    l.EmployeeId,
                    l.StartDate,
                    l.EndDate,
                    l.Reason,
                    l.Status,
                    l.CreatedAt,
                    l.ReviewedBy,
                    l.ReviewedAt,
                    l.DecisionNote
                })
                .ToListAsync ();
            return Ok(request);
        }


        [HttpPut("{id}/approve")]
        public async Task<IActionResult> ApproveLeaveRequest(
            int id,
            ReviewLeaveRequestDto request)
        {
            var leaveRequest = await _context.LeaveRequests
                .Include(l => l.Employee)
                .ThenInclude(e => e.User)
                .FirstOrDefaultAsync(l => l.LeaveRequestId == id);

            if (leaveRequest == null)
            {
                return NotFound("Leave request not found.");
            }

            if (leaveRequest.Status != "Pending")
            {
                return BadRequest("This leave request has already been reviewed.");
            }

            if (leaveRequest.Employee?.User == null)
            {
                return BadRequest("Employee user information is missing.");
            }

            leaveRequest.Status = "Approved";
            leaveRequest.ReviewedBy = request.ReviewedBy;
            leaveRequest.ReviewedAt = DateTime.UtcNow;
            leaveRequest.DecisionNote = request.DecisionNote;

            // Create notification for the employee
            var notification = new Notification
            {
                UserId = leaveRequest.Employee.User.UserId,
                Title = "Leave Request Approved",
                Message = "Your leave request has been approved.",
                Type = "LeaveRequest",
                IsRead = false,
                CreatedAt = DateTime.UtcNow
            };

            _context.Notifications.Add(notification);

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "Leave request approved successfully.",
                leaveRequestId = leaveRequest.LeaveRequestId,
                status = leaveRequest.Status,
                notificationSent = true
            });
        }




        [HttpPut("{id}/reject")]
        public async Task<IActionResult> RejectLeaveRequest(
            int id,
            ReviewLeaveRequestDto request)
        {
            var leaveRequest = await _context.LeaveRequests
                .Include(l => l.Employee)
                .ThenInclude(e => e.User)
                .FirstOrDefaultAsync(l => l.LeaveRequestId == id);

            if (leaveRequest == null)
            {
                return NotFound("Leave request not found.");
            }

            if (leaveRequest.Status != "Pending")
            {
                return BadRequest("This leave request has already been reviewed.");
            }

            if (leaveRequest.Employee?.User == null)
            {
                return BadRequest("Employee user information is missing.");
            }

            leaveRequest.Status = "Rejected";
            leaveRequest.ReviewedBy = request.ReviewedBy;
            leaveRequest.ReviewedAt = DateTime.UtcNow;
            leaveRequest.DecisionNote = request.DecisionNote;

            // Create notification for the employee
            var notification = new Notification
            {
                UserId = leaveRequest.Employee.User.UserId,
                Title = "Leave Request Rejected",
                Message = "Your leave request has been rejected.",
                Type = "LeaveRequest",
                IsRead = false,
                CreatedAt = DateTime.UtcNow
            };

            _context.Notifications.Add(notification);

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "Leave request rejected successfully.",
                leaveRequestId = leaveRequest.LeaveRequestId,
                status = leaveRequest.Status,
                notificationSent = true
            });
        }


    }
}

