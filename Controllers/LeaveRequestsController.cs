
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
        public async Task<IActionResult> CreateLeaveRequest(
            CreateLeaveRequestDto request)
        {
            if (request.StartDate.Date > request.EndDate.Date)
            {
                return BadRequest("Start date cannot be after end date.");
            }

            if (string.IsNullOrWhiteSpace(request.Reason))
            {
                return BadRequest("Reason is required.");
            }

            var employeeExists = await _context.Employees
                .AnyAsync(e => e.EmployeeId == request.EmployeeId);

            if (!employeeExists)
            {
                return NotFound("Employee not found.");
            }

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

            await _context.SaveChangesAsync();

            return StatusCode(201, new
            {
                message = "Leave request created successfully.",
                leaveRequestId = leaveRequest.LeaveRequestId,
                status = leaveRequest.Status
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
        public async Task <IActionResult> ApproveLeaveRequest(
            int id,
            ReviewLeaveRequestDto request)
        {
            var leaveRequest = await _context.LeaveRequests
                .FirstOrDefaultAsync(l => l.LeaveRequestId == id);
            if( leaveRequest == null )
            {
                return NotFound("Leave request not found.");
            }
            if (leaveRequest.Status != "Pending")
            {
                return BadRequest("This leave request has already been reviewed.");
            }
            leaveRequest.Status = "Approved";
            leaveRequest.ReviewedBy = request.ReviewedBy;
            leaveRequest.ReviewedAt = DateTime.UtcNow;
            leaveRequest.DecisionNote = request.DecisionNote;

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "Leave request approved successfully.",
                leaveRequestId = leaveRequest.LeaveRequestId,
                status = leaveRequest.Status
            });
        }


        [HttpPut("{id}/reject")]
        public async Task<IActionResult> RejectLeaveRequest(
            int id,
            ReviewLeaveRequestDto request)
        {
            var leaveRequest = await _context.LeaveRequests
                .FirstOrDefaultAsync(l => l.LeaveRequestId == id);

            if (leaveRequest == null)
            {
                return NotFound("Leave request not found.");
            }

            if (leaveRequest.Status != "Pending")
            {
                return BadRequest("This leave request has already been reviewed.");
            }

            leaveRequest.Status = "Rejected";
            leaveRequest.ReviewedBy = request.ReviewedBy;
            leaveRequest.ReviewedAt = DateTime.UtcNow;
            leaveRequest.DecisionNote = request.DecisionNote;

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "Leave request rejected successfully.",
                leaveRequestId = leaveRequest.LeaveRequestId,
                status = leaveRequest.Status
            });
        }

    }
}

