
using Microsoft.AspNetCore.Mvc;
using ShiftIQ.API.DTOs.Shifts;
using ShiftIQ.API.Services;

namespace ShiftIQ.API.Controllers
{
    [ApiController]
    [Microsoft.AspNetCore.Authorization.Authorize(Roles = "CompanyAdmin,HR")]
    [Route("api/[controller]")]
    public class ShiftAssignmentsController : ControllerBase
    {
        private readonly ShiftAssignmentService _assignmentService;

        public ShiftAssignmentsController(
            ShiftAssignmentService assignmentService)
        {
            _assignmentService = assignmentService;
        }

        // POST: api/ShiftAssignments?companyId=1
        [HttpPost]
        public async Task<IActionResult> CreateAssignment(
            [FromQuery] int companyId,
            [FromBody] CreateShiftAssignmentDto dto)
        {
            try
            {
                if (companyId <= 0)
                    return BadRequest("Invalid Company ID.");

                var assignment =
                    await _assignmentService.CreateAssignmentAsync(
                        dto, companyId);

                if (assignment == null)
                    return NotFound(
                        "Employee or active shift not found in this company.");

                return CreatedAtAction(
                    nameof(GetAllAssignments),
                    new { companyId },
                    assignment);
            }
            catch (ArgumentException ex)
            {
                return BadRequest(ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(ex.Message);
            }
        }

        // GET: api/ShiftAssignments?companyId=1
        [HttpGet]
        public async Task<IActionResult> GetAllAssignments(
            [FromQuery] int companyId)
        {
            if (companyId <= 0)
                return BadRequest("Invalid Company ID.");

            var assignments =
                await _assignmentService.GetAllAssignmentsAsync(companyId);

            return Ok(assignments);
        }

        // GET: api/ShiftAssignments/employee/5?companyId=1
        [HttpGet("employee/{employeeId:int}")]
        public async Task<IActionResult> GetEmployeeAssignments(
            int employeeId,
            [FromQuery] int companyId)
        {
            if (companyId <= 0)
                return BadRequest("Invalid Company ID.");

            var assignments =
                await _assignmentService.GetEmployeeAssignmentsAsync(
                    employeeId, companyId);

            return Ok(assignments);
        }

        // PUT: api/ShiftAssignments/5/end?companyId=1
        [HttpPut("{assignmentId:int}/end")]
        public async Task<IActionResult> EndAssignment(
            int assignmentId,
            [FromQuery] int companyId,
            [FromBody] UpdateShiftAssignmentDto dto)
        {
            try
            {
                if (companyId <= 0)
                    return BadRequest("Invalid Company ID.");

                if (!dto.EffectiveTo.HasValue)
                    return BadRequest("EffectiveTo is required.");

                var result =
                    await _assignmentService.EndAssignmentAsync(
                        assignmentId,
                        companyId,
                        dto.EffectiveTo.Value);

                if (!result)
                    return NotFound("Assignment not found.");

                return Ok("Assignment ended successfully.");
            }
            catch (ArgumentException ex)
            {
                return BadRequest(ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(ex.Message);
            }
        }
    }
}
