
using Microsoft.AspNetCore.Mvc;
using ShiftIQ.API.DTOs.Shifts;
using ShiftIQ.API.Services;

namespace ShiftIQ.API.Controllers
{
    [ApiController]
    [Microsoft.AspNetCore.Authorization.Authorize(Roles = "CompanyAdmin,HR")]
    [Route("api/[controller]")]
    public class ShiftsController : ControllerBase
    {
        private readonly ShiftService _shiftService;

        public ShiftsController(ShiftService shiftService)
        {
            _shiftService = shiftService;
        }

        // GET: api/Shifts?companyId=1
        [HttpGet]
        public async Task<IActionResult> GetAllShifts(
            [FromQuery] int companyId)
        {
            if (companyId <= 0)
                return BadRequest("Invalid Company ID.");

            var shifts = await _shiftService.GetAllShiftsAsync(companyId);

            return Ok(shifts);
        }

        // GET: api/Shifts/5?companyId=1
        [HttpGet("{shiftId:int}")]
        public async Task<IActionResult> GetShiftById(
            int shiftId,
            [FromQuery] int companyId)
        {
            if (companyId <= 0)
                return BadRequest("Invalid Company ID.");

            var shift = await _shiftService.GetShiftByIdAsync(
                shiftId, companyId);

            if (shift == null)
                return NotFound("Shift not found.");

            return Ok(shift);
        }

        // POST: api/Shifts
        [HttpPost]
        public async Task<IActionResult> CreateShift(
            [FromBody] CreateShiftDto dto)
        {
            try
            {
                if (dto.CompanyId <= 0)
                    return BadRequest("Invalid Company ID.");

                var shift = await _shiftService.CreateShiftAsync(dto);

                if (shift == null)
                    return NotFound("Company not found.");

                return CreatedAtAction(
                    nameof(GetShiftById),
                    new
                    {
                        shiftId = shift.ShiftId,
                        companyId = shift.CompanyId
                    },
                    shift);
            }
            catch (ArgumentException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        // PUT: api/Shifts/5?companyId=1
        [HttpPut("{shiftId:int}")]
        public async Task<IActionResult> UpdateShift(
            int shiftId,
            [FromQuery] int companyId,
            [FromBody] UpdateShiftDto dto)
        {
            try
            {
                if (companyId <= 0)
                    return BadRequest("Invalid Company ID.");

                var shift = await _shiftService.UpdateShiftAsync(
                    shiftId, companyId, dto);

                if (shift == null)
                    return NotFound("Shift not found.");

                return Ok(shift);
            }
            catch (ArgumentException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        // DELETE: api/Shifts/5?companyId=1
        // Soft delete: deactivate shift
        [HttpDelete("{shiftId:int}")]
        public async Task<IActionResult> DeactivateShift(
            int shiftId,
            [FromQuery] int companyId)
        {
            if (companyId <= 0)
                return BadRequest("Invalid Company ID.");

            var result = await _shiftService.DeactivateShiftAsync(
                shiftId, companyId);

            if (!result)
                return NotFound("Shift not found.");

            return Ok("Shift deactivated successfully.");
        }
    }
}
