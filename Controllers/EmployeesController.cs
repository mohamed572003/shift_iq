
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ShiftIQ.API.DTOs;
using ShiftIQ.API.Services;

namespace ShiftIQ.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize(Roles = "Admin,CompanyAdmin,HR")]
    public class EmployeesController : ControllerBase
    {
        private readonly EmployeeService _employeeService;

        public EmployeesController(EmployeeService employeeService)
        {
            _employeeService = employeeService;
        }

        private bool TryGetCompanyScope(out int? companyId)
        {
            companyId = null;

            if (User.IsInRole("Admin"))
                return true;

            if (int.TryParse(
                User.FindFirst("companyId")?.Value,
                out int id) && id > 0)
            {
                companyId = id;
                return true;
            }

            return false;
        }

        // GET: api/employees
        [HttpGet]
        public async Task<ActionResult<List<EmployeeResponseDto>>> GetAll()
        {
            if (!TryGetCompanyScope(out var companyId))
                return Forbid();

            return Ok(
                await _employeeService.GetAllAsync(companyId));
        }

        // GET: api/employees/1
        [HttpGet("{id}")]
        public async Task<ActionResult<EmployeeResponseDto>> GetById(int id)
        {
            if (!TryGetCompanyScope(out var companyId))
                return Forbid();

            var employee = await _employeeService
                .GetByIdAsync(id, companyId);

            if (employee == null)
                return NotFound("Employee not found.");

            return Ok(employee);
        }

        // POST: api/employees
        [HttpPost]
        public async Task<ActionResult<EmployeeResponseDto>> Create(
            [FromBody] CreateEmployeeDto dto)
        {
            if (!TryGetCompanyScope(out var companyId))
                return Forbid();

            if (dto.DepartmentId <= 0 || dto.UserId <= 0)
                return BadRequest(
                    "Valid DepartmentId and UserId are required.");

            if (string.IsNullOrWhiteSpace(dto.EmployeeNumber))
                return BadRequest("Employee number is required.");

            if (string.IsNullOrWhiteSpace(dto.JobTitle))
                return BadRequest("Job title is required.");

            if (dto.HiredOn == default)
                return BadRequest("Valid hiring date is required.");

            if (dto.Status != "Active" && dto.Status != "Inactive")
                return BadRequest("Invalid employee status.");

            dto.EmployeeNumber = dto.EmployeeNumber.Trim();
            dto.JobTitle = dto.JobTitle.Trim();

            try
            {
                var employee = await _employeeService
                    .CreateAsync(dto, companyId);

                return CreatedAtAction(
                    nameof(GetById),
                    new { id = employee.EmployeeId },
                    employee);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        // PUT: api/employees/1
        [HttpPut("{id}")]
        public async Task<IActionResult> Update(
            int id,
            [FromBody] UpdateEmployeeDto dto)
        {
            if (!TryGetCompanyScope(out var companyId))
                return Forbid();

            if (dto.DepartmentId <= 0)
                return BadRequest("Valid DepartmentId is required.");

            if (string.IsNullOrWhiteSpace(dto.EmployeeNumber))
                return BadRequest("Employee number is required.");

            if (string.IsNullOrWhiteSpace(dto.JobTitle))
                return BadRequest("Job title is required.");

            if (dto.Status != "Active" && dto.Status != "Inactive")
                return BadRequest("Invalid employee status.");

            if (dto.HiredOn == default)
                return BadRequest("Valid hiring date is required.");

            dto.EmployeeNumber = dto.EmployeeNumber.Trim();
            dto.JobTitle = dto.JobTitle.Trim();

            try
            {
                var updated = await _employeeService
                    .UpdateAsync(id, dto, companyId);

                if (!updated)
                    return NotFound("Employee not found.");

                return NoContent();
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        // DELETE: api/employees/1
        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete(int id)
        {
            if (!TryGetCompanyScope(out var companyId))
                return Forbid();

            var deleted = await _employeeService
                .DeleteAsync(id, companyId);

            if (!deleted)
                return NotFound("Employee not found.");

            return NoContent();
        }
    }
}
