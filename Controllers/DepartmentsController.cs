
using Microsoft.AspNetCore.Mvc;
using ShiftIQ.API.DTOs;
using ShiftIQ.API.Services;

namespace ShiftIQ.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class DepartmentsController : ControllerBase
    {
        private readonly DepartmentService _departmentService;

        public DepartmentsController(DepartmentService departmentService)
        {
            _departmentService = departmentService;
        }

        // GET: api/departments
        [HttpGet]
        public async Task<ActionResult<List<DepartmentResponseDto>>> GetAll()
        {
            return Ok(await _departmentService.GetAllAsync());
        }

        // GET: api/departments/1
        [HttpGet("{id}")]
        public async Task<ActionResult<DepartmentResponseDto>> GetById(int id)
        {
            var department = await _departmentService.GetByIdAsync(id);

            if (department == null)
                return NotFound("Department not found.");

            return Ok(department);
        }

        // POST: api/departments
        [HttpPost]
        public async Task<ActionResult<DepartmentResponseDto>> Create(
            [FromBody] CreateDepartmentDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.Name))
                return BadRequest("Department name is required.");

            if (dto.BranchId <= 0)
                return BadRequest("Valid BranchId is required.");

            var department = await _departmentService.CreateAsync(dto);

            return CreatedAtAction(
                nameof(GetById),
                new { id = department.DepartmentId },
                department
            );
        }

        // PUT: api/departments/1
        [HttpPut("{id}")]
        public async Task<IActionResult> Update(
            int id,
            [FromBody] UpdateDepartmentDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.Name))
                return BadRequest("Department name is required.");

            var updated = await _departmentService.UpdateAsync(id, dto);

            if (!updated)
                return NotFound("Department not found.");

            return NoContent();
        }

        // DELETE: api/departments/1
        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete(int id)
        {
            var deleted = await _departmentService.DeleteAsync(id);

            if (!deleted)
                return NotFound("Department not found.");

            return NoContent();
        }
    }
}
