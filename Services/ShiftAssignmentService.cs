
using Microsoft.EntityFrameworkCore;
using ShiftIQ.API.Data;
using ShiftIQ.API.DTOs.Shifts;
using ShiftIQ.API.Models;

namespace ShiftIQ.API.Services
{
    public class ShiftAssignmentService
    {
        private readonly AppDbContext _db;

        public ShiftAssignmentService(AppDbContext db)
        {
            _db = db;
        }

        public async Task<ShiftAssignmentResponseDto?> CreateAssignmentAsync(
            CreateShiftAssignmentDto dto,
            int companyId)
        {
            if (dto.EffectiveTo.HasValue &&
                dto.EffectiveTo.Value.Date < dto.EffectiveFrom.Date)
            {
                throw new ArgumentException(
                    "EffectiveTo cannot be earlier than EffectiveFrom.");
            }

            var employee = await _db.Employees
                .Include(e => e.Department)
                .ThenInclude(d => d.Branch)
                .FirstOrDefaultAsync(e =>
                    e.EmployeeId == dto.EmployeeId &&
                    e.Department.Branch.CompanyId == companyId);

            if (employee == null)
                return null;

            var shift = await _db.Shifts.FirstOrDefaultAsync(s =>
                s.ShiftId == dto.ShiftId &&
                s.CompanyId == companyId &&
                s.IsActive);

            if (shift == null)
                return null;

            var hasOverlap = await _db.ShiftAssignments.AnyAsync(a =>
                a.EmployeeId == dto.EmployeeId &&
                (a.EffectiveTo == null ||
                 a.EffectiveTo.Value.Date >= dto.EffectiveFrom.Date) &&
                (!dto.EffectiveTo.HasValue ||
                 a.EffectiveFrom.Date <= dto.EffectiveTo.Value.Date));

            if (hasOverlap)
            {
                throw new InvalidOperationException(
                    "Employee already has an overlapping shift assignment.");
            }

            var assignment = new ShiftAssignment
            {
                EmployeeId = dto.EmployeeId,
                ShiftId = dto.ShiftId,
                EffectiveFrom = dto.EffectiveFrom,
                EffectiveTo = dto.EffectiveTo
            };

            _db.ShiftAssignments.Add(assignment);
            await _db.SaveChangesAsync();

            return new ShiftAssignmentResponseDto
            {
                AssignmentId = assignment.AssignmentId,
                EmployeeId = assignment.EmployeeId,
                ShiftId = assignment.ShiftId,
                EffectiveFrom = assignment.EffectiveFrom,
                EffectiveTo = assignment.EffectiveTo
            };
        }

        public async Task<List<ShiftAssignmentResponseDto>> GetAllAssignmentsAsync(
            int companyId)
        {
            return await _db.ShiftAssignments
                .AsNoTracking()
                .Where(a => a.Shift.CompanyId == companyId)
                .OrderByDescending(a => a.EffectiveFrom)
                .Select(a => new ShiftAssignmentResponseDto
                {
                    AssignmentId = a.AssignmentId,
                    EmployeeId = a.EmployeeId,
                    ShiftId = a.ShiftId,
                    EffectiveFrom = a.EffectiveFrom,
                    EffectiveTo = a.EffectiveTo
                })
                .ToListAsync();
        }

        public async Task<List<ShiftAssignmentResponseDto>> GetEmployeeAssignmentsAsync(
            int employeeId,
            int companyId)
        {
            return await _db.ShiftAssignments
                .AsNoTracking()
                .Where(a =>
                    a.EmployeeId == employeeId &&
                    a.Shift.CompanyId == companyId)
                .OrderByDescending(a => a.EffectiveFrom)
                .Select(a => new ShiftAssignmentResponseDto
                {
                    AssignmentId = a.AssignmentId,
                    EmployeeId = a.EmployeeId,
                    ShiftId = a.ShiftId,
                    EffectiveFrom = a.EffectiveFrom,
                    EffectiveTo = a.EffectiveTo
                })
                .ToListAsync();
        }

        public async Task<bool> EndAssignmentAsync(
            int assignmentId,
            int companyId,
            DateTime effectiveTo)
        {
            var assignment = await _db.ShiftAssignments
                .Include(a => a.Shift)
                .FirstOrDefaultAsync(a =>
                    a.AssignmentId == assignmentId &&
                    a.Shift.CompanyId == companyId);

            if (assignment == null)
                return false;

            if (effectiveTo.Date < assignment.EffectiveFrom.Date)
            {
                throw new ArgumentException(
                    "End date cannot be earlier than start date.");
            }

            if (assignment.EffectiveTo.HasValue)
            {
                throw new InvalidOperationException(
                    "This assignment has already ended.");
            }

            assignment.EffectiveTo = effectiveTo;
            await _db.SaveChangesAsync();

            return true;
        }
    }
}
